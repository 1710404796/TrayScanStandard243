namespace TrayScanStandard.Data.Models
{
    /// <summary>
    /// 操作记录
    /// </summary>
    public sealed class OperationLogRecord
    {
        public long Id { get; set; }
        public DateTime Timestamp { get; set; }
        public string Operator { get; set; } = string.Empty;
        public string Action { get; set; } = string.Empty;
    }
}
