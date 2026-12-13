using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Net.Http.Json;

namespace ShareLink.Windows.Transfer;

/// <summary>LAN-only ShareLink v1 receiver. Incoming files are staged in app-local storage
/// and are surfaced to the UI only after explicit approval and SHA-256 verification.</summary>
public sealed class LanTransferEngine : IAsyncDisposable
{
    public sealed record NearbyDevice(string Id, string Name, string Kind, IPAddress Address, int Port);
    public sealed record IncomingOffer(string Id, string SenderName, string FileName, long Size, string Sha256, string MimeType);
    private sealed class Pending(IncomingOffer offer)
    {
        public IncomingOffer Offer { get; } = offer;
        public string State { get; set; } = "pending";
    }

    private readonly ConcurrentDictionary<string, Pending> _offers = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly string _deviceId = Guid.NewGuid().ToString("N");
    private readonly string _incomingDirectory;
    private UdpClient? _discovery;
    private HttpListener? _http;
    public event Action<NearbyDevice>? DeviceFound;
    public event Action<IncomingOffer>? OfferReceived;
    public event Action<string, string>? TransferCompleted;
    public event Action<string>? Error;
    public bool IsVisible { get; private set; }
    public const int UdpPort = 45872;
    public const int TcpPort = 45873;

    public LanTransferEngine(string? incomingDirectory = null)
    {
        _incomingDirectory = incomingDirectory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ShareLink", "Incoming");
        Directory.CreateDirectory(_incomingDirectory);
    }


    public async Task<bool> SendAsync(NearbyDevice device, string filePath,
        IProgress<(long Sent, long Total)>? progress = null, CancellationToken cancellationToken = default)
    {
        var info = new FileInfo(filePath);
        if (!info.Exists) throw new FileNotFoundException("File not found.", filePath);
        string digest;
        await using (var input = File.OpenRead(filePath))
        using (var sha = SHA256.Create())
            digest = Convert.ToHexString(await sha.ComputeHashAsync(input, cancellationToken)).ToLowerInvariant();

        var baseUri = new UriBuilder(Uri.UriSchemeHttp, device.Address.ToString(), device.Port).Uri;
        using var client = new HttpClient { Timeout = TimeSpan.FromMinutes(3) };
        var offer = new {
            senderName = Environment.MachineName,
            fileName = Path.GetFileName(filePath),
            size = info.Length,
            sha256 = digest,
            mimeType = "application/octet-stream"
        };
        using var offerResponse = await client.PostAsJsonAsync(new Uri(baseUri, "/v1/offers"), offer, cancellationToken);
        if (offerResponse.StatusCode != HttpStatusCode.Accepted)
            throw new IOException($"Receiver did not accept the offer request ({(int)offerResponse.StatusCode}).");
        using var offerJson = await JsonDocument.ParseAsync(await offerResponse.Content.ReadAsStreamAsync(cancellationToken), cancellationToken: cancellationToken);
        var offerId = offerJson.RootElement.GetProperty("offerId").GetString()
            ?? throw new InvalidDataException("Receiver returned no offer ID.");

        string state = "pending";
        var deadline = DateTimeOffset.UtcNow.AddSeconds(120);
        while (state == "pending" && DateTimeOffset.UtcNow < deadline)
        {
            await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken);
            using var stateResponse = await client.GetAsync(new Uri(baseUri, $"/v1/offers/{Uri.EscapeDataString(offerId)}"), cancellationToken);
            stateResponse.EnsureSuccessStatusCode();
            using var stateJson = await JsonDocument.ParseAsync(await stateResponse.Content.ReadAsStreamAsync(cancellationToken), cancellationToken: cancellationToken);
            state = stateJson.RootElement.GetProperty("state").GetString() ?? "expired";
        }
        if (state != "accepted") return false;

