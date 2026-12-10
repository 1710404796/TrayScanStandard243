using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace TrayScanStandard.Apis.Plc;

/// <summary>TCP client; SendAsync confirms local write only, never WCS business approval.</summary>
public sealed class WcsSocketClient(PlcSettings settings, ILogger<WcsSocketClient> logger,
    IWcsNetworkRouteResolver? routeResolver = null) : BackgroundService
{
    // Windows ws2ipdef.h IP_UNICAST_IF (not named in .NET 8 SocketOptionName).
    private const SocketOptionName IpUnicastInterface = (SocketOptionName)31;
    private readonly IWcsNetworkRouteResolver _routes = routeResolver ?? new WcsNetworkRouteResolver();
    private readonly object _sync = new();
    private readonly SemaphoreSlim _sendLock = new(1, 1);
    private TcpClient? _client;
    private WcsNetworkRoute? _activeRoute;
    private bool _stopped;
    public bool IsConnected { get { lock (_sync) return _client != null; } }
    public event Action? CaptureRequested;
    public event Action<bool>? ConnectionChanged;

    private void Connected(TcpClient client, WcsNetworkRoute route)
    {
        lock (_sync)
        {
            if (_stopped) throw new IOException("WCS发送服务已停止。");
            _client = client;
            _activeRoute = route;
            ConnectionChanged?.Invoke(true);
        }
    }
    private void Disconnected(TcpClient? client)
    {
        bool changed;
        lock (_sync)
        {
            changed = client is null || ReferenceEquals(_client, client);
            if (changed) { _client = null; _activeRoute = null; }
        }
        if (changed) ConnectionChanged?.Invoke(false);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                TcpClient? connection = null;
                var connectedThisAttempt = false;
                try
                {
                    var route = _routes.Resolve(settings);
                    await _sendLock.WaitAsync(stoppingToken).ConfigureAwait(false);
                    try
                    {
                        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                        timeout.CancelAfter(settings.TimeoutMs);
                        await ConnectAsync(route, timeout.Token).ConfigureAwait(false);
                        lock (_sync) connection = _client;
                        connectedThisAttempt = connection != null;
                    }
                    finally { _sendLock.Release(); }
                    if (connection is null) throw new IOException("WCS连接未建立。");
                    await MonitorConnectionAsync(connection, route, stoppingToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
                catch (Exception error) { logger.LogWarning(error, "WCS目标={Endpoint}，连接/通信失败：{Reason}", settings.WcsEndpoint, error.Message); }
                finally
                {
                    if (connection != null) { Disconnected(connection); connection.Dispose(); }
                }
                if (stoppingToken.IsCancellationRequested) break;
                logger.LogInformation("WCS目标={Endpoint}，状态={State}，10秒后重新尝试连接；不自动补扫或重发历史结果。",
                    settings.WcsEndpoint, connectedThisAttempt ? "连接已断开" : "连接失败");
                await Task.Delay(PlcSettings.WcsReconnectMs, stoppingToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
        // 历史实现仅注释保留；当前使用上方固定10秒重连逻辑，不恢复旧的“+”拍照触发。
        /*
        var reconnect = 0;
        while (!stoppingToken.IsCancellationRequested)
        {
            using var client = new TcpClient();
            try
            {
                if (!string.IsNullOrWhiteSpace(settings.LocalIp))
                    client.Client.Bind(new IPEndPoint(IPAddress.Parse(settings.LocalIp), 0));
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                timeout.CancelAfter(settings.TimeoutMs);
                // Detect silent cable/server loss even when neither side sends application data.
                client.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true);
                client.Client.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveTime, 2);
                client.Client.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveInterval, 1);
                client.Client.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveRetryCount, 3);
                await client.ConnectAsync(settings.GetWcsEndpoint(), timeout.Token).ConfigureAwait(false);
                Connected(client);
                reconnect = 0;
                logger.LogInformation("WCS Socket已连接: {Endpoint}", settings.WcsEndpoint);
                using var stream = client.GetStream();
                var bytes = new byte[4096];
                // 245 accepts '+' as a command. Process byte-by-byte so coalesced commands are not lost.
                while (!stoppingToken.IsCancellationRequested)
                {
                    var count = await stream.ReadAsync(bytes, stoppingToken).ConfigureAwait(false);
                    if (count == 0) break;
                    var text = Encoding.UTF8.GetString(bytes, 0, count);
                    logger.LogInformation("WCS Socket收到: {Message}", text);
                    if (text.All(ch => ch is '+' or '\r' or '\n' or ' ' or '\t'))
                        foreach (var ch in text) if (ch == '+') CaptureRequested?.Invoke();
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception exception) { logger.LogWarning(exception, "WCS Socket连接/接收失败。"); }
            finally { Disconnected(client); }
            try { await Task.Delay(new[] { 1000, 3000, 5000 }[Math.Min(reconnect++, 2)], stoppingToken).ConfigureAwait(false); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
        }
        */
    }

    private async Task ConnectAsync(WcsNetworkRoute route, CancellationToken token)
    {
        lock (_sync)
        {
            if (_stopped) throw new IOException("WCS发送服务已停止。");
            if (_client != null) return;
        }
        var client = new TcpClient(AddressFamily.InterNetwork);
        try
        {
            client.Client.Bind(new IPEndPoint(route.LocalAddress, 0));
            if (OperatingSystem.IsWindows() && route.InterfaceIndex > 0)
                client.Client.SetSocketOption(SocketOptionLevel.IP, IpUnicastInterface, IPAddress.HostToNetworkOrder(route.InterfaceIndex));
            // OS keepalive detects dead links; it does not reconnect or receive business commands.
            client.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true);
            client.Client.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveTime, 2);
            client.Client.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveInterval, 1);
            client.Client.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveRetryCount, 3);
            await client.ConnectAsync(settings.GetWcsEndpoint(), token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            if (client.Client.LocalEndPoint is not IPEndPoint local || !local.Address.Equals(route.LocalAddress) ||
                client.Client.RemoteEndPoint is not IPEndPoint remote || !remote.Equals(settings.GetWcsEndpoint()))
                throw new IOException($"WCS实际连接端点与业务网卡或配置目标不一致：本地={client.Client.LocalEndPoint}，远程={client.Client.RemoteEndPoint}。");
            if (_routes.Resolve(settings) != route) throw new IOException("WCS连接期间业务网卡/IP发生变化。");
            Connected(client, route);
            logger.LogInformation("WCS服务器TCP连接已建立：目标={Endpoint}，本地={Local}，网卡={Adapter}；保持连接，正常时不定时断开。",
                settings.WcsEndpoint, client.Client.LocalEndPoint, route.InterfaceName);
        }
        catch { client.Dispose(); throw; }
    }

    private async Task MonitorConnectionAsync(TcpClient connection, WcsNetworkRoute route, CancellationToken stoppingToken)
    {
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        var buffer = new byte[4096];
        var stream = connection.GetStream();
        var read = stream.ReadAsync(buffer, lifetime.Token).AsTask();
        var tick = timer.WaitForNextTickAsync(lifetime.Token).AsTask();
        try
        {
            while (true)
            {
                await Task.WhenAny(read, tick).ConfigureAwait(false);
                if (tick.IsCompleted)
                {
                    await tick.ConfigureAwait(false);
                    if (_routes.Resolve(settings) != route) throw new IOException("WCS业务网卡/IP已变化，连接失效。");
                    tick = timer.WaitForNextTickAsync(lifetime.Token).AsTask();
                }
                if (read.IsCompleted)
                {
                    var count = await read.ConfigureAwait(false);
                    if (count == 0)
                    {
                        logger.LogWarning("WCS目标={Endpoint}主动关闭了TCP连接（收到EOF），并非10秒重连定时器断开。", settings.WcsEndpoint);
                        return;
                    }
                    logger.LogInformation("WCS接收信息（仅记录，不触发扫码或代表放行）：{Message}", Encoding.UTF8.GetString(buffer, 0, count));
                    read = stream.ReadAsync(buffer, lifetime.Token).AsTask();
                }
            }
        }
        finally
        {
            lifetime.Cancel();
            try { await read.ConfigureAwait(false); } catch (Exception error) when (error is OperationCanceledException or IOException or ObjectDisposedException) { }
            try { await tick.ConfigureAwait(false); } catch (OperationCanceledException) { }
        }
    }

    public async Task SendAsync(string payload, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(settings.TimeoutMs);
        await _sendLock.WaitAsync(timeout.Token).ConfigureAwait(false);
        TcpClient? client = null;
        try
        {
            WcsNetworkRoute? route;
            lock (_sync) { client = _client; route = _activeRoute; }
            if (client is null) throw new IOException("WCS Socket未连接，未发送本盘结果。");
            if (route is null || _routes.Resolve(settings) != route)
                throw new IOException("WCS业务网卡/IP已失效，本盘数据未发送。");
            // Match 245's wire format: UTF-8 CSV, no newline, JSON envelope or queue/replay.
            await client.GetStream().WriteAsync(Encoding.UTF8.GetBytes(payload), timeout.Token).ConfigureAwait(false);
            logger.LogInformation("WCS Socket本地写入完成（非业务确认）: {Payload}", payload);
        }
        catch
        {
            if (client != null)
            {
                Disconnected(client);
                client.Dispose();
            }
            throw;
        }
        finally { _sendLock.Release(); }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        lock (_sync) { _stopped = true; _client?.Dispose(); }
        Disconnected(null);
        await base.StopAsync(cancellationToken).ConfigureAwait(false);
    }

    public override void Dispose()
    {
        lock (_sync) { _stopped = true; _client?.Dispose(); }
        Disconnected(null);
        base.Dispose();
    }
}
