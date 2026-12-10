using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.Configuration;

namespace TrayScanStandard.Apis.Wcs;

/// <summary>Reload Kestrel's endpoint only; do not restart the application or hosted hardware services.</summary>
public sealed class HttpListenerSettings(int initialPort) : IDisposable
{
    private readonly IConfigurationRoot _configuration = new ConfigurationBuilder().AddInMemoryCollection(
        new Dictionary<string, string?> { ["Endpoints:Http:Url"] = $"http://*:{initialPort}" }).Build();
    public int Port { get; private set; } = initialPort;
    public bool IsListening { get; private set; }
    public void MarkStarted() => IsListening = true;
    public void MarkStopped() => IsListening = false;
    public void Configure(KestrelServerOptions options) => options.Configure(_configuration, reloadOnChange: true);

    public async Task ApplyAsync(int port, CancellationToken token)
    {
        if (port == Port) return;
        if (port is < 1 or > 65535) throw new ArgumentException("本地HTTP端口应为1～65535。");
        // Reject occupied ports before disturbing the existing listener.
        var probe = new TcpListener(IPAddress.Any, port);
        try { probe.Start(); }
        catch (SocketException error) { throw new IOException($"本地HTTP端口{port}已被占用或不可用，原端口继续使用。", error); }
        finally { probe.Stop(); }
        var previous = Port;
        try
        {
            IsListening = false;
            Reload(port);
            await WaitForListenerAsync(port, token).ConfigureAwait(false);
            await WaitForPortClosedAsync(previous, token).ConfigureAwait(false);
            Port = port;
            IsListening = true;
        }
        catch
        {
            Reload(previous);
            using var rollback = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            await WaitForListenerAsync(previous, rollback.Token).ConfigureAwait(false);
            IsListening = true;
            throw;
        }
    }

    private void Reload(int port)
    {
        _configuration["Endpoints:Http:Url"] = $"http://*:{port}";
        _configuration.Reload();
    }
    private static async Task WaitForListenerAsync(int port, CancellationToken token)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(15));
        using var http = new HttpClient(new HttpClientHandler { UseProxy = false }) { Timeout = TimeSpan.FromMilliseconds(500) };
        while (true)
        {
            deadline.Token.ThrowIfCancellationRequested();
            try
            {
                using var response = await http.GetAsync($"http://127.0.0.1:{port}/", deadline.Token).ConfigureAwait(false);
                if (response.IsSuccessStatusCode && await response.Content.ReadAsStringAsync(deadline.Token).ConfigureAwait(false) == "Hello World") return;
            }
            catch (HttpRequestException) { }
            catch (OperationCanceledException) when (!deadline.IsCancellationRequested) { }
            await Task.Delay(100, deadline.Token).ConfigureAwait(false);
        }
    }
    private static async Task WaitForPortClosedAsync(int port, CancellationToken token)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(15));
        while (true)
        {
            deadline.Token.ThrowIfCancellationRequested();
            using var socket = new TcpClient();
            try { await socket.ConnectAsync(IPAddress.Loopback, port, deadline.Token).ConfigureAwait(false); }
            catch (SocketException) { return; }
            await Task.Delay(100, deadline.Token).ConfigureAwait(false);
        }
    }
    public void Dispose() => (_configuration as IDisposable)?.Dispose();
}
