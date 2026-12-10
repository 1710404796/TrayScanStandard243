using Camera.Fs.Common;
using LanguageExt;
using LinxUniverse.Algo.Common;
using LinxUniverse.Utils;
using MugenCamera;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using TrayScanStandard.Attritubes;
using TrayScanStandard.Data.Models;
using TrayScanStandard.Models.CZPallet;

namespace TrayScanStandard.Models
{
    public class WcsSaves() : SaveBase("TrayScanStandard")
    {
        public CommunicationMode CommunicationMode { get; set; } = CommunicationMode.Wcs;
        public Apis.Plc.PlcSettings PlcSettings { get; set; } = new();

        public string IP { get; set; } = "127.0.0.1";

        public string Port { get; set; } = "50005";

        public string Port1 { get; set; } = "0";
        public Visibility BackGroundEnable { get; set; }

        public string TrayScanStandardName { get; set; } = string.Empty;
        public string Theme { get; set; } = "LightBlue";

        public XYLStage? Stage { get; set; } = null;
        public bool TwoOk { get; set; } = false;
        //public PLCCpuType PLCCpuType { get; set; } = PLCCpuType.小端;

        /// <summary>
        /// 日志删除天数
        /// </summary>
        public int LogDeleteDay { get; set; } = 180;


        /// <summary>
        /// 托盘条码规则
        /// </summary>
        public List<PalletTypeRule> PalletTypeRules { get; set; } = [];
        public bool TestMode { get; set; }
        public Dictionary<PowerEnum, Dictionary<RoleEnum, bool>> PowerTable { get; set; } = [];

        /// <summary>
        /// 相机连接地址
        /// </summary>
        public CameraSetting[] ConnectAddresses { get; set; } = Enumerable.Range(0,32).Select(s => new CameraSetting()).ToArray();

        /// <summary>
        /// 相机总数
        /// </summary>
        public int CameraCount { get; set; } = 2;

        //public Dictionary<string, string> ApiUrlTable { get; set; } = new();

        /// <summary>
        /// 语言
        /// </summary>
        public int Lang { get; set; }
        public OKNGCnt OKNGCnt { get; set; } = new();

        /// <summary>
        /// 电芯型号选择
        /// </summary>
        public int SelectBatteryId { get; set; } = 0;
        public LightInfo[] LightInfos { get; set; } = [];

        /// <summary>
        /// 拍照命令是否真的走物理相机
        /// </summary>
        public bool CameraEnable { get; set; } = false;
        
        /// <summary>
        /// BcrBorder控件的位置信息
        /// </summary>
        public Dictionary<int, BcrPosition> BcrPositions { get; set; } = new();
        public bool IsAlgoEnable { get; set; } = true;
    }

    /// <summary>
    /// 光源信息
    /// </summary>
    /// <param name="Com">串口</param>
    /// <param name="Values">亮度值</param>
    /// <param name="Type">光源类型</param>
    public record LightInfo(string Com, int[] Values, LightType Type = LightType.Cognex);

    /// <summary>
    /// 相机设置
    /// </summary>
    public record CameraSetting()
    {
        /// <summary>
        /// 相机地址Key
        /// </summary>
        public CameraAddress CameraAddresses { get; set; } = new HKAddress(new Key(""));

        /// <summary>
        /// 曝光
        /// </summary>
        public int[] Exposure { get; set; } = Enumerable.Range(0, 3).Select(s => 100).ToArray();

        /// <summary>
        /// 备份曝光
        /// </summary>
        public int[] ExposureBackup { get; set; } = Enumerable.Range(0, 3).Select(s => 100).ToArray();
        //public static CameraSetting CreateDefault() =>
        //    new CameraSetting(
        //        new HKAddress(new Key("")),
        //        Enumerable.Range(0, 3).Select(s => 100).ToArray(),
        //        Enumerable.Range(0, 3).Select(s => 100).ToArray()
        //    );
    }
   

   

    public class BcrInfo
    {
        public string Key { get; set; } = string.Empty;

        public List<int> Exposure { get; set; } = [.. MainStorage.DefaultExp];

        public float Gamma { get; set; } = 1.0f;
        public float Gain { get; set; } = 1f;

        public string DeviceCode { get; set; } = "ccd";
    }

    /// <summary>
    /// BcrBorder控件的位置信息
    /// </summary>
    public class BcrPosition
    {
        public double X { get; set; }
        public double Y { get; set; }
        public double Width { get; set; } = 320;
        public double Height { get; set; } = 320;
    }

    public class BarCodeRegionInfo
    {
        public int Top { get; set; } = 100;
        public int Left { get; set; } = 100;
        public int Width { get; set; } = 600;
        public int Height { get; set; } = 600;

        public int ChannelIdx { get; set; } = 0;

        public ROI ToROI()
        {
            return new ROI(new LinxUniverse.Common.Rect<float>(Left, Top, Width, Height), ChannelIdx);
        } 

    }
}
