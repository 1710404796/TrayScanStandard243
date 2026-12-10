namespace TrayScanStandard.Apis.Plc;

/// <summary>Editable strings remain separate from the immutable running configuration.</summary>
public sealed class PlcSettingsEditor(PlcSettings saved)
{
    public string PlcIp { get; set; } = saved.PlcIp;
    public string ModbusPort { get; set; } = saved.ModbusPort.ToString();
    public string TriggerAddress { get; set; } = saved.TriggerAddress.ToString();
    public string ResultAddress { get; set; } = saved.ResultAddress.ToString();
    public string WcsEndpoint { get; set; } = saved.WcsEndpoint;
    public string LocalIp { get; set; } = saved.LocalIp;

    public PlcSettings Build()
    {
        static int Number(string value, string label) => int.TryParse(value, out var number)
            ? number : throw new ArgumentException($"{label}必须为整数。");
        return saved with
        {
            PlcIp = PlcIp.Trim(), ModbusPort = Number(ModbusPort, "Modbus端口"),
            TriggerAddress = Number(TriggerAddress, "触发寄存器"), ResultAddress = Number(ResultAddress, "结果寄存器"),
            WcsEndpoint = WcsEndpoint.Trim(), LocalIp = LocalIp.Trim()
        };
    }
}
