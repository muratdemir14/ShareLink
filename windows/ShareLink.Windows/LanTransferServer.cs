using System.Buffers;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ShareLink.Windows;

/// <summary>
/// ShareLink/1 streaming TCP transport. The host must start it only while the
/// user has enabled session visibility and must provide an explicit approval UI.
/// </summary>
public sealed class LanTransferServer : IAsyncDisposable
{
    public const int DefaultPort = 45873;
    private readonly TcpListener _listener;
    private readonly string _receiveDirectory;
    private CancellationTokenSource? _stop;

    public event Func<IncomingOffer, Task<bool>>? ApprovalRequested;
    public event Action<string, IncomingOffer>? TransferCompleted;

    public LanTransferServer(string receiveDirectory, int port = DefaultPort)
    {
        _receiveDirectory = receiveDirectory;
        _listener = new TcpListener(IPAddress.Any, port);
    }

    public void Start()
    {
        if (_stop is not null) return;
        Directory.CreateDirectory(_receiveDirectory);
        _stop = new CancellationTokenSource();
        _listener.Start();
        _ = AcceptLoopAsync(_stop.Token);
    }

    private async Task AcceptLoopAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            TcpClient client;
            try { client = await _listener.AcceptTcpClientAsync(token); }
            catch (OperationCanceledException) { break; }
            catch (SocketException) when (token.IsCancellationRequested) { break; }
            _ = HandleClientAsync(client, token);
        }
    }

    private async Task HandleClientAsync(TcpClient client, CancellationToken token)
    {
        using (client)
        await using (var stream = client.GetStream())
        {
            string? line = await ReadLineAsync(stream, token);
            if (line is null) return;
            OfferWire? wire;
            try { wire = JsonSerializer.Deserialize<OfferWire>(line); }
            catch (JsonException) { return; }
            if (wire is null || wire.Protocol != "sharelink/1" || wire.Size < 0 ||
                wire.Sha256 is null || wire.Sha256.Length != 64 ||
                !wire.Sha256.All(Uri.IsHexDigit)) return;

            string fileName = SafeName(wire.FileName ?? "");
            var offer = new IncomingOffer(
                wire.TransferId ?? Guid.NewGuid().ToString("N"),
                wire.SenderName ?? "ShareLink device", fileName, wire.Size, wire.Sha256.ToLowerInvariant());
            bool approved = false;
            try
            {
                var handlers = ApprovalRequested;
                if (handlers is not null)
                    foreach (Func<IncomingOffer, Task<bool>> handler in handlers.GetInvocationList())
                        approved |= await handler(offer);
            }
            catch { approved = false; }

            await WriteLineAsync(stream, JsonSerializer.Serialize(new { decision = approved ? "accept" : "reject" }), token);
            if (!approved) return;

            string temporary = Path.Combine(_receiveDirectory, $".sharelink-{Guid.NewGuid():N}.part");
            try
            {
                using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                await using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 64 * 1024, true))
                {
                    byte[] buffer = ArrayPool<byte>.Shared.Rent(64 * 1024);
                    try
                    {
                        long remaining = wire.Size;
                        while (remaining > 0)
                        {
                            int read = await stream.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, remaining)), token);
                            if (read == 0) throw new EndOfStreamException("Sender disconnected before the file was complete.");
                            await output.WriteAsync(buffer.AsMemory(0, read), token);
                            sha.AppendData(buffer, 0, read);
                            remaining -= read;
                        }
                        await output.FlushAsync(token);
                    }
                    finally { ArrayPool<byte>.Shared.Return(buffer); }
                }

                string actual = Convert.ToHexString(sha.GetHashAndReset()).ToLowerInvariant();
                if (!CryptographicOperations.FixedTimeEquals(
                    Convert.FromHexString(actual), Convert.FromHexString(offer.Sha256)))
                    throw new InvalidDataException("SHA-256 verification failed.");

                string destination = UniqueDestination(fileName);
                File.Move(temporary, destination);
                await WriteLineAsync(stream, "{\"state\":\"completed\"}", token);
                TransferCompleted?.Invoke(destination, offer);
            }
            catch (Exception ex) when (ex is IOException or OperationCanceledException or InvalidDataException)
            {
                TryDelete(temporary);
                try { await WriteLineAsync(stream, JsonSerializer.Serialize(new { state = "failed", message = ex.Message }), CancellationToken.None); } catch { }
            }
        }
    }

    public static async Task<bool> SendAsync(
        string host, int port, string senderName, string filePath,
        IProgress<(long Sent, long Total)>? progress = null, CancellationToken cancellationToken = default)
    {
        var info = new FileInfo(filePath);
        if (!info.Exists) throw new FileNotFoundException("File not found.", filePath);
        string digest;
        await using (var input = File.OpenRead(filePath))
        {
            using var sha = SHA256.Create();
            digest = Convert.ToHexString(await sha.ComputeHashAsync(input, cancellationToken)).ToLowerInvariant();
        }

        using var client = new TcpClient();
        await client.ConnectAsync(host, port, cancellationToken);
        await using var stream = client.GetStream();
        var offer = new OfferWire("sharelink/1", Guid.NewGuid().ToString("N"), senderName,
            SafeName(info.Name), info.Length, digest);
        await WriteLineAsync(stream, JsonSerializer.Serialize(offer), cancellationToken);
        string? decisionLine = await ReadLineAsync(stream, cancellationToken);
        if (decisionLine is null || JsonDocument.Parse(decisionLine).RootElement.GetProperty("decision").GetString() != "accept")
            return false;

        await using (var input = File.OpenRead(filePath))
        {
            byte[] buffer = ArrayPool<byte>.Shared.Rent(64 * 1024);
            long sent = 0;
            try
            {
                int read;
                while ((read = await input.ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken)) > 0)
                {
                    await stream.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                    sent += read;
                    progress?.Report((sent, info.Length));
                }
                await stream.FlushAsync(cancellationToken);
            }
            finally { ArrayPool<byte>.Shared.Return(buffer); }
        }
        string? result = await ReadLineAsync(stream, cancellationToken);
        return result is not null && JsonDocument.Parse(result).RootElement.GetProperty("state").GetString() == "completed";
    }

    private string UniqueDestination(string name)
    {
        string candidate = Path.Combine(_receiveDirectory, name);
        if (!File.Exists(candidate)) return candidate;
        string stem = Path.GetFileNameWithoutExtension(name);
        string extension = Path.GetExtension(name);
        return Path.Combine(_receiveDirectory, $"{stem}-{Guid.NewGuid():N}{extension}");
    }

    private static string SafeName(string name)
    {
        string cleaned = Path.GetFileName(name).Trim();
        foreach (char c in Path.GetInvalidFileNameChars()) cleaned = cleaned.Replace(c, '_');
        if (string.IsNullOrWhiteSpace(cleaned) || cleaned is "." or "..")
            throw new InvalidDataException("Invalid file name.");
        return cleaned[..Math.Min(cleaned.Length, 180)];
    }

    private static async Task<string?> ReadLineAsync(Stream stream, CancellationToken token)
    {
        using var buffer = new MemoryStream();
        byte[] one = new byte[1];
        while (buffer.Length <= 16 * 1024)
        {
            int count = await stream.ReadAsync(one, token);
            if (count == 0) return buffer.Length == 0 ? null : Encoding.UTF8.GetString(buffer.ToArray());
            if (one[0] == (byte)'\n') return Encoding.UTF8.GetString(buffer.ToArray()).TrimEnd('\r');
            buffer.WriteByte(one[0]);
        }
        throw new InvalidDataException("Protocol header too long.");
    }

    private static async Task WriteLineAsync(Stream stream, string line, CancellationToken token)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(line + "\n");
        await stream.WriteAsync(bytes, token);
        await stream.FlushAsync(token);
    }

    private static void TryDelete(string path) { try { File.Delete(path); } catch { } }

    public ValueTask DisposeAsync()
    {
        _stop?.Cancel();
        _listener.Stop();
        _stop?.Dispose();
        _stop = null;
        return ValueTask.CompletedTask;
    }

    private sealed record OfferWire(string Protocol, string TransferId, string SenderName, string FileName, long Size, string Sha256);
    public sealed record IncomingOffer(string TransferId, string SenderName, string FileName, long Size, string Sha256);
}
