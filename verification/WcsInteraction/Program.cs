using System.Net;
using System.IO;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using LanguageExt;
using LinxUniverse.Algo.Common;
using MediatR;
using Microsoft.AspNetCore.Builder;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using TrayScanStandard;
using TrayScanStandard.Apis.Wcs;
using TrayScanStandard.Data;
using TrayScanStandard.Data.Models;
using TrayScanStandard.Mediator.Commands;
using TrayScanStandard.Mediator.Behaviors;
using TrayScanStandard.Models;
using TrayScanStandard.ViewModel;

static void Check(bool condition, string message)
{
    if (!condition) throw new Exception("FAIL: " + message);
}

var modeProperty = typeof(WcsSaves).GetProperty("CommunicationMode");
Check(modeProperty != null, "old configuration must default to the new WCS communication mode");
var oldConfig = JsonSerializer.Deserialize<WcsSaves>("{\"Port\":\"50005\"}")!;
Check(Convert.ToInt32(modeProperty!.GetValue(oldConfig)) == 0, "old JSON must default to WCS");
var tempDirectory = Path.Combine(Path.GetTempPath(), "Tray266-Wcs-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(tempDirectory);
var originalDirectory = Environment.CurrentDirectory;
Environment.CurrentDirectory = tempDirectory;
File.WriteAllText("TrayScanStandard.json", "{\"Port\":\"50005\"}");
MainStorage.Init();
MainStorage.IsWcsEnable = true;
MainStorage.SelectBattery = new BatteryTypeInfo { Count = 3, Column = 1 };

using var database = new SqliteConnection("Data Source=:memory:");
await database.OpenAsync();
var probe = new CaptureProbe();
var builder = WebApplication.CreateBuilder();
builder.Logging.ClearProviders();
builder.WebHost.UseUrls("http://127.0.0.1:0");
builder.Services.AddControllers().AddApplicationPart(typeof(WcsController).Assembly);
builder.Services.AddDbContext<LinxContext>(options => options.UseSqlite(database));
builder.Services.AddSingleton(probe);
builder.Services.AddMediatR(options => options.RegisterServicesFromAssemblyContaining<ProbeHandler>());
builder.Services.AddTransient(typeof(IPipelineBehavior<,>), typeof(LoggingBehavior<,>));
await using var app = builder.Build();
app.MapControllers();
using (var scope = app.Services.CreateScope())
    await scope.ServiceProvider.GetRequiredService<LinxContext>().Database.EnsureCreatedAsync();
await app.StartAsync();
using var http = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
try
{
    foreach (var route in new[] { "/CaptureImage", "/CaptureImage/0", "/CaptureImage?port1=0" })
    {
        using var response = await http.PostAsync(route, null);
        Check(response.StatusCode == HttpStatusCode.OK, route + " should accept POST without required query arguments");
        var result = await response.Content.ReadFromJsonAsync<QRCodeResult>();
        Check(result?.ErrorCode == ErrorType.Successed && result.Data[1] == "CELL-001" && result.Data[2] == "ERROR",
            "capture result must preserve channel order and missing-channel markers");
    }
    Check(probe.Calls == 3, "each accepted HTTP request must execute detection once");
    using (var scope = app.Services.CreateScope())
    {
        var rows = await scope.ServiceProvider.GetRequiredService<LinxContext>().PalletLogs.ToListAsync();
        Check(rows.Count == 3 && rows[0].BatteryInfo[1].BatteryLevel == TrayScanStandard.Models.BatteryLevel.ERROR,
            "successful requests must save scan logs and mark missing codes as failures");
    }

    var viewModel = new SettingViewModel(null!);
    // Saving PLC mode now requires valid addresses; localhost is used only as configuration here.
    viewModel.Plc.PlcIp = "127.0.0.1";
    viewModel.Plc.WcsEndpoint = "127.0.0.1:30010";
    var runningPlcSettings = MainStorage.ActiveCommunication.Plc;
    var selectedMode = typeof(SettingViewModel).GetProperty("SelectedCommunicationMode")!;
    var portDraft = typeof(SettingViewModel).GetProperty("HttpListenPort")!;
    var saveSettings = typeof(SettingViewModel).GetMethod("SaveCommunicationSettings")!;
    var propertyNotifications = new List<string?>();
    viewModel.PropertyChanged += (_, change) => propertyNotifications.Add(change.PropertyName);
    selectedMode.SetValue(viewModel, Enum.ToObject(modeProperty.PropertyType, 1));
    portDraft.SetValue(viewModel, "51005");
    Check(propertyNotifications.Contains("SelectedCommunicationMode") && propertyNotifications.Contains("IsWcsTrigger") &&
        propertyNotifications.Contains("HttpListenPort"), "WPF mode and port bindings must notify the view, including port visibility");
    Check(Convert.ToInt32(modeProperty.GetValue(MainStorage.Saves)) == 0 && MainStorage.Saves.Port == "50005",
        "editing the dropdown and port must not change saved configuration");
    saveSettings.Invoke(viewModel, null);
    Check(MainStorage.Saves.PlcSettings.WcsEndpoint == "127.0.0.1:30010" &&
        MainStorage.Saves.PlcSettings.PlcIp == "127.0.0.1" &&
        MainStorage.ActiveCommunication.Plc == runningPlcSettings,
        "saving PLC fields must preserve the running immutable configuration until restart");
    File.WriteAllText("TrayScanStandard.json", JsonSerializer.Serialize(MainStorage.Saves));
    MainStorage.SaveManager.Load();
    using (var response = await http.PostAsync("/CaptureImage", null))
        Check(response.StatusCode == HttpStatusCode.OK, "saved mode changes must not affect the running WCS mode");

    foreach (var invalidPort in new[] { "70000", "0", "-1", "abc", "" })
    {
        portDraft.SetValue(viewModel, invalidPort);
        try { saveSettings.Invoke(viewModel, null); throw new Exception("FAIL: invalid port was accepted"); }
        catch (System.Reflection.TargetInvocationException exception) when (exception.InnerException is ArgumentException) { }
    }
    Check(MainStorage.Saves.Port == "51005", "invalid port must not overwrite the last valid settings");

    MainStorage.IsWcsEnable = false;
    using (var response = await http.PostAsync("/CaptureImage", null))
        Check(response.StatusCode == HttpStatusCode.ServiceUnavailable, "startup must return promptly instead of waiting forever");
    MainStorage.IsWcsEnable = true;
    var battery = MainStorage.SelectBattery;
    MainStorage.SelectBattery = null;
    using (var response = await http.PostAsync("/CaptureImage", null))
        Check((await response.Content.ReadFromJsonAsync<QRCodeResult>())?.ErrorCode != ErrorType.Successed,
            "missing battery must not trigger a successful scan");
    MainStorage.SelectBattery = battery;

    probe.Fail = true;
    using (var response = await http.PostAsync("/CaptureImage", null))
        Check((await response.Content.ReadFromJsonAsync<QRCodeResult>())?.ErrorCode == ErrorType.CameraError,
            "hardware failures must return without an interactive message box");
    probe.Fail = false;
    probe.Throw = true;
    using (var response = await http.PostAsync("/CaptureImage", null))
        Check((await response.Content.ReadFromJsonAsync<QRCodeResult>())?.ErrorCode == ErrorType.CameraError,
            "exceptions swallowed by the production logging pipeline must not produce success");
    probe.Throw = false;
    var logCountBeforeCancellation = 0;
    using (var scope = app.Services.CreateScope())
    {
        logCountBeforeCancellation = await scope.ServiceProvider.GetRequiredService<LinxContext>().PalletLogs.CountAsync();
        Check(logCountBeforeCancellation == 4, "missing battery, returned failures and thrown exceptions must not save scan logs");
    }
    probe.Hold = true;
    var first = http.PostAsync("/CaptureImage", null);
    await probe.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
    using (var second = await http.PostAsync("/CaptureImage", null))
        Check(second.StatusCode == HttpStatusCode.Conflict, "overlapping WCS requests must not operate the camera twice");
    probe.Release.TrySetResult();
    using (var response = await first) Check(response.IsSuccessStatusCode, "first capture should complete");
    probe.Hold = false;

    probe.Entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
    probe.Release = new(TaskCreationOptions.RunContinuationsAsynchronously);
    probe.Hold = true;
    using (var disconnect = new CancellationTokenSource())
    {
        var cancelledRequest = http.PostAsync("/CaptureImage", null, disconnect.Token);
        await probe.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        disconnect.Cancel();
        try { using var ignored = await cancelledRequest; throw new Exception("FAIL: disconnected request completed normally"); }
        catch (OperationCanceledException) { }
        await probe.Cancelled.Task.WaitAsync(TimeSpan.FromSeconds(5));
    }
    probe.Hold = false;
    for (var attempt = 0; ; attempt++)
    {
        using var response = await http.PostAsync("/CaptureImage", null);
        if (response.IsSuccessStatusCode) break;
        Check(attempt < 20 && response.StatusCode == HttpStatusCode.Conflict, "cancelled request must release the capture lock");
        await Task.Delay(50);
    }
    using (var scope = app.Services.CreateScope())
        Check(await scope.ServiceProvider.GetRequiredService<LinxContext>().PalletLogs.CountAsync() == logCountBeforeCancellation + 2,
            "disconnected request must not save a successful scan log");

    var calls = probe.Calls;
    MainStorage.Init();
    using (var response = await http.PostAsync("/CaptureImage", null))
        Check(response.StatusCode == HttpStatusCode.Conflict, "after restart PLC mode must reject WCS capture");
    Check(probe.Calls == calls, "PLC mode must not invoke WCS detection");
    Console.WriteLine("PASS: old configuration, draft/save/restart, ports, both WCS routes, JSON, logs, readiness, failures, concurrency and cancellation");
}
finally
{
    await app.StopAsync();
    Environment.CurrentDirectory = originalDirectory;
    // Keep generated artifacts inside this unique temporary directory for diagnosis.
}

public sealed class CaptureProbe
{
    public int Calls;
    public bool Fail;
    public bool Throw;
    public bool Hold;
    public TaskCompletionSource Entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public TaskCompletionSource Release = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public TaskCompletionSource Cancelled = new(TaskCreationOptions.RunContinuationsAsynchronously);
}

public sealed class ProbeHandler(CaptureProbe probe) : IRequestHandler<DetectCCDCommand, Either<string, DetectResult>>
{
    public async Task<Either<string, DetectResult>> Handle(DetectCCDCommand request, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref probe.Calls);
        if (probe.Hold)
        {
            probe.Entered.TrySetResult();
            try { await probe.Release.Task.WaitAsync(cancellationToken); }
            catch (OperationCanceledException) { probe.Cancelled.TrySetResult(); throw; }
        }
        if (probe.Fail) return Either<string, DetectResult>.Left("test camera unavailable");
        if (probe.Throw) throw new InvalidOperationException("test hardware exception");
        return Either<string, DetectResult>.Right(new DetectResult(new Arr<CodeInfo>(new[]
        {
            new CodeInfo("CELL-003", 3, new()), new CodeInfo("CELL-001", 1, new())
        })));
    }
}
