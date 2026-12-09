using LinxUniverse.Algo.Common;
using MediatR;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using TrayScanStandard.Data.Models;

namespace TrayScanStandard.Mediator.Commands
{
    /// <summary>
    /// 保存数据框命令
    /// </summary>
    /// <param name="DataFrame"></param>
    public record SaveDataFrameCommand(DataFrame DataFrame) : IRequest;

    /// <summary>
    /// 数据框
    /// </summary>
    /// <param name="Images"></param>
    /// <param name="batteryTypeInfo"></param>
    /// <param name="CodeInfos"></param>
    public record DataFrame(CamImages[] Images, BatteryTypeInfo batteryTypeInfo, CodeInfo[] CodeInfos);

    /// <summary>
    /// 照片
    /// </summary>
    /// <param name="Serial"></param>
    /// <param name="ImagesPath"></param>
    public record CamImages(string Serial, ImageInfo[] ImagesPath);

    /// <summary>
    /// 图片信息
    /// </summary>
    /// <param name="Path"></param>
    /// <param name="Exposure"></param>
    public record ImageInfo(string Path, int Exposure);
}
