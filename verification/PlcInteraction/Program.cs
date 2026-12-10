using System.IO;
using System.Text;
using System.Net;
using LanguageExt;
using LinxUniverse.Algo.Common;
using MediatR;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using TrayScanStandard;
using TrayScanStandard.Apis.Plc;
using TrayScanStandard.Data;
using TrayScanStandard.Data.Models;
using TrayScanStandard.Mediator.Behaviors;
using TrayScanStandard.Mediator.Commands;
using TrayScanStandard.Models;
using TrayScanStandard.ViewModel;

static void Check(bool value, string message) { if (!value) throw new Exception("FAIL: " + message); }
static async Task Until(Func<bool> condition)
{
    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
    while (!condition()) await Task.Delay(20, timeout.Token);
}

var defaults = new PlcSettings();
var lanSettings = new PlcSettings { WcsEndpoint = "192.168.2.113:30010" };
var wired = new WcsLanAddress("业务网卡", 6, IPAddress.Parse("192.168.2.10"), IPAddress.Parse("255.255.255.0"), true, true, false, true);
var expectedRoute = WcsNetworkRouteResolver.Select(lanSettings, [wired]);
Check(expectedRoute.LocalAddress.Equals(wired.Address) && expectedRoute.InterfaceIndex == 6,
    "same-subnet connected wired adapter must select its real source IP/index");
foreach (var unusable in new[] { wired with { IsUp = false }, wired with { IsVirtual = true },
    wired with { IsEthernet = false }, wired with { IsPreferred = false }, wired with { Address = IPAddress.Parse("172.168.62.124") } })
{
    try { WcsNetworkRouteResolver.Select(lanSettings, [unusable]); throw new Exception("FAIL: invalid LAN condition accepted"); }
    catch (IOException) { }
}
Check(WcsNetworkRouteResolver.SameSubnet(IPAddress.Parse("192.168.1.10"), IPAddress.Parse("192.168.2.113"), IPAddress.Parse("255.255.0.0")) &&
    !WcsNetworkRouteResolver.SameSubnet(IPAddress.Parse("192.168.1.10"), IPAddress.Parse("192.168.2.113"), IPAddress.Parse("255.255.255.0")),
    "subnet comparison must use the actual mask, not fixed first three octets");
try { WcsNetworkRouteResolver.Select(lanSettings with { WcsEndpoint = "192.168.2.10:30010" }, [wired]); throw new Exception("FAIL: self connection accepted"); }
catch (IOException) { }
var secondAdapter = wired with { Name = "另一个网口", InterfaceIndex = 7, Address = IPAddress.Parse("192.168.2.20") };
try { WcsNetworkRouteResolver.Select(lanSettings, [wired, secondAdapter]); throw new Exception("FAIL: ambiguous adapters accepted"); }
catch (IOException) { }
Check(WcsNetworkRouteResolver.Select(lanSettings with { LocalIp = "192.168.2.20" }, [wired, secondAdapter]).InterfaceIndex == 7,
    "configured local IP must select the requested wired adapter");
if (args.Contains("--check-padded"))
{
    Check(PlcCaptureResult.Normalize(" noread ") == "ERROR", "padded noread must normalize in one pass");
    return;
}
Check(defaults.ModbusPort == 502 && defaults.TriggerAddress == 300 && defaults.ResultAddress == 301 && PlcSettings.ModbusUnitId == 1,
    "245 register and port defaults must remain unchanged");
Check(PlcSettings.PlcCycleMs == 2000 && PlcSettings.WcsReconnectMs == 10000, "PLC interval must be 2s and WCS reconnect interval 10s");
var legacy = System.Text.Json.JsonSerializer.Deserialize<PlcSettings>("{\"UnitId\":99,\"DecodeRetryTimes\":10,\"PollIntervalMs\":20}")!;
Check(typeof(PlcSettings).GetProperty("UnitId") == null && typeof(PlcSettings).GetProperty("DecodeRetryTimes") == null &&
    typeof(PlcSettingsEditor).GetProperty("UnitId") == null && typeof(PlcSettingsEditor).GetProperty("DecodeRetryTimes") == null,
    "legacy settings must not restore editable unit/retry controls");
