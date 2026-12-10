namespace TrayScanStandard.Models;

public enum CommunicationMode
{
    Wcs = 0,
    Plc = 1
}

/// <summary>Mode is selected at startup; validated parameters can be replaced on save.</summary>
public sealed record CommunicationSettings(CommunicationMode Mode, int HttpPort)
{
    public Apis.Plc.PlcSettings Plc { get; init; } = new();

    public static CommunicationSettings Create(CommunicationMode mode, string port, Apis.Plc.PlcSettings? plc = null)
    {
        if (!Enum.IsDefined(mode))
            throw new ArgumentException("请选择有效的通信触发方式。");
        if (!int.TryParse(port, out var number) || number is < 1 or > 65535)
            throw new ArgumentException("本地 HTTP 监听端口必须为 1～65535 的整数。");
        var options = plc ?? new Apis.Plc.PlcSettings();
        return new CommunicationSettings(mode, number) { Plc = mode == CommunicationMode.Plc ? options.Validate() : options with { } };
    }
}
