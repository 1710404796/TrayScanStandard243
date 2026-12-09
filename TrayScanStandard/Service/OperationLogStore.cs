using System.Collections.ObjectModel;
using System.Windows;

namespace TrayScanStandard.Service
{
    /// <summary>
    /// 操作日志条目
    /// </summary>
    /// <param name="Timestamp"></param>
    /// <param name="Operator"></param>
    /// <param name="Action"></param>
    public sealed record OperationLogEntry(DateTime Timestamp, string Operator, string Action);

    /// <summary>
    /// 操作日志存储库
    /// </summary>
    public sealed class OperationLogStore
    {
        private const int MaxEntries = 2000;
        private readonly ObservableCollection<OperationLogEntry> _entries = [];

        public ReadOnlyObservableCollection<OperationLogEntry> Entries { get; }

        public OperationLogStore()
        {
            Entries = new ReadOnlyObservableCollection<OperationLogEntry>(_entries);
        }

        public void Add(string operatorName, string action)
        {
            void AddOnUiThread()
            {
                _entries.Insert(0, new OperationLogEntry(DateTime.Now, operatorName, action));
                while (_entries.Count > MaxEntries)
                {
                    _entries.RemoveAt(_entries.Count - 1);
                }
            }

            var dispatcher = Application.Current?.Dispatcher;
            if (dispatcher is null || dispatcher.CheckAccess())
            {
                AddOnUiThread();
            }
            else
            {
                dispatcher.BeginInvoke((Action)AddOnUiThread);
            }
        }
    }
}
