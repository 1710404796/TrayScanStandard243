using System.Diagnostics;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using TrayScanStandard.Data;
using TrayScanStandard.Data.Models;
using TrayScanStandard.Mediator.Commands;
using TrayScanStandard.Models;
using TrayScanStandard.Models.CZPallet;

namespace TrayScanStandard.Apis.Plc;

/// <summary>One detection per PLC request; WCS and PLC decide whether a later request is needed.</summary>
public sealed class PlcCaptureProcessor(IServiceScopeFactory scopeFactory, ILogger<PlcCaptureProcessor> logger)
{
    public async Task<PlcCaptureResult> CaptureAsync(CancellationToken token)
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<LinxContext>();
        var battery = MainStorage.SelectBattery ?? await db.BatteryTypeInfos.AsNoTracking()
            .FirstOrDefaultAsync(item => item.Id == MainStorage.Saves.SelectBatteryId, token).ConfigureAwait(false);
        if (battery == null || battery.Count <= 0) throw new InvalidOperationException("未选择有效电芯型号，PLC任务无法拍照。");
        var mediator = scope.ServiceProvider.GetRequiredService<IMediator>();
        var codes = Enumerable.Repeat("ERROR", battery.Count).ToArray();
        token.ThrowIfCancellationRequested();
        var captureStarted = Stopwatch.GetTimestamp();
        logger.LogInformation("开始单次相机拍照及解码，预期通道数={Count}；不自动补扫。", battery.Count);
        try
        {
            var detection = await mediator.Send(new DetectCCDCommand(battery), token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            detection.Match(
                right =>
                {
                    foreach (var channel in right.Channels)
                    {
                        if (channel.Index >= 1 && channel.Index <= codes.Length)
                            codes[channel.Index - 1] = PlcCaptureResult.Normalize(channel.Code);
                    }
                    return 0;
                },
                error => { logger.LogWarning("本次识别失败，缺失条码以ERROR上报，不自动补扫: {Error}", error); return 0; });
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception exception) { logger.LogWarning(exception, "本次拍照解码异常，缺失条码以ERROR上报，不自动补扫。"); }
        logger.LogInformation("单次拍照解码结束，有效={Valid}/{Total}，ERROR={Missing}，耗时={ElapsedMs:F1}ms",
            codes.Count(code => code != "ERROR"), codes.Length, codes.Count(code => code == "ERROR"),
            Stopwatch.GetElapsedTime(captureStarted).TotalMilliseconds);
        var result = new PlcCaptureResult(codes) { CaptureStartedTimestamp = captureStarted };
        db.PalletLogs.Add(new PalletLog
        {
            Column = battery.Column, ChannelCount = battery.Count, PalletType = PalletType.组盘,
            BatteryInfo = codes.Select(code => new BatteryInfo
            {
                BatteryCode = code, BatteryLevel = code == "ERROR" ? BatteryLevel.ERROR : BatteryLevel.OK
            }).ToList()
        });
        await db.SaveChangesAsync(token).ConfigureAwait(false);
        return result;
    }
}