foreach (var code in new string?[] { null, "", " ", "noread", " noread ", " ERROR ", "ERROR", "error", "A,B", "A\rB" })
    Check(PlcCaptureResult.Normalize(code) == "ERROR", "invalid/missing codes must normalize to ERROR");
Check(CommunicationSettings.Create(CommunicationMode.Wcs, "50005").Mode == CommunicationMode.Wcs,
    "old WCS configurations must not require PLC endpoints");
try { CommunicationSettings.Create(CommunicationMode.Plc, "50005"); throw new Exception("FAIL: empty PLC endpoints accepted"); }
catch (ArgumentException) { }
await using var plcServer = new FakeModbus();
await using var wcsServer = new FakeWcs();
var settings = new PlcSettings
{
    PlcIp = "127.0.0.1", ModbusPort = plcServer.Port, WcsEndpoint = $"127.0.0.1:{wcsServer.Port}",
    LocalIp = "127.0.0.1", TimeoutMs = 500
}.Validate();
if (args.Contains("--require-physical-lan"))
{
    using var productionSocket = new WcsSocketClient(settings, NullLogger<WcsSocketClient>.Instance);
    await productionSocket.StartAsync(default);
    await Task.Delay(300);
    Check(!productionSocket.IsConnected && wcsServer.ConnectionCount == 0,
        "production WCS must reject loopback/virtual routes instead of announcing a remote LAN server connection");
    await productionSocket.StopAsync(default);
    Console.WriteLine("PASS: production LAN precondition rejects loopback/local server");
    return;
}
foreach (var invalid in new[] { settings with { WcsEndpoint = "http://localhost:30010" },
    settings with { TriggerAddress = settings.ResultAddress }, settings with { LocalIp = "bad" } })
{
    try { invalid.Validate(); throw new Exception("FAIL: invalid PLC settings accepted"); }
    catch (ArgumentException) { }
}
var modbus = new ModbusTcpClient(settings);
plcServer.Signal = 1;
Check(await modbus.ReadTriggerAsync(default) == 1, "0x03 should read the trigger register");
var request = plcServer.Requests.Single();
Check(request.Skip(2).SequenceEqual(new byte[] { 0, 0, 0, 6, 1, 3, 1, 44, 0, 1 }), "Modbus read frame must match address 300, unit 1, quantity 1");
foreach (var fault in new[] { "transaction", "exception", "stall" })
{
    plcServer.Fault = fault;
    try { await modbus.ReadTriggerAsync(default); throw new Exception("FAIL: invalid/timed out Modbus response accepted"); }
    catch (IOException) { }
    catch (OperationCanceledException) when (fault == "stall") { }
}
plcServer.Fault = "";
var testRoute = new TestLoopbackRouteResolver();
using var socket = new WcsSocketClient(settings, NullLogger<WcsSocketClient>.Instance, testRoute);
await socket.StartAsync(default);
using var peer = await wcsServer.NextConnectionAsync();
await Until(() => socket.IsConnected);
var stableConnectionCount = wcsServer.ConnectionCount;
await Task.Delay(11000);
Check(socket.IsConnected && wcsServer.ConnectionCount == stableConnectionCount,
    "healthy idle WCS connection must remain open beyond the 10-second reconnect interval");
using var database = new SqliteConnection("Data Source=:memory:");
await database.OpenAsync();
var hardware = new HardwareProbe();
var services = new ServiceCollection();
services.AddLogging(builder => builder.ClearProviders());
services.AddDbContext<LinxContext>(options => options.UseSqlite(database));
services.AddSingleton(hardware);
services.AddMediatR(options => options.RegisterServicesFromAssemblyContaining<HardwareHandler>());
services.AddTransient(typeof(IPipelineBehavior<,>), typeof(LoggingBehavior<,>));
using var provider = services.BuildServiceProvider();
using (var scope = provider.CreateScope()) await scope.ServiceProvider.GetRequiredService<LinxContext>().Database.EnsureCreatedAsync();
MainStorage.SelectBattery = new BatteryTypeInfo { Count = 3, Column = 1 };
var messages = new System.Collections.Concurrent.ConcurrentQueue<string>();
var processor = new PlcCaptureProcessor(provider.GetRequiredService<IServiceScopeFactory>(), new CapturedLogger<PlcCaptureProcessor>(messages));
var workflow = new PlcCaptureWorkflow(settings, modbus, socket, processor.CaptureAsync, new CapturedLogger<PlcCaptureWorkflow>(messages));
await workflow.PollOnceAsync(default); await workflow.CurrentJob;
Check(hardware.Calls == 1, "one PLC trigger must execute detection exactly once, even with missing codes");
Check(await FakeWcs.ReadAsync(peer, "A,ERROR,ERROR") == "A,ERROR,ERROR", "first missing scan must upload ERROR without another detection");
Check(plcServer.Results.ToArray().SequenceEqual(new[] { 0, 2 }), "single missing scan must clear 301 then report 2");
Check(messages.Any(message => message.Contains("总耗时=") && message.Contains("不含WCS校验及PLC放行")) &&
    messages.Any(message => message.Contains("ERROR=2")), "logs must report missing-code counts and capture-to-send duration without claiming release");
