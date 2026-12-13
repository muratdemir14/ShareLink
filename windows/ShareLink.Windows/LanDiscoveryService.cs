using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace ShareLink.Windows;

/// <summary>
/// Session-scoped LAN discovery. No beacon is sent until StartAsync is called.
/// Beacons contain only device metadata; file contents never use UDP.
/// </summary>
public sealed class LanDiscoveryService : IAsyncDisposable
{
    public const int DiscoveryPort = 45872;
    public const int TransferPort = 45873;
    private readonly string _deviceId = Guid.NewGuid().ToString("N");
    private readonly string _deviceName = Environment.MachineName;
    private readonly ConcurrentDictionary<string, DiscoveredDevice> _devices = new();
    private CancellationTokenSource? _stop;
    private UdpClient? _udp;

    public event Action<IReadOnlyCollection<DiscoveredDevice>>? DevicesChanged;
    public IReadOnlyCollection<DiscoveredDevice> Devices => _devices.Values.ToArray();
    public bool IsVisible => _stop is not null;

    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        if (_stop is not null) return;
        _stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _udp = new UdpClient { EnableBroadcast = true };
        _udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        _udp.Client.Bind(new IPEndPoint(IPAddress.Any, DiscoveryPort));
        _ = ReceiveLoopAsync(_stop.Token);
        _ = BeaconLoopAsync(_stop.Token);
    }

    public Task StopAsync()
    {
        var cts = _stop;
        _stop = null;
        cts?.Cancel();
        _udp?.Dispose();
        _udp = null;
        _devices.Clear();
        DevicesChanged?.Invoke(Devices);
        cts?.Dispose();
        return Task.CompletedTask;
    }

    private async Task BeaconLoopAsync(CancellationToken token)
    {
        using var sender = new UdpClient { EnableBroadcast = true };
        var endpoint = new IPEndPoint(IPAddress.Broadcast, DiscoveryPort);
        while (!token.IsCancellationRequested)
        {
            var beacon = new Beacon("sharelink/1", _deviceId, _deviceName, "windows", TransferPort, 6);
            var bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(beacon, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase }) + "\n");
            try { await sender.SendAsync(bytes, endpoint, token); }
            catch (OperationCanceledException) { break; }
            catch (SocketException) { }
            try { await Task.Delay(TimeSpan.FromSeconds(2), token); }
            catch (OperationCanceledException) { break; }
        }
    }

    private async Task ReceiveLoopAsync(CancellationToken token)
    {
        var udp = _udp;
        if (udp is null) return;
        while (!token.IsCancellationRequested)
        {
            UdpReceiveResult packet;
            try { packet = await udp.ReceiveAsync(token); }
            catch (OperationCanceledException) { break; }
            catch (ObjectDisposedException) { break; }
            catch (SocketException) { if (token.IsCancellationRequested) break; else continue; }

            try
            {
                var beacon = JsonSerializer.Deserialize<Beacon>(Encoding.UTF8.GetString(packet.Buffer), new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                if (beacon is null || beacon.Protocol != "sharelink/1" ||
                    string.IsNullOrWhiteSpace(beacon.Id) || beacon.Id == _deviceId ||
                    beacon.Port is < 1 or > 65535) continue;
                _devices[beacon.Id] = new DiscoveredDevice(
                    beacon.Id, beacon.Name ?? "ShareLink device", beacon.Kind ?? "unknown",
                    packet.RemoteEndPoint.Address.ToString(), beacon.Port, DateTimeOffset.UtcNow);
                DevicesChanged?.Invoke(Devices);
            }
            catch (JsonException) { }
        }
    }

    public async ValueTask DisposeAsync() => await StopAsync();

    private sealed record Beacon(string Protocol, string Id, string Name, string Kind, int Port, int ExpiresIn);
}

public sealed record DiscoveredDevice(
    string Id, string Name, string Kind, string Address, int Port, DateTimeOffset LastSeen);
