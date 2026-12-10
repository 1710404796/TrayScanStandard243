using LinxUniverse.ProcessManager;

// Launch a real child that produces more output than a pipe buffer can hold.
// This catches invalid shell/redirection options and undrained output pipes.
using var manager = ProcessManagerFactory.Create();
var marker = Path.Combine(Path.GetTempPath(), $"tray-startup-{Guid.NewGuid():N}.txt");
var script = "1..10000 | ForEach-Object { [Console]::Out.WriteLine('output'); [Console]::Error.WriteLine('error') }; " +
    $"[IO.File]::WriteAllText('{marker.Replace("'", "''")}', 'ready'); Start-Sleep -Seconds 15";
var config = ProcessManagerFactory.CreateAdvancedProcessConfig(
    id: "startup-smoke",
    name: "Startup smoke test",
    executablePath: Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System),
        "WindowsPowerShell", "v1.0", "powershell.exe"),
    arguments: "-NoProfile -NonInteractive -EncodedCommand " +
        Convert.ToBase64String(System.Text.Encoding.Unicode.GetBytes(script)),
    autoStart: false,
    autoRestart: false);
Exception startupError = null;
manager.ProcessError += (_, e) => startupError = e.Exception;
if (!manager.RegisterProcess(config) || !await manager.StartProcessAsync(config.Id))
    throw new Exception("FAIL: child process did not start", startupError);
try
{
    for (var attempt = 0; attempt < 50 && !File.Exists(marker); attempt++)
        await Task.Delay(100);
    if (!File.Exists(marker))
        throw new Exception("FAIL: child output was blocked by full pipes");
    if (!manager.ProcessStatus.Any(p => p.Id == config.Id && p.State == ProcessState.Running))
        throw new Exception("FAIL: child process stopped unexpectedly");
}
finally
{
    await manager.StopProcessAsync(config.Id);
    if (File.Exists(marker)) File.Delete(marker);
}
Console.WriteLine("PASS: child process starts with redirected output and remains running");