await workflow.PollOnceAsync(default); await workflow.PollOnceAsync(default);
Check(hardware.Calls == 1, "sustained high trigger must not recapture");
plcServer.Fault = "exception";
try { await workflow.PollOnceAsync(default); } catch (IOException) { }
plcServer.Fault = "";
await workflow.PollOnceAsync(default);
Check(hardware.Calls == 1, "recovering a poll connection must not replay the same high signal");
plcServer.Signal = 0; await workflow.PollOnceAsync(default);
hardware.Partial = false;
plcServer.Signal = 1; await workflow.PollOnceAsync(default); await workflow.CurrentJob;
Check(await FakeWcs.ReadAsync(peer, "A,B,C") == "A,B,C", "new PLC trigger must perform a fresh scan and send its own results");
Check(hardware.Calls == 2, "external PLC retrigger must execute exactly one new detection");
Check(plcServer.Results.ToArray().SequenceEqual(new[] { 0, 2, 0, 1 }), "new complete scan reports 1 without treating it as tray release");
using (var scope = provider.CreateScope())
{
    var rows = await scope.ServiceProvider.GetRequiredService<LinxContext>().PalletLogs.ToListAsync();
    Check(rows.Count == 2 && rows[0].BatteryInfo[1].BatteryCode == "ERROR", "one log per external request, preserving the earlier failed result");
}
hardware.Partial = false;
var writesBeforeSocketCapture = plcServer.Results.Count;
var callsBeforeSocketCommand = hardware.Calls;
using var commandSocket = new WcsSocketClient(settings, NullLogger<WcsSocketClient>.Instance, new TestLoopbackRouteResolver());
await commandSocket.StartAsync(default);
commandSocket.CaptureRequested += () => workflow.TryStartCapture(false, default);
using var commandPeer = await wcsServer.NextConnectionAsync();
await Until(() => commandSocket.IsConnected);
await commandSocket.SendAsync("COMMANDTEST", default);
Check(await FakeWcs.ReadAsync(commandPeer, "COMMANDTEST") == "COMMANDTEST", "separate command test connection");
await commandPeer.GetStream().WriteAsync(Encoding.UTF8.GetBytes("+"));
await Task.Delay(150);
Check(hardware.Calls == callsBeforeSocketCommand && plcServer.Results.Count == writesBeforeSocketCapture,
    "commented Socket receive loop must not handle '+' capture commands");
await commandSocket.StopAsync(default);
var held = new TaskCompletionSource<PlcCaptureResult>(TaskCreationOptions.RunContinuationsAsynchronously);
var heldCalls = 0;
var heldWorkflow = new PlcCaptureWorkflow(settings, modbus, socket,
    _ => Interlocked.Increment(ref heldCalls) == 1 ? held.Task : Task.FromResult(new PlcCaptureResult(new[] { "A", "B", "C" })),
    NullLogger<PlcCaptureWorkflow>.Instance);
