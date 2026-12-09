using MediatR;
using TrayScanStandard.Mediator.Commands;

namespace TrayScanStandard.Utils
{
    public class LoginHelper
    {
        static string[] powerType = ["操作员", "ME工程师", "系统管理员", "admin"];
        public static int GetPowerId(string id)
        {
            return System.Array.IndexOf(powerType, id) + 1;
        }
        public static string GetPowerName(int id)
        {
            return powerType[id - 1];

        }
        // 只有返回值的时候采用 无需-1
        public static string GetPowerName(string id)
        {
            return GetPowerName(int.Parse(id));
        }
        public static Task<bool> Login(string rfid)
        {
            if (string.IsNullOrWhiteSpace(rfid))
            {
                return Task.FromResult(false);
            }

            return App.GetService<IMediator>().Send(new LoginCommand(rfid.Trim()));
        }
    }
}
