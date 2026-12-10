using Microsoft.Extensions.Logging;
using System.Diagnostics;

namespace TrayScanStandard.Apis.Plc;

public sealed record PlcCaptureResult(IReadOnlyList<string> Codes)
{
    public long CaptureStartedTimestamp { get; init; }
    public static string Normalize(string? code)
    {
        // Check delimiters before trimming so CR/LF never enter the CSV payload.
        if (string.IsNullOrWhiteSpace(code) || code.IndexOfAny([',', '\r', '\n', '\0']) >= 0) return "ERROR";
        var value = code.Trim();
        return value.Equals("noread", StringComparison.OrdinalIgnoreCase) || value.Equals("ERROR", StringComparison.OrdinalIgnoreCase)
            ? "ERROR" : value;
    }
    public bool IsComplete => Codes.Count > 0 && Codes.All(code => Normalize(code) != "ERROR");
    public string Payload => string.Join(",", Codes.Select(Normalize));
}

public sealed class PlcCaptureWorkflow(PlcSettings settings, ModbusTcpClient plc, WcsSocketClient wcs,
    Func<CancellationToken, Task<PlcCaptureResult>> capture, ILogger<PlcCaptureWorkflow> logger)
{
    private readonly SemaphoreSlim _jobLock = new(1, 1);
    private bool _lastHigh;
    public bool HandledHigh { get => _lastHigh; set => _lastHigh = value; }
    public bool IsBusy => _jobLock.CurrentCount == 0;
    public Task CurrentJob { get; private set; } = Task.CompletedTask;

    public async Task PollOnceAsync(CancellationToken token)
    {
        var signal = await plc.ReadTriggerAsync(token).ConfigureAwait(false);
        var high = signal == settings.TriggerValue;
        if (!high) { _lastHigh = false; return; }
        // A held PLC request remains pending while a Socket-origin capture owns the camera.
        if (!_lastHigh && TryStartCapture(true, token)) _lastHigh = true;
    }

    public bool TryStartCapture(bool writePlcStatus, CancellationToken token)
    {
        if (!_jobLock.Wait(0))
        {
            logger.LogWarning("扫码任务执行中，忽略重复触发。");
            return false;
        }
        CurrentJob = RunAsync(writePlcStatus, token);
        return true;
    }

    private async Task RunAsync(bool writePlcStatus, CancellationToken token)
    {
        var process = Stopwatch.StartNew();
        var phase = "准备拍照";
        try
        {
            if (writePlcStatus)
            {
                logger.LogInformation("收到PLC拍照请求，触发地址={Address}，触发值={Value}", settings.TriggerAddress, settings.TriggerValue);
                await plc.WriteResultAsync((ushort)settings.ResetValue, token).ConfigureAwait(false);
                logger.LogInformation("PLC扫码状态已清零：地址={Address}，值={Value}", settings.ResultAddress, settings.ResetValue);
            }
            phase = "拍照解码";
            var result = await capture(token).ConfigureAwait(false);
            phase = "上报WCS";
            logger.LogInformation("开始向WCS上报电芯数据，通道数={Count}，ERROR={Missing}", result.Codes.Count,
                result.Codes.Count(code => PlcCaptureResult.Normalize(code) == "ERROR"));
            var sending = Stopwatch.StartNew();
            await wcs.SendAsync(result.Payload, token).ConfigureAwait(false);
            var totalMs = result.CaptureStartedTimestamp > 0
                ? Stopwatch.GetElapsedTime(result.CaptureStartedTimestamp).TotalMilliseconds : process.Elapsed.TotalMilliseconds;
            logger.LogInformation("WCS本地发送完成，发送耗时={SendMs:F1}ms；拍照→解码→上报发送完成总耗时={TotalMs:F1}ms（不含WCS校验及PLC放行）",
                sending.Elapsed.TotalMilliseconds, totalMs);
            phase = "回写PLC扫码状态";
            if (writePlcStatus)
            {
                await plc.WriteResultAsync((ushort)(result.IsComplete ? settings.OkValue : settings.NgValue), token).ConfigureAwait(false);
                logger.LogInformation("PLC扫码/发送状态已反馈：地址={Address}，值={Value}", settings.ResultAddress,
                    result.IsComplete ? settings.OkValue : settings.NgValue);
            }
            logger.LogInformation("本盘扫码/发送完成。完整={Complete}；业务确认及托盘放行由WCS负责。", result.IsComplete);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            logger.LogInformation("扫码任务取消，阶段={Phase}，已耗时={ElapsedMs:F1}ms", phase, process.Elapsed.TotalMilliseconds);
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "扫码任务失败，阶段={Phase}，已耗时={ElapsedMs:F1}ms；不自动补扫或补发。", phase, process.Elapsed.TotalMilliseconds);
            if (writePlcStatus)
            {
                try { await plc.WriteResultAsync((ushort)settings.NgValue, token).ConfigureAwait(false); }
                catch (Exception feedbackError) { logger.LogError(feedbackError, "PLC异常结果回写失败。"); }
            }
        }
        finally { _jobLock.Release(); }
    }
}
