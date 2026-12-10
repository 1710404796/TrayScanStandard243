using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text.Json;
using LanguageExt;
using LinxUniverse.Algo.Common;
using LinxUniverse.DI;
using LinxUniverse.ProcessManager;
using MediatR;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using TrayScanStandard;
using TrayScanStandard.Apis.Plc;
using TrayScanStandard.Apis.Wcs;
using TrayScanStandard.Data;
using TrayScanStandard.Data.Models;
using TrayScanStandard.Mediator.Commands;
using TrayScanStandard.Models;
using TrayScanStandard.Service;

static void Check(bool value, string message) { if (!value) throw new Exception("FAIL: " + message); }
static async Task Until(Func<bool> condition)
{
    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(12));
    while (!condition()) await Task.Delay(30, timeout.Token);
}
static int FreePort()
{
    var listener = new TcpListener(IPAddress.Loopback, 0); listener.Start();
    var port = ((IPEndPoint)listener.LocalEndpoint).Port; listener.Stop(); return port;
}
var originalDirectory = Environment.CurrentDirectory;
var temporary = Path.Combine(Path.GetTempPath(), "Tray266-Runtime-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(temporary); Environment.CurrentDirectory = temporary;
await using var firstPlc = new FakeModbus();
await using var secondPlc = new FakeModbus();
await using var firstWcs = new FakeWcs();
var secondWcs = new FakeWcs();
var plcSettings = new PlcSettings { PlcIp = "127.0.0.1", ModbusPort = firstPlc.Port,
    WcsEndpoint = $"127.0.0.1:{firstWcs.Port}", TimeoutMs = 300 };
var initial = CommunicationSettings.Create(CommunicationMode.Plc, FreePort().ToString(), plcSettings);
File.WriteAllText("TrayScanStandard.json", JsonSerializer.Serialize(new WcsSaves
    { CommunicationMode = initial.Mode, Port = initial.HttpPort.ToString(), PlcSettings = plcSettings }));
MainStorage.Init(); MainStorage.IsWcsEnable = false;
MainStorage.SelectBattery = new BatteryTypeInfo { Count = 3, Column = 1 };
using var stateLoggers = LoggerFactory.Create(builder => builder.ClearProviders());
using var database = new SqliteConnection("Data Source=:memory:"); await database.OpenAsync();
var capture = new CaptureProbe();
var services = new ServiceCollection().AddLogging(builder => builder.ClearProviders());
services.AddDbContext<LinxContext>(options => options.UseSqlite(database));
services.AddSingleton(capture);
services.AddMediatR(options => options.RegisterServicesFromAssemblyContaining<CaptureHandler>());
using var provider = services.BuildServiceProvider();
using (var scope = provider.CreateScope()) await scope.ServiceProvider.GetRequiredService<LinxContext>().Database.EnsureCreatedAsync();
using var httpSettings = new HttpListenerSettings(initial.HttpPort);
var builder = WebApplication.CreateBuilder(); builder.Logging.ClearProviders();
builder.WebHost.ConfigureKestrel(httpSettings.Configure);
builder.Services.AddControllers().AddApplicationPart(typeof(WcsController).Assembly);
builder.Services.AddDbContext<LinxContext>(options => options.UseSqlite(database));
builder.Services.AddSingleton(capture);
builder.Services.AddMediatR(options => options.RegisterServicesFromAssemblyContaining<CaptureHandler>());
await using var app = builder.Build(); app.MapControllers();
await app.StartAsync(); httpSettings.MarkStarted(); Console.WriteLine("CHECK: HTTP started");
var state = new CommunicationState(initial.Mode);
Check(state.PlcText == "停止" && state.WcsText == "停止" && state.PlcBrush == System.Windows.Media.Brushes.Red,
    "configured addresses must start red, not connected");
var runtime = new CommunicationRuntime(initial, httpSettings, state,
    provider.GetRequiredService<IServiceScopeFactory>(), stateLoggers, new TestLoopbackRouteResolver());
await runtime.StartAsync(default); Console.WriteLine("CHECK: runtime started");
await Until(() => state.PlcConnected);
using var firstPeer = await firstWcs.NextConnectionAsync();
await Until(() => state.WcsConnected);
Check(capture.Calls == 0, "connection checks during initialization must not capture");
MainStorage.IsWcsEnable = true;
firstPlc.Signal = 1;
await Until(() => state.PlcConnected && state.WcsConnected);
Check(await FakeWcs.ReadAsync(firstPeer, "A,B,C") == "A,B,C", "PLC capture must upload through an on-demand connection");
await Until(() => !runtime.IsBusy);
Check(state.PlcText == "正常" && state.WcsBrush == System.Windows.Media.Brushes.Green, "actual connections must turn green");
Console.WriteLine("CHECK: connected"); firstPlc.Fault = "exception"; await Until(() => !state.PlcConnected);
Check(state.WcsConnected, "PLC errors must not fabricate a WCS failure");
firstPlc.Fault = ""; await Until(() => state.PlcConnected);
var pollTimes = firstPlc.ReadTimes.ToArray();
Check(pollTimes.Length >= 2 && System.Diagnostics.Stopwatch.GetElapsedTime(pollTimes[0], pollTimes[1]).TotalMilliseconds >= 1900,
    "actual PLC loop interval must be 2 seconds, not old 200ms polling");
await firstPeer.GetStream().WriteAsync(new byte[] { (byte)'+' });
await Task.Delay(150);
Check(capture.Calls == 1, "commented Socket receive loop must not trigger capture");

capture.Gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
firstPlc.Signal = 0; await Task.Delay(2300);
firstPlc.Signal = 1; await Until(() => capture.Calls == 2);
try
{
    await runtime.ApplyAsync(initial with { Plc = plcSettings with { WcsEndpoint = $"127.0.0.1:{secondWcs.Port}" } });
    throw new Exception("FAIL: active capture was reconfigured");
}
catch (InvalidOperationException) { }
Check(runtime.Current == initial, "busy save must retain the old runtime");
var busyPolls = firstPlc.Requests.Count;
firstPlc.Fault = "stall";
await Until(() => firstPlc.Requests.Count > busyPolls);
await firstPeer.GetStream().WriteAsync(new byte[] { (byte)'+' });
await Task.Delay(50);
firstPlc.Fault = "";
capture.Gate.SetResult();
Check(await FakeWcs.ReadAsync(firstPeer, "A,B,C") == "A,B,C", "active job must finish on its old WCS connection");
await Until(() => firstPlc.Results.LastOrDefault() == 1);
await Until(() => !runtime.IsBusy);
await Task.Delay(450);
Check(capture.Calls == 2, "a '+' received while capturing must not become a queued extra capture after the PLC poll finishes");

Console.WriteLine("CHECK: busy job protected and complete"); var nextHttp = FreePort();
var next = initial with { HttpPort = nextHttp, Plc = plcSettings with { WcsEndpoint = $"127.0.0.1:{secondWcs.Port}" } };
Console.WriteLine("CHECK: applying HTTP and WCS endpoints"); await runtime.ApplyAsync(next with { Mode = CommunicationMode.Wcs }); Console.WriteLine("CHECK: endpoints applied");
await Until(() => state.PlcConnected);
using var secondPeer = await secondWcs.NextConnectionAsync();
await Until(() => state.WcsConnected);
await Task.Delay(150);
Check(capture.Calls == 2, "held trigger must not repeat after reconfiguration");
firstPlc.Signal = 0; await Task.Delay(2300); firstPlc.Signal = 1;
Check(await FakeWcs.ReadAsync(secondPeer, "A,B,C") == "A,B,C", "next tray must upload to saved endpoint");
await Until(() => !runtime.IsBusy);
await Until(() => state.WcsConnected && state.PlcConnected);
Check(runtime.Current.Mode == CommunicationMode.Plc && MainStorage.ActiveCommunication.Mode == CommunicationMode.Plc,
    "changing mode requires restart");
Check(runtime.Current.HttpPort == nextHttp && MainStorage.ActiveCommunication.HttpPort == nextHttp,
    "port must apply without restarting");
using var web = new HttpClient(new HttpClientHandler { UseProxy = false }) { Timeout = TimeSpan.FromSeconds(2) };
Check(await web.GetStringAsync($"http://127.0.0.1:{nextHttp}/") == "Hello World", "new HTTP port must serve immediately");
using (var oldListenerProbe = new TcpClient())
{
    try { await oldListenerProbe.ConnectAsync(IPAddress.Loopback, initial.HttpPort); throw new Exception("FAIL: old HTTP port remains open"); }
    catch (SocketException) { }
}
await Task.Delay(200);
Check(capture.Calls == 3, "same held PLC trigger must not scan twice");

var occupied = new TcpListener(IPAddress.Any, 0); occupied.Start();
try
{
    try { await runtime.ApplyAsync(next with { HttpPort = ((IPEndPoint)occupied.LocalEndpoint).Port }); throw new Exception("FAIL: occupied port accepted"); }
    catch (IOException) { }
    Check(runtime.Current.HttpPort == nextHttp && await web.GetStringAsync($"http://127.0.0.1:{nextHttp}/") == "Hello World",
        "failed port save must preserve the original listener");
}
finally { occupied.Stop(); }

Console.WriteLine("CHECK: HTTP rollback tested"); var moved = next with { Plc = next.Plc with { ModbusPort = secondPlc.Port } };
await runtime.ApplyAsync(moved);
await Until(() => secondPlc.Requests.Count > 0 && state.PlcConnected);
secondPlc.Signal = 1;
using var thirdPeer = await secondWcs.NextConnectionAsync();
Check(await FakeWcs.ReadAsync(thirdPeer, "A,B,C") == "A,B,C", "new PLC trigger must still upload");
await Until(() => !runtime.IsBusy);
await Until(() => secondPlc.Requests.Count > 0 && state.PlcConnected && state.WcsConnected);
var previousPolls = firstPlc.Requests.Count; await Task.Delay(200);
Check(firstPlc.Requests.Count == previousPolls, "old PLC must stop being polled after save");

Console.WriteLine("CHECK: PLC moved"); var unused = FreePort();
await runtime.ApplyAsync(moved with { Plc = moved.Plc with { WcsEndpoint = $"127.0.0.1:{unused}" } });
await Task.Delay(300);
Check(!state.WcsConnected && state.WcsText == "停止" && state.PlcConnected,
    "unreachable WCS must remain stopped even when PLC is healthy");
await runtime.ApplyAsync(moved);
secondPlc.Signal = 0; await Task.Delay(2300); secondPlc.Signal = 1;
using var fourthPeer = await secondWcs.NextConnectionAsync();
Check(await FakeWcs.ReadAsync(fourthPeer, "A,B,C") == "A,B,C", "explicit next tray reconnects WCS");
await Until(() => !runtime.IsBusy);
await Until(() => state.WcsConnected);
await secondWcs.DisposeAsync();
await Until(() => !state.WcsConnected);
Check(state.WcsText == "停止", "remote WCS disconnect must clear green state");
Console.WriteLine("CHECK: disconnected, stopping"); await runtime.StopAsync(default);
Check(!state.PlcConnected && !state.WcsConnected && !state.HttpListening, "shutdown clears communication statuses");

// HTTP mode: save must not terminate an in-flight HTTP capture or activate a pending PLC choice.
var wcsInitial = runtime.Current with { Mode = CommunicationMode.Wcs };
File.WriteAllText("TrayScanStandard.json", JsonSerializer.Serialize(new WcsSaves
    { CommunicationMode = CommunicationMode.Wcs, Port = wcsInitial.HttpPort.ToString(), PlcSettings = wcsInitial.Plc }));
MainStorage.Init();
var wcsState = new CommunicationState(CommunicationMode.Wcs);
var wcsRuntime = new CommunicationRuntime(wcsInitial, httpSettings, wcsState,
    provider.GetRequiredService<IServiceScopeFactory>(), stateLoggers, new TestLoopbackRouteResolver());
await wcsRuntime.StartAsync(default);
capture.Gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
var callsBeforeHttp = capture.Calls;
var pendingHttp = web.PostAsync($"http://127.0.0.1:{wcsInitial.HttpPort}/CaptureImage", null);
await Until(() => capture.Calls > callsBeforeHttp);
var newWcsPort = FreePort();
try { await wcsRuntime.ApplyAsync(wcsInitial with { HttpPort = newWcsPort }); throw new Exception("FAIL: HTTP capture interrupted by port save"); }
catch (InvalidOperationException) { }
Check(wcsRuntime.Current == wcsInitial, "HTTP busy save must retain listener settings");
capture.Gate.SetResult();
using (var captureResponse = await pendingHttp) Check(captureResponse.IsSuccessStatusCode, "busy capture must return normally on old port");
var oldPlcRequests = secondPlc.Requests.Count;
await wcsRuntime.ApplyAsync(wcsInitial with { Mode = CommunicationMode.Plc, HttpPort = newWcsPort });
Check(await web.GetStringAsync($"http://127.0.0.1:{newWcsPort}/") == "Hello World" && wcsRuntime.Current.Mode == CommunicationMode.Wcs,
    "HTTP port must reload without starting pending PLC mode");
await Task.Delay(150);
Check(secondPlc.Requests.Count == oldPlcRequests && !wcsState.WcsConnected && !wcsState.PlcConnected,
    "HTTP listening must not imply PLC or remote WCS connectivity");
using var processManager = ProcessManagerFactory.Create();
var childPid = 0;
processManager.ProcessStarted += (_, started) => childPid = started.ProcessSystemId;
var childConfig = ProcessManagerFactory.CreateAdvancedProcessConfig("shutdown-owned", "Shutdown owned process",
    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "WindowsPowerShell", "v1.0", "powershell.exe"),
    "-NoProfile -NonInteractive -EncodedCommand " + Convert.ToBase64String(System.Text.Encoding.Unicode.GetBytes("Start-Sleep -Seconds 60")),
    autoRestart: false, autoStart: false);
