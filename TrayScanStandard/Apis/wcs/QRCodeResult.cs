namespace TrayScanStandard.Apis.Wcs;

public class QRCodeResult
{
    public ErrorType ErrorCode { get; set; }
    public Dictionary<int, string> Data { get; set; } = [];
}
