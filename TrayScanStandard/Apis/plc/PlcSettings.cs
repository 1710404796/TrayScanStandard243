using System.Net;
using System.Net.Sockets;

namespace TrayScanStandard.Apis.Plc;

public sealed record PlcSettings
{
    public string PlcIp { get; init; } = "";
    public int ModbusPort { get; init; } = 502;
    public const byte ModbusUnitId = 1;
    public const int PlcCycleMs = 2000;
    public const int WcsReconnectMs = 10000;
    public int TriggerAddress { get; init; } = 300;
    public int ResultAddress { get; init; } = 301;
    public int TriggerValue { get; init; } = 1;
    public int ResetValue { get; init; } = 0;
    public int OkValue { get; init; } = 1;
    public int NgValue { get; init; } = 2;
    public string WcsEndpoint { get; init; } = "";
    public string LocalIp { get; init; } = "";
    public int TimeoutMs { get; init; } = 2000;

    public IPEndPoint GetWcsEndpoint()
    {
        if (!IPEndPoint.TryParse(WcsEndpoint.Trim(), out var endpoint) || endpoint.Port is < 1 or > 65535 ||
            endpoint.AddressFamily != AddressFamily.InterNetwork)
            throw new ArgumentException("WCS地址请填写IPv4:端口，例如192.168.1.20:30010。");
        return endpoint;
    }

    public PlcSettings Validate()
    {
        if (!IPAddress.TryParse(PlcIp.Trim(), out var address) || address.AddressFamily != AddressFamily.InterNetwork)
            throw new ArgumentException("PLC IP请填写有效的IPv4地址。");
        if (ModbusPort is < 1 or > 65535)
            throw new ArgumentException("Modbus端口应为1～65535。");
        if (new[] { TriggerAddress, ResultAddress, TriggerValue, ResetValue, OkValue, NgValue }.Any(value => value is < 0 or > 65535))
            throw new ArgumentException("Modbus寄存器地址及数值应为0～65535。");
        if (TriggerAddress == ResultAddress || ResetValue == OkValue || ResetValue == NgValue || OkValue == NgValue)
            throw new ArgumentException("触发/结果地址应不同，清零/OK/NG反馈值应各不相同。");
        if (TimeoutMs is < 100 or > 60000)
            throw new ArgumentException("通信超时应为100～60000毫秒。");
        _ = GetWcsEndpoint();
        if (!string.IsNullOrWhiteSpace(LocalIp) &&
            (!IPAddress.TryParse(LocalIp.Trim(), out var local) || local.AddressFamily != AddressFamily.InterNetwork))
            throw new ArgumentException("本地设备IP应为空或有效的IPv4地址。");
        return this with { PlcIp = PlcIp.Trim(), WcsEndpoint = WcsEndpoint.Trim(), LocalIp = LocalIp.Trim() };
    }
}
