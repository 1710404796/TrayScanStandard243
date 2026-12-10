using System.Net;
using System.Net.Sockets;
using System.Text;
using TrayScanStandard.Service;

var listener = new TcpListener(IPAddress.Loopback, 0);
listener.Start();
var port = ((IPEndPoint)listener.LocalEndpoint).Port;
listener.Stop();
listener = new TcpListener(IPAddress.Loopback, port);
var endpoint = new Uri($"http://127.0.0.1:{port}/");
var ready = false;
var server = Task.Run(async () =>
{
    await Task.Delay(500);
    listener.Start();
    using var acceptTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
    try
    {
        using var client = await listener.AcceptTcpClientAsync(acceptTimeout.Token);
        var stream = client.GetStream();
        var request = new byte[4096];
        await stream.ReadAsync(request, acceptTimeout.Token);
        ready = true;
        await stream.WriteAsync(Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Length: 2\r\nConnection: close\r\n\r\nOK"));
    }
    finally { listener.Stop(); }
});
await VmApiStartup.WaitUntilReadyAsync(endpoint, TimeSpan.FromSeconds(5));
if (!ready) throw new Exception("FAIL: initialization continued before the service answered");
await server;
try
{
    await VmApiStartup.WaitUntilReadyAsync(endpoint, TimeSpan.FromMilliseconds(400));
    throw new Exception("FAIL: unavailable service was reported ready");
}
catch (TimeoutException) { }
Console.WriteLine("PASS: waits for delayed startup and times out on unavailable service");
