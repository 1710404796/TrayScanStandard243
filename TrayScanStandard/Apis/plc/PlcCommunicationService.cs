using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace TrayScanStandard.Apis.Plc;

public sealed class PlcCommunicationService(PlcSettings settings, ModbusTcpClient plc, WcsSocketClient wcs,
    PlcCaptureProcessor capture, ILogger<PlcCaptureWorkflow> workflowLogger, ILogger<PlcCommunicationService> logger) : BackgroundService
{
    private readonly SemaphoreSlim _pollGate = new(1, 1);
    private readonly PlcCaptureWorkflow _workflow = new(settings, plc, wcs, capture.CaptureAsync, workflowLogger);
    private volatile bool _paused;
    public bool IsBusy => _workflow.IsBusy;
    public event Action<bool>? ConnectionChanged;
    public bool HandledHigh { get => _workflow.HandledHigh; set => _workflow.HandledHigh = value; }
    public async Task PauseForSettingsAsync(CancellationToken token)
    {
        await _pollGate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            if (_workflow.IsBusy) throw new InvalidOperationException("拍照任务执行中，请在本盘完成后保存通信参数。");
            _paused = true;
        }
        finally { _pollGate.Release(); }
    }
    public void Resume() => _paused = false;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var workflow = _workflow;
        void OnSocketCapture()
        {
            if (workflow.IsBusy)
            {
                logger.LogWarning("扫码任务执行中，忽略WCS重复触发。");
                return;
            }
            _ = OnSocketCaptureAsync();
        }
        async Task OnSocketCaptureAsync()
        {
            try
            {
                await _pollGate.WaitAsync(stoppingToken).ConfigureAwait(false);
                try
                {
                    if (!_paused && MainStorage.IsWcsEnable && !stoppingToken.IsCancellationRequested)
                        workflow.TryStartCapture(false, stoppingToken);
                }
                finally { _pollGate.Release(); }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
            catch (Exception error) { logger.LogWarning(error, "WCS Socket触发失败。"); }
        }
        wcs.CaptureRequested += OnSocketCapture;
        bool? lastConnected = null;
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                if (_paused)
                {
                    await Task.Delay(200, stoppingToken).ConfigureAwait(false);
                    continue;
                }
                var connected = false;
                try
                {
                    await _pollGate.WaitAsync(stoppingToken).ConfigureAwait(false);
                    try
                    {
                        if (_paused) continue;
                        if (MainStorage.IsWcsEnable) await workflow.PollOnceAsync(stoppingToken).ConfigureAwait(false);
                        else await plc.ReadTriggerAsync(stoppingToken).ConfigureAwait(false);
                        connected = true;
                    }
                    finally { _pollGate.Release(); }
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
                catch (Exception exception)
                {
                    if (lastConnected != false) logger.LogWarning(exception, "PLC Modbus轮询失败: {Ip}:{Port}", settings.PlcIp, settings.ModbusPort);
                }
                if (connected != lastConnected)
                {
                    lastConnected = connected;
                    logger.LogInformation("PLC Modbus状态={Connected}，触发地址={Trigger}，结果地址={Result}", connected, settings.TriggerAddress, settings.ResultAddress);
                    ConnectionChanged?.Invoke(connected);
                }
                await Task.Delay(PlcSettings.PlcCycleMs, stoppingToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
        finally
        {
            wcs.CaptureRequested -= OnSocketCapture;
            ConnectionChanged?.Invoke(false);
            try { await workflow.CurrentJob.ConfigureAwait(false); }
            catch (Exception exception) { logger.LogWarning(exception, "PLC扫码任务停止时异常。"); }
        }
    }
}
