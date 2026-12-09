using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using TrayScanStandard.Data;
using TrayScanStandard.Data.Models;
using TrayScanStandard.Service;

namespace TrayScanStandard.ViewModel
{
    public partial class OperationLogViewModel : ObservableRecipient
    {
        private const int PageSize = 50;
        private readonly OperationLogStore _store;
        private readonly LinxContext _context;
        private readonly ILogger<OperationLogViewModel> _logger;
        private readonly SemaphoreSlim _queryGate = new(1, 1);
        private INotifyCollectionChanged EntriesCollection => _store.Entries;
        private DateTime? _appliedStartTime;
        private DateTime? _appliedEndExclusive;
        private bool _isActive;

        [ObservableProperty]
        private ObservableCollection<OperationLogEntry> _pageEntries = [];

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(CanGoPrevious))]
        [NotifyPropertyChangedFor(nameof(CanGoNext))]
        [NotifyPropertyChangedFor(nameof(PageSummary))]
        private int _currentPage = 1;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(CanGoNext))]
        [NotifyPropertyChangedFor(nameof(PageSummary))]
        private int _totalPages = 1;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(PageSummary))]
        private int _totalCount;

        [ObservableProperty]
        private string _pageInput = "1";

        [ObservableProperty]
        private DateTime? _startTime = DateTime.Today.AddDays(-30);

        [ObservableProperty]
        private DateTime? _endTime = DateTime.Today;

        public bool CanGoPrevious => CurrentPage > 1;
        public bool CanGoNext => CurrentPage < TotalPages;
        public string PageSummary => $"第 {CurrentPage} / {TotalPages} 页，共 {TotalCount} 条";

        public OperationLogViewModel(
            OperationLogStore store,
            LinxContext context,
            ILogger<OperationLogViewModel> logger)
        {
            _store = store;
            _context = context;
            _logger = logger;
        }

        public async Task ActivateAsync()
        {
            if (!_isActive)
            {
                EntriesCollection.CollectionChanged += Entries_CollectionChanged;
                _isActive = true;
            }

            await Search();
        }

        public void Deactivate()
        {
            if (_isActive)
            {
                EntriesCollection.CollectionChanged -= Entries_CollectionChanged;
                _isActive = false;
            }
        }

        [RelayCommand]
        public async Task Search()
        {
            if (StartTime.HasValue && EndTime.HasValue &&
                StartTime.Value.Date > EndTime.Value.Date)
            {
                MessageBox.Show("开始日期不能晚于结束日期。", "时间范围无效",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            _appliedStartTime = StartTime?.Date;
            _appliedEndExclusive = EndTime.HasValue &&
                EndTime.Value.Date < DateTime.MaxValue.Date
                    ? EndTime.Value.Date.AddDays(1)
                    : null;
            await RefreshResultsAsync(resetPage: true);
        }

        [RelayCommand]
        private async Task PreviousPage()
        {
            if (CanGoPrevious)
            {
                CurrentPage--;
                await RefreshPageAsync();
            }
        }

        [RelayCommand]
        private async Task NextPage()
        {
            if (CanGoNext)
            {
                CurrentPage++;
                await RefreshPageAsync();
            }
        }

        [RelayCommand]
        private async Task GoToPage()
        {
            if (!int.TryParse(PageInput, out var page) || page < 1 || page > TotalPages)
            {
                MessageBox.Show($"请输入 1 到 {TotalPages} 之间的页码。", "页码无效",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            CurrentPage = page;
            await RefreshPageAsync();
        }

        private async void Entries_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
        {
            await RefreshResultsAsync(resetPage: false);
        }

        private IQueryable<OperationLogRecord> CreateQuery()
        {
            var query = _context.OperationLogs.AsNoTracking();
            if (_appliedStartTime.HasValue)
            {
                query = query.Where(entry => entry.Timestamp >= _appliedStartTime.Value);
            }

            if (_appliedEndExclusive.HasValue)
            {
                query = query.Where(entry => entry.Timestamp < _appliedEndExclusive.Value);
            }

            return query;
        }

        private async Task RefreshResultsAsync(bool resetPage)
        {
            await _queryGate.WaitAsync();
            try
            {
                var query = CreateQuery();
                TotalCount = await query.CountAsync();
                TotalPages = Math.Max(1, (TotalCount + PageSize - 1) / PageSize);

                if (resetPage)
                {
                    CurrentPage = 1;
                }
                else if (CurrentPage > TotalPages)
                {
                    CurrentPage = TotalPages;
                }

                await LoadPageAsync(query);
            }
            catch (Exception exception)
            {
                _logger.LogError(exception, "查询操作日志失败.");
            }
            finally
            {
                _queryGate.Release();
            }
        }

        private async Task RefreshPageAsync()
        {
            await _queryGate.WaitAsync();
            try
            {
                await LoadPageAsync(CreateQuery());
            }
            catch (Exception exception)
            {
                _logger.LogError(exception, "加载操作日志页面失败.");
            }
            finally
            {
                _queryGate.Release();
            }
        }

        private async Task LoadPageAsync(IQueryable<OperationLogRecord> query)
        {
            var entries = await query
                .OrderByDescending(entry => entry.Timestamp)
                .ThenByDescending(entry => entry.Id)
                .Skip((CurrentPage - 1) * PageSize)
                .Take(PageSize)
                .Select(entry => new OperationLogEntry(
                    entry.Timestamp,
                    entry.Operator,
                    entry.Action))
                .ToListAsync();

            PageEntries = new ObservableCollection<OperationLogEntry>(entries);
            PageInput = CurrentPage.ToString();
        }
    }
}
