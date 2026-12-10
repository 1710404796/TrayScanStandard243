using MediatR;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using TrayScanStandard.Data;
using TrayScanStandard.Data.Models;
using TrayScanStandard.Mediator.Commands;
using TrayScanStandard.Models;

namespace TrayScanStandard.Apis.Wcs;

[ApiController]
[Route("[controller]")]
public class WcsController(LinxContext linxContext, IMediator mediator, ILogger<WcsController> logger) : ControllerBase
{
    private const string MissingCode = "ERROR";
    private static readonly SemaphoreSlim CaptureLock = new(1, 1);
    public static IDisposable? TryPauseForSettings() => CaptureLock.Wait(0) ? new CapturePause() : null;
    private sealed class CapturePause : IDisposable
    {
        private int _released;
        public void Dispose() { if (Interlocked.Exchange(ref _released, 1) == 0) CaptureLock.Release(); }
    }

    // Keep the 243 path form as well as 266's parameter-free endpoint.
    [HttpPost("/CaptureImage")]
    [HttpPost("/CaptureImage/{port1}")]
    public async Task<ActionResult<QRCodeResult>> Delect([FromRoute] string? port1 = null)
    {
        if (MainStorage.ActiveCommunication.Mode != CommunicationMode.Wcs)
            return Conflict(new { message = "当前为plc触发模式，不接受WCS拍照请求。" });
        if (!MainStorage.IsWcsEnable)
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new { message = "设备正在初始化，请稍后重试。" });

        var token = HttpContext.RequestAborted;
        if (!await CaptureLock.WaitAsync(0, token))
            return Conflict(new { message = "拍照任务正在执行，请等待本次任务完成。" });

        try
        {
            var battery = MainStorage.SelectBattery;
            if (battery is null)
                return new QRCodeResult { ErrorCode = ErrorType.ERROR };

            //logger.LogInformation("收到WCS拍照任务，来源={RemoteIp}，路径参数={Port1}", HttpContext.Connection.RemoteIpAddress, port1);
            var result = await mediator.Send(new DetectCCDCommand(battery), token);
            if (result.IsLeft)
            {
                result.IfLeft(error => logger.LogError("WCS拍照检测失败: {Error}", error));
                return new QRCodeResult { ErrorCode = ErrorType.CameraError };
            }

            var channels = result.Match(right => right.Channels.ToDictionary(channel => channel.Index, channel => channel.Code),
                _ => new Dictionary<int, string>());
            var codes = Enumerable.Range(1, battery.Count).ToDictionary(index => index, index =>
                channels.TryGetValue(index, out var code) && !string.IsNullOrWhiteSpace(code) && code != "noread"
                    ? code : MissingCode);
            linxContext.PalletLogs.Add(new PalletLog
            {
                Column = battery.Column,
                PalletType = Models.CZPallet.PalletType.组盘,
                ChannelCount = battery.Count,
                BatteryInfo = codes.Values.Select(code => new BatteryInfo
                {
                    BatteryCode = code,
                    BatteryLevel = code == MissingCode ? BatteryLevel.ERROR : BatteryLevel.OK
                }).ToList()
            });
            await linxContext.SaveChangesAsync(token);
            logger.LogInformation("WCS拍照任务完成，返回通道数={Count}", codes.Count);
            return new QRCodeResult { ErrorCode = ErrorType.Successed, Data = codes };
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "WCS拍照任务执行失败");
            return new QRCodeResult { ErrorCode = ErrorType.CameraError };
        }
        finally
        {
            CaptureLock.Release();
        }
    }
}
