using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading.Channels;
using TrayScanStandard.Apis.Plc;

public sealed class FakeModbus : IAsyncDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _stop = new();
    private readonly ConcurrentBag<Task> _handlers = new();
    private readonly Task _accept;
    public volatile int Signal;
    public volatile string Fault = "";
    public ConcurrentQueue<byte[]> Requests { get; } = new();
    public ConcurrentQueue<long> ReadTimes { get; } = new();
    public ConcurrentQueue<int> Results { get; } = new();
    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;
    public FakeModbus() { _listener.Start(); _accept = AcceptAsync(); }
    private async Task AcceptAsync()
    {
        try
        {
            while (!_stop.IsCancellationRequested)
            {
                var client = await _listener.AcceptTcpClientAsync(_stop.Token);
                _handlers.Add(HandleAsync(client));
            }
        }
        catch (OperationCanceledException) { }
    }
    private async Task HandleAsync(TcpClient client)
    {
        using (client)
        {
            try
            {
                var stream = client.GetStream();
                var request = new byte[12];
                await stream.ReadExactlyAsync(request, _stop.Token);
                Requests.Enqueue(request);
                if (request[7] == 3) ReadTimes.Enqueue(System.Diagnostics.Stopwatch.GetTimestamp());
                if (Fault == "stall") { await Task.Delay(Timeout.Infinite, _stop.Token); return; }
                byte[] response;
                if (Fault == "exception")
                {
                    response = [request[0], request[1], 0, 0, 0, 3, request[6], (byte)(request[7] | 0x80), 2];
                }
                else if (request[7] == 3)
                {
                    response = [request[0], request[1], 0, 0, 0, 5, request[6], 3, 2, (byte)(Signal >> 8), (byte)Signal];
                }
                else
                {
                    Results.Enqueue(BinaryPrimitives.ReadUInt16BigEndian(request.AsSpan(10)));
                    response = request.ToArray();
                }
                if (Fault == "transaction") response[1] ^= 1;
                await stream.WriteAsync(response.AsMemory(0, 3), _stop.Token);
                await Task.Delay(10, _stop.Token);
                await stream.WriteAsync(response.AsMemory(3), _stop.Token);
            }
            catch (OperationCanceledException) { }
            catch (IOException) { }
        }
    }
    public async ValueTask DisposeAsync()
    {
        _stop.Cancel(); _listener.Stop();
        await _accept; await Task.WhenAll(_handlers.ToArray()); _stop.Dispose();
    }
}

public sealed class FakeWcs : IAsyncDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _stop = new();
    private readonly Channel<TcpClient> _connections = Channel.CreateUnbounded<TcpClient>();
    private readonly List<TcpClient> _clients = [];
    private readonly Task _accept;
    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;
    public int ConnectionCount => _clients.Count;
    public FakeWcs() { _listener.Start(); _accept = AcceptAsync(); }
    private async Task AcceptAsync()
    {
        try
        {
            while (!_stop.IsCancellationRequested)
            {
                var client = await _listener.AcceptTcpClientAsync(_stop.Token);
                _clients.Add(client); await _connections.Writer.WriteAsync(client, _stop.Token);
            }
        }
        catch (OperationCanceledException) { }
    }
    public Task<TcpClient> NextConnectionAsync() => _connections.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(16));
    public static async Task<string> ReadAsync(TcpClient peer, string expected)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var bytes = new byte[System.Text.Encoding.UTF8.GetByteCount(expected)];
        await peer.GetStream().ReadExactlyAsync(bytes, timeout.Token);
        return System.Text.Encoding.UTF8.GetString(bytes);
    }
    public async ValueTask DisposeAsync()
    {
        _stop.Cancel(); _listener.Stop(); await _accept;
        foreach (var client in _clients) client.Dispose();
        _stop.Dispose();
    }
}

// Explicit test injection only. Production never permits loopback as a remote WCS business LAN.
public sealed class TestLoopbackRouteResolver : IWcsNetworkRouteResolver
{
    public volatile bool NetworkAvailable = true;
    public WcsNetworkRoute Resolve(PlcSettings settings)
    {
        if (!NetworkAvailable) throw new IOException("测试网线/业务IP失效");
        var loopback = System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces()
            .First(adapter => adapter.NetworkInterfaceType == System.Net.NetworkInformation.NetworkInterfaceType.Loopback);
        return new WcsNetworkRoute(IPAddress.Loopback, IPAddress.Parse("255.0.0.0"), loopback.GetIPProperties().GetIPv4Properties().Index, "测试回环");
    }
}