Check(processManager.RegisterProcess(childConfig) && await processManager.StartProcessAsync(childConfig.Id), "owned child must start");
using var child = System.Diagnostics.Process.GetProcessById(childPid);
var actualShutdown = new ShutdownCoordinator(async token =>
    { await wcsRuntime.StopAsync(token); await app.StopAsync(token); },
    () => { }, () => processManager.Dispose(), error => throw new Exception("FAIL: actual shutdown", error));
Console.WriteLine("CHECK: closing real HTTP host and owned child");
await actualShutdown.StopAsync();
Check(child.HasExited, "closing must terminate the owned algorithm-equivalent child process");
using (var closedProbe = new TcpClient())
{
    try { await closedProbe.ConnectAsync(IPAddress.Loopback, newWcsPort); throw new Exception("FAIL: HTTP port remains open after shutdown"); }
    catch (SocketException) { }
}

using var cache = new CacheService(); var previousToken = cache.Token; cache.Stop();
Check(previousToken.IsCancellationRequested && cache.Token.IsCancellationRequested, "shutdown must retain a canceled cache token");
cache.Dispose();
Check(cache.Token.IsCancellationRequested, "late background reads after host disposal must not throw");
cache.Stop(); cache.Cancel(); cache.Dispose();
var stopped = 0; var disposed = 0; var owned = 0; var failures = 0;
var shutdown = new ShutdownCoordinator(_ => { stopped++; throw new IOException("host stop failure"); },
    () => { disposed++; throw new IOException("host dispose failure"); }, () => owned++, _ => failures++);
await Task.WhenAll(shutdown.StopAsync(), shutdown.StopAsync());
Check(stopped == 1 && disposed == 1 && owned == 1 && failures == 2,
    "repeated close must clean up once and stop children even after host failures");
Environment.CurrentDirectory = originalDirectory;
Console.WriteLine("PASS: real PLC/WCS status, idle/busy live settings, same-high preservation, HTTP reload/rollback, pending mode, permanent stop and shutdown cleanup");

public sealed class CaptureProbe { public int Calls; public TaskCompletionSource? Gate; }
public sealed class CaptureHandler(CaptureProbe probe) : IRequestHandler<DetectCCDCommand, Either<string, DetectResult>>
{
    public async Task<Either<string, DetectResult>> Handle(DetectCCDCommand request, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref probe.Calls);
        if (probe.Gate != null) await probe.Gate.Task.WaitAsync(cancellationToken);
        CodeInfo[] codes = [new("A", 1, new()), new("B", 2, new()), new("C", 3, new())];
        return Either<string, DetectResult>.Right(new DetectResult(new Arr<CodeInfo>(codes)));
    }
}
