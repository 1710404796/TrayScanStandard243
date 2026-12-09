
namespace TrayScanStandard.Models.CZPallet
{
    /// <summary>
    /// 托盘
    /// </summary>
    public class Pallet : XYLStation
    {
        public Pallet(int insideNum, string name) : base(insideNum, name)
        {
            ChannelNum = 2;
        }

            public int PalletId { get; set; }
        public PalletType Type { get; set; }

        public bool CheckCodeRegular(string? code = null)
        {
            code ??= PalletCode;

            if (code.Length < 2) return false;
            return MainStorage.Saves.PalletTypeRules.Any(s => s.CheckOk(code));
        }

    }


        /// <summary>
        /// 托盘类型
        /// </summary>
        public enum PalletType
    {
        //拆盘,
        组盘,
        //异常口,
        //假电芯盘,
        //筛选,
    }
}