plcServer.Signal = 0; await heldWorkflow.PollOnceAsync(default);
Check(heldWorkflow.TryStartCapture(false, default), "first capture should start");
Check(!heldWorkflow.TryStartCapture(true, default), "overlapping PLC and Socket captures must be rejected");
plcServer.Signal = 1; await heldWorkflow.PollOnceAsync(default);
held.SetResult(new PlcCaptureResult(new[] { "A", "B", "C" })); await heldWorkflow.CurrentJob;
Check(await FakeWcs.ReadAsync(peer, "A,B,C") == "A,B,C", "held capture should complete once");
await heldWorkflow.PollOnceAsync(default); await heldWorkflow.CurrentJob;
Check(heldCalls == 2, "PLC high received during Socket capture must be admitted after that capture completes");
Check(await FakeWcs.ReadAsync(peer, "A,B,C") == "A,B,C", "pending PLC capture should upload once");
await heldWorkflow.PollOnceAsync(default);
Check(heldCalls == 2, "admitted pending PLC high must not repeat");
var beforeCancel = plcServer.Results.Count;
using (var cancelled = new CancellationTokenSource())
{
    var waiting = new PlcCaptureWorkflow(settings, modbus, socket,
        async token => { await Task.Delay(Timeout.Infinite, token); return new PlcCaptureResult(Array.Empty<string>()); }, NullLogger<PlcCaptureWorkflow>.Instance);
    waiting.TryStartCapture(true, cancelled.Token);
    await Until(() => plcServer.Results.Count > beforeCancel);
    cancelled.Cancel(); await waiting.CurrentJob;
    Check(plcServer.Results.Last() == 0, "cancellation must never write a successful completion");
}
peer.Dispose();
await Until(() => !socket.IsConnected);
var connectionsBeforeIdle = wcsServer.ConnectionCount;
var reconnectTime = System.Diagnostics.Stopwatch.StartNew();
await Task.Delay(1200);
Check(wcsServer.ConnectionCount == connectionsBeforeIdle, "WCS must not reconnect before the 10 second interval");
using var reconnectedPeer = await wcsServer.NextConnectionAsync();
await Until(() => socket.IsConnected);
Check(reconnectTime.Elapsed >= TimeSpan.FromSeconds(9.5), "WCS reconnect interval must be 10 seconds");
Check(!reconnectedPeer.GetStream().DataAvailable, "reconnect alone must never replay a tray result");
await socket.SendAsync("A,ERROR,C", default);
Check(await FakeWcs.ReadAsync(reconnectedPeer, "A,ERROR,C") == "A,ERROR,C", "reconnected WCS sends only an explicit new result");
testRoute.NetworkAvailable = false;
await Until(() => !socket.IsConnected);
Check(!socket.IsConnected, "loss of wired route must clear success even while the server remains alive");
await socket.StopAsync(default);
var missingWcs = new PlcCaptureWorkflow(settings, modbus, socket,
    _ => Task.FromResult(new PlcCaptureResult(new[] { "A", "B", "C" })), NullLogger<PlcCaptureWorkflow>.Instance);
missingWcs.TryStartCapture(true, default); await missingWcs.CurrentJob;
Check(plcServer.Results.TakeLast(2).SequenceEqual(new[] { 0, 2 }), "missing WCS must report failure, never local send success");
Check(plcServer.Requests.Where(bytes => bytes[7] == 6).All(bytes => bytes[8] == 1 && bytes[9] == 45),
    "all PLC writes must target result register 301, never trigger register 300 or a release register");
Console.WriteLine("PASS: fixed unit 1, one detection per trigger, ERROR/CSV, external PLC retrigger, feedback, no '+' capture, 10-second WCS reconnect without replay, mutex and shutdown");

public sealed class HardwareProbe { public int Calls; public bool Partial; }
public sealed class CapturedLogger<T>(System.Collections.Concurrent.ConcurrentQueue<string> messages) : ILogger<T>
{
    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
    public bool IsEnabled(LogLevel level) => true;
    public void Log<TState>(LogLevel level, EventId id, TState state, Exception? error, Func<TState, Exception?, string> formatter)
        => messages.Enqueue(formatter(state, error));
}
public sealed class HardwareHandler(HardwareProbe probe) : IRequestHandler<DetectCCDCommand, Either<string, DetectResult>>
{
    public Task<Either<string, DetectResult>> Handle(DetectCCDCommand request, CancellationToken cancellationToken)
    {
        var call = Interlocked.Increment(ref probe.Calls);
        CodeInfo[] codes = probe.Partial || call == 1
            ? [new("A", 1, new()), new(" noread ", 2, new()), new(" ERROR ", 3, new())]
            : [new("A", 1, new()), new("B", 2, new()), new("C", 3, new())];
        return Task.FromResult(Either<string, DetectResult>.Right(new DetectResult(new Arr<CodeInfo>(codes))));
    }
}
