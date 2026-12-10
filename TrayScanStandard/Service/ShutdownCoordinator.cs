namespace TrayScanStandard.Service;

/// <summary>Run cleanup once, keep the dispatcher responsive, always stop owned child processes.</summary>
public sealed class ShutdownCoordinator(Func<CancellationToken, Task> stopHost, Action disposeHost,
    Action stopOwnedProcesses, Action<Exception> report)
{
    private readonly object _sync = new();
    private Task? _completion;
    public Task StopAsync()
    {
        lock (_sync) return _completion ??= Task.Run(async () =>
        {
            try
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                await stopHost(timeout.Token).WaitAsync(timeout.Token).ConfigureAwait(false);
            }
            catch (Exception error) { report(error); }
            finally
            {
                try { disposeHost(); }
                catch (Exception error) { report(error); }
                finally
                {
                    try { stopOwnedProcesses(); }
                    catch (Exception error) { report(error); }
                }
            }
        });
    }
}