        using var file = File.OpenRead(filePath);
        using var content = new StreamContent(new ProgressReadStream(file,
            sent => progress?.Report((sent, info.Length))), 128 * 1024);
        content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/octet-stream");
        content.Headers.ContentLength = info.Length;
        using var upload = await client.PutAsync(new Uri(baseUri, $"/v1/offers/{Uri.EscapeDataString(offerId)}/content"), content, cancellationToken);
        if (upload.StatusCode != HttpStatusCode.Created)
            throw new IOException($"Receiver could not finalize the file ({(int)upload.StatusCode}).");
        progress?.Report((info.Length, info.Length));
        return true;
    }

    public void StartVisibility()
    {
        if (IsVisible) return;
        IsVisible = true;
        _ = AdvertiseAsync(_stop.Token);
        _ = DiscoverAsync(_stop.Token);
        _ = ServeAsync(_stop.Token);
    }

    public void StopVisibility()
    {
        IsVisible = false;
        _stop.Cancel();
        _discovery?.Dispose();
        _http?.Close();
        _offers.Clear();
    }

    public void DecideOffer(string id, bool accept)
    {
        if (_offers.TryGetValue(id, out var offer) && offer.State == "pending")
            offer.State = accept ? "accepted" : "rejected";
    }

    private async Task AdvertiseAsync(CancellationToken ct)
    {
        using var udp = new UdpClient { EnableBroadcast = true };
        var beacon = JsonSerializer.SerializeToUtf8Bytes(new {
            protocol = "sharelink/1", id = _deviceId, name = Environment.MachineName,
            kind = "windows", port = TcpPort, expiresIn = 6
        });
        while (!ct.IsCancellationRequested)
        {
            try { await udp.SendAsync(beacon, new IPEndPoint(IPAddress.Broadcast, UdpPort), ct); }
            catch (Exception ex) when (ex is not OperationCanceledException) { Error?.Invoke(ex.Message); }
            await Task.Delay(2000, ct);
        }
    }

    private async Task DiscoverAsync(CancellationToken ct)
    {
        using var udp = new UdpClient(new IPEndPoint(IPAddress.Any, UdpPort));
        _discovery = udp;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var packet = await udp.ReceiveAsync(ct);
                using var doc = JsonDocument.Parse(packet.Buffer);
                var root = doc.RootElement;
                if (root.GetProperty("protocol").GetString() != "sharelink/1") continue;
                var id = root.GetProperty("id").GetString() ?? "";
                if (id == _deviceId) continue;
                var port = root.GetProperty("port").GetInt32();
                if (port is < 1 or > 65535) continue;
                DeviceFound?.Invoke(new(id, root.GetProperty("name").GetString() ?? "ShareLink",
                    root.GetProperty("kind").GetString() ?? "unknown", packet.RemoteEndPoint.Address, port));
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex) { Error?.Invoke(ex.Message); }
        }
    }

    private async Task ServeAsync(CancellationToken ct)
    {
        var listener = new HttpListener();
        listener.Prefixes.Add($"http://+:{TcpPort}/");
        _http = listener;
        try
        {
            listener.Start();
            while (!ct.IsCancellationRequested)
            {
                var context = await listener.GetContextAsync().WaitAsync(ct);
                _ = Task.Run(() => HandleAsync(context, ct), ct);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { if (!ct.IsCancellationRequested) Error?.Invoke(ex.Message); }
        finally { listener.Close(); }
    }

    private async Task HandleAsync(HttpListenerContext ctx, CancellationToken ct)
    {
        try
        {
            var req = ctx.Request;
            var path = req.Url?.AbsolutePath ?? "/";
            if (req.HttpMethod == "GET" && path == "/v1/info")
            {
                await JsonAsync(ctx, 200, new { protocol = "sharelink/1", id = _deviceId, name = Environment.MachineName, kind = "windows", version = "1.0.0" });
            }
            else if (req.HttpMethod == "POST" && path == "/v1/offers")
            {
                using var doc = await JsonDocument.ParseAsync(req.InputStream, cancellationToken: ct);
                var root = doc.RootElement;
                var name = SafeName(root.GetProperty("fileName").GetString() ?? "");
                var size = root.GetProperty("size").GetInt64();
                var hash = root.GetProperty("sha256").GetString()?.ToLowerInvariant() ?? "";
                if (size < 0 || hash.Length != 64 || !hash.All(Uri.IsHexDigit)) { await JsonAsync(ctx,400,new { error="Invalid offer" }); return; }
                var offer = new IncomingOffer(Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant(),
                    root.GetProperty("senderName").GetString() ?? "Nearby device", name, size, hash,
                    root.TryGetProperty("mimeType",out var mime) ? mime.GetString() ?? "application/octet-stream" : "application/octet-stream");
                _offers[offer.Id] = new Pending(offer);
                OfferReceived?.Invoke(offer);
                await JsonAsync(ctx,202,new { offerId=offer.Id, state="pending" });
                _ = ExpireAsync(offer.Id);
            }
            else if (req.HttpMethod == "GET" && path.StartsWith("/v1/offers/",StringComparison.Ordinal))
            {
                var id = path.Split('/').Last();
                await JsonAsync(ctx,200,new { state=_offers.TryGetValue(id,out var p) ? p.State : "expired" });
            }
            else if (req.HttpMethod == "POST" && path.EndsWith("/decision",StringComparison.Ordinal))
            {
                var id = path.Split('/')[^2];
                using var doc = await JsonDocument.ParseAsync(req.InputStream,cancellationToken:ct);
                var decision = doc.RootElement.GetProperty("decision").GetString();
                if (!_offers.TryGetValue(id,out var p)) { await JsonAsync(ctx,404,new { }); return; }
                if (p.State != "pending" || decision is not ("accept" or "reject")) { await JsonAsync(ctx,409,new { }); return; }
                p.State = decision == "accept" ? "accepted" : "rejected";
                await JsonAsync(ctx,200,new { state=p.State });
            }
            else if (req.HttpMethod == "PUT" && path.StartsWith("/v1/offers/",StringComparison.Ordinal) && path.EndsWith("/content",StringComparison.Ordinal))
            {
                var id = path.Split('/')[^2];
                if (!_offers.TryGetValue(id,out var p) || p.State != "accepted") { await JsonAsync(ctx,403,new { }); return; }
                if (req.ContentLength64 != p.Offer.Size) { await JsonAsync(ctx,400,new { error="Length mismatch" }); return; }
                var temp = Path.Combine(_incomingDirectory, Guid.NewGuid()+".part");
                try
                {
                    await using (var output = new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None,128*1024,true))
                        await req.InputStream.CopyToAsync(output,ct);
                    await using var input = File.OpenRead(temp);
                    var digest = Convert.ToHexString(await SHA256.HashDataAsync(input,ct)).ToLowerInvariant();
                    if (digest != p.Offer.Sha256) throw new InvalidDataException("SHA-256 mismatch");
                    var final = Path.Combine(_incomingDirectory,Guid.NewGuid().ToString("N")+"-"+p.Offer.FileName);
                    File.Move(temp,final);
                    await JsonAsync(ctx,201,new { state="completed" });
                    _offers.TryRemove(id,out _);
                    TransferCompleted?.Invoke(final,p.Offer.FileName);
                }
                catch { if (File.Exists(temp)) File.Delete(temp); throw; }
            }
            else await JsonAsync(ctx,404,new { error="Not found" });
        }
        catch (Exception ex) { Error?.Invoke(ex.Message); try { ctx.Response.StatusCode=400; ctx.Response.Close(); } catch { } }
    }

    private static string SafeName(string value)
    {
        var name = Path.GetFileName(value).Replace("/", "_").Replace("\\", "_");
        if (string.IsNullOrWhiteSpace(name) || name is "." or "..") throw new InvalidDataException("Invalid filename");
        return name[..Math.Min(name.Length,180)];
    }

    private static async Task JsonAsync(HttpListenerContext ctx,int status,object value)
    {
        var bytes=JsonSerializer.SerializeToUtf8Bytes(value);
        ctx.Response.StatusCode=status; ctx.Response.ContentType="application/json; charset=utf-8";
        ctx.Response.ContentLength64=bytes.Length;
        await ctx.Response.OutputStream.WriteAsync(bytes);
        ctx.Response.Close();
    }

    private async Task ExpireAsync(string id)
    {
        await Task.Delay(TimeSpan.FromSeconds(120));
        if (_offers.TryGetValue(id,out var p) && p.State=="pending") _offers.TryRemove(id,out _);
    }

    private sealed class ProgressReadStream(Stream inner, Action<long> report) : Stream
    {
        private long _read;
        public override bool CanRead => inner.CanRead;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => inner.Length;
        public override long Position { get => _read; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count)
        {
            var n = inner.Read(buffer, offset, count);
            if (n > 0) { _read += n; report(_read); }
            return n;
        }
        public override int Read(Span<byte> buffer)
        {
            var n = inner.Read(buffer);
            if (n > 0) { _read += n; report(_read); }
            return n;
        }
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            var n = await inner.ReadAsync(buffer, cancellationToken);
            if (n > 0) { _read += n; report(_read); }
            return n;
        }
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        protected override void Dispose(bool disposing)
        {
            if (disposing) inner.Dispose();
            base.Dispose(disposing);
        }
    }

    public ValueTask DisposeAsync()
    {
        StopVisibility();
        _stop.Dispose();
        return ValueTask.CompletedTask;
    }
}
