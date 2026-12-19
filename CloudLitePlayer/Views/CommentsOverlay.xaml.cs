using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using CloudLitePlayer.Models;
using CloudLitePlayer.Services;

namespace CloudLitePlayer.Views;

/// <summary>
/// Ephemeral, lazily instantiated comments drawer for NetEase and QQ Music songs/albums.
/// Caps retained comments at MaxRetainedItems and keeps avatars in an isolated 32px pool.
/// </summary>
public partial class CommentsOverlay : UserControl, IDisposable
{
    public const int PageSize = 20;
    public const int MaxRetainedItems = 100;

    public delegate Task<CommentPageResult> FetchCommentsDelegate(
        CommentTarget target,
        CommentSortMode sortMode,
        int pageIndex,
        int pageSize,
        string cursor,
        CancellationToken ct);

    private readonly FetchCommentsDelegate _fetchComments;
    private readonly bool _ultraLowMemoryMode;
    private readonly CommentAvatarPool _avatarPool;
    private readonly ObservableCollection<CommentItem> _items = [];

    private CommentTarget? _target;
    private CommentSortMode _sortMode = CommentSortMode.Hot;
    private CancellationTokenSource? _loadCts;
    private CancellationTokenSource? _avatarCts;
    private int _loadGeneration;
    private int _nextPageIndex;
    private int _windowStartPage;
    private string _nextCursor = string.Empty;
    private int _totalCount;
    private bool _hasMore;
    private bool _isLoading;
    private int _failedPageIndex;
    private string _failedCursor = string.Empty;
    private bool _failedReplaceExisting;
    private bool _disposed;

    public event Action? CloseRequested;

    public int RetainedCount => _items.Count;
    public int CachedAvatarCount => _avatarPool.CachedCount;
    public CommentTarget? CurrentTarget => _target;

    public CommentsOverlay(
        FetchCommentsDelegate fetchComments,
        Func<string, CancellationToken, Task<byte[]?>>? fetchAvatarBytes = null,
        bool ultraLowMemoryMode = false)
    {
        ArgumentNullException.ThrowIfNull(fetchComments);
        _fetchComments = fetchComments;
        _ultraLowMemoryMode = ultraLowMemoryMode;
        _avatarPool = new CommentAvatarPool(ultraLowMemoryMode ? null : fetchAvatarBytes);

        InitializeComponent();
        CommentsList.ItemsSource = _items;
        UpdateSortTabVisuals();
    }

    public Task SetTargetAsync(CommentTarget target)
    {
        if (_disposed) return Task.CompletedTask;
        _target = target;
        UpdateHeaderVisuals(target);
        return ReloadAsync(resetWindow: true);
    }

    private void UpdateHeaderVisuals(CommentTarget target)
    {
        HeaderTitleText.Text = target.TargetType == CommentTargetType.Album ? "专辑评论" : "歌曲评论";
        SourceBadgeText.Text = target.Source == MusicSource.QQ ? "QQ 音乐" : "网易云";
        TargetTitleText.Text = string.IsNullOrWhiteSpace(target.Subtitle)
            ? target.Title
            : $"{target.Title} · {target.Subtitle}";
    }

    private void UpdateSortTabVisuals()
    {
        bool hot = _sortMode == CommentSortMode.Hot;
        ApplyTabStyle(SortHotBtn, hot);
        ApplyTabStyle(SortLatestBtn, !hot);
    }

    private static void ApplyTabStyle(Button btn, bool active)
    {
        if (active)
        {
            btn.SetResourceReference(BackgroundProperty, "ThemeAccentSoftBrush");
            btn.SetResourceReference(BorderBrushProperty, "ThemeAccentBrush");
            btn.SetResourceReference(ForegroundProperty, "ThemeAccentBrush");
        }
        else
        {
            btn.Background = Brushes.Transparent;
            btn.BorderBrush = Brushes.Transparent;
            btn.SetResourceReference(ForegroundProperty, "ThemeTextSecondary");
        }
    }

    private async Task ReloadAsync(bool resetWindow)
    {
        if (_disposed || _target == null) return;
        ResetStateForReload(resetWindow);
        await LoadPageInternalAsync(pageIndex: 0, cursor: string.Empty, replaceExisting: true);
    }

    private void ResetStateForReload(bool resetWindow)
    {
        CancelInFlight();
        _items.Clear();
        _avatarPool.Clear();
        _nextPageIndex = 0;
        if (resetWindow) _windowStartPage = 0;
        _nextCursor = string.Empty;
        _totalCount = 0;
        _hasMore = false;
        ScrollToTop();
        TotalCountText.Text = string.Empty;
        UpdateFooterVisuals();
    }

    public async Task LoadNextPageForTestOrActionAsync()
    {
        if (_disposed || _target == null || _isLoading || !_hasMore) return;
        bool willOverflow = _items.Count + PageSize > MaxRetainedItems;
        await LoadPageInternalAsync(_nextPageIndex, _nextCursor, replaceExisting: willOverflow);
    }

    private async Task LoadPageInternalAsync(int pageIndex, string cursor, bool replaceExisting)
    {
        if (_disposed || _target == null) return;
        CancelInFlight();

        var cts = new CancellationTokenSource();
        _loadCts = cts;
        int generation = ++_loadGeneration;
        _isLoading = true;
        var target = _target;
        var sort = _sortMode;

        if (_items.Count == 0 || replaceExisting)
            ShowStatus("正在加载评论...", showRetry: false);
        else
            RetryBtn.Visibility = Visibility.Collapsed;
        LoadMoreBtn.IsEnabled = false;
        ResetFirstPageBtn.IsEnabled = false;

        try
        {
            var result = await _fetchComments(target, sort, pageIndex, PageSize, cursor, cts.Token);
            if (_disposed || cts.IsCancellationRequested || generation != _loadGeneration)
                return;

            if (replaceExisting)
            {
                _items.Clear();
                _avatarPool.Clear();
                _windowStartPage = result.PageIndex;
                ScrollToTop();
            }

            // Enforce hard memory cap even if a provider returns more than PageSize items.
            int remaining = Math.Max(0, MaxRetainedItems - _items.Count);
            if (remaining == 0)
            {
                _items.Clear();
                _avatarPool.Clear();
                _windowStartPage = result.PageIndex;
                remaining = MaxRetainedItems;
                ScrollToTop();
            }

            var added = new List<CommentItem>(Math.Min(result.Items.Count, remaining));
            foreach (var item in result.Items)
            {
                if (added.Count >= remaining) break;
                _items.Add(item);
                added.Add(item);
            }

            _totalCount = result.TotalCount > 0 ? result.TotalCount : _totalCount;
            _nextPageIndex = result.PageIndex + 1;
            _nextCursor = result.NextCursor ?? string.Empty;
            _hasMore = result.HasMore;

            TotalCountText.Text = _totalCount > 0 ? $"共 {CommentText.FormatCount(_totalCount)} 条" : string.Empty;
            if (_items.Count == 0)
            {
                ShowStatus(sort == CommentSortMode.Hot ? "暂无热门评论，试试切换到「最新」" : "暂无评论", showRetry: false);
            }
            else
            {
                StatusBanner.Visibility = Visibility.Collapsed;
                RetryBtn.Visibility = Visibility.Collapsed;
            }

            UpdateFooterVisuals();

            if (!_ultraLowMemoryMode && added.Count > 0)
            {
                CancelAvatarLoads();
                var avatarCts = new CancellationTokenSource();
                _avatarCts = avatarCts;
                _ = LoadAvatarsAsync(added, generation, avatarCts);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch
        {
            if (!_disposed && generation == _loadGeneration)
            {
                _failedPageIndex = pageIndex;
                _failedCursor = cursor;
                _failedReplaceExisting = replaceExisting;
                if (_items.Count == 0)
                    ShowStatus("评论加载失败，请重试", showRetry: true);
                else
                    ShowStatus("下一页加载失败", showRetry: true);
                UpdateFooterVisuals();
            }
        }
        finally
        {
            if (generation == _loadGeneration)
            {
                _isLoading = false;
                LoadMoreBtn.IsEnabled = true;
                ResetFirstPageBtn.IsEnabled = true;
            }
            if (ReferenceEquals(_loadCts, cts))
            {
                _loadCts = null;
                cts.Dispose();
            }
        }
    }

    private async Task LoadAvatarsAsync(List<CommentItem> batch, int generation, CancellationTokenSource avatarCts)
    {
        try
        {
            var ct = avatarCts.Token;
            foreach (var item in batch)
            {
                if (_disposed || ct.IsCancellationRequested || generation != _loadGeneration)
                    return;
                if (string.IsNullOrWhiteSpace(item.AvatarUrl))
                    continue;

                var bmp = await _avatarPool.GetOrLoadAsync(item.AvatarUrl, ct);
                if (bmp == null || _disposed || ct.IsCancellationRequested || generation != _loadGeneration)
                    continue;

                _ = Dispatcher.BeginInvoke(() =>
                {
                    if (!_disposed && generation == _loadGeneration)
                        item.AvatarSource = bmp;
                });
            }
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            if (ReferenceEquals(_avatarCts, avatarCts))
                _avatarCts = null;
            avatarCts.Dispose();
        }
    }

    private void ShowStatus(string message, bool showRetry)
    {
        StatusText.Text = message;
        StatusBanner.Visibility = Visibility.Visible;
        RetryBtn.Visibility = showRetry ? Visibility.Visible : Visibility.Collapsed;
    }

    private void UpdateFooterVisuals()
    {
        if (_items.Count == 0)
        {
            FooterInfoText.Text = _isLoading ? "正在请求评论..." : string.Empty;
        }
        else if (_windowStartPage > 0)
        {
            FooterInfoText.Text = $"第 {_windowStartPage + 1}–{_nextPageIndex} 页 · 当前保留 {_items.Count} 条";
        }
        else
        {
            FooterInfoText.Text = $"已显示 {_items.Count} 条";
        }

        ResetFirstPageBtn.Visibility = _windowStartPage > 0 ? Visibility.Visible : Visibility.Collapsed;
        LoadMoreBtn.Visibility = _hasMore ? Visibility.Visible : Visibility.Collapsed;
        LoadMoreBtn.Content = _items.Count + PageSize > MaxRetainedItems
            ? $"下一页（释放前 {MaxRetainedItems} 条以保持低内存）"
            : "加载更多";
    }

    private void ScrollToTop()
    {
        if (CommentsList.Items.Count > 0)
            CommentsList.ScrollIntoView(CommentsList.Items[0]);
    }

    private void CancelInFlight()
    {
        _loadGeneration++;
        CancelAvatarLoads();
        var cts = _loadCts;
        _loadCts = null;
        if (cts != null)
        {
            try { cts.Cancel(); }
            catch { }
            cts.Dispose();
        }
    }

    private void CancelAvatarLoads()
    {
        var avatarCts = _avatarCts;
        _avatarCts = null;
        if (avatarCts != null)
        {
            try { avatarCts.Cancel(); }
            catch { }
        }
    }

    private void Backdrop_MouseDown(object sender, MouseButtonEventArgs e)
    {
        CloseRequested?.Invoke();
    }

    private void Card_MouseDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
    }

    private void CloseBtn_Click(object sender, RoutedEventArgs e)
    {
        CloseRequested?.Invoke();
    }

    private async void SortHotBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_sortMode == CommentSortMode.Hot) return;
        _sortMode = CommentSortMode.Hot;
        UpdateSortTabVisuals();
        await ReloadAsync(resetWindow: true);
    }

    private async void SortLatestBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_sortMode == CommentSortMode.Latest) return;
        _sortMode = CommentSortMode.Latest;
        UpdateSortTabVisuals();
        await ReloadAsync(resetWindow: true);
    }

    private async void LoadMoreBtn_Click(object sender, RoutedEventArgs e)
    {
        await LoadNextPageForTestOrActionAsync();
    }

    private async void ResetFirstPageBtn_Click(object sender, RoutedEventArgs e)
    {
        await ReloadAsync(resetWindow: true);
    }

    private async void RetryBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_disposed || _target == null || _isLoading) return;
        await LoadPageInternalAsync(_failedPageIndex, _failedCursor, _failedReplaceExisting);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        CancelInFlight();
        foreach (var item in _items)
            item.AvatarSource = null;
        _items.Clear();
        CommentsList.ItemsSource = null;
        _avatarPool.Dispose();
        CloseRequested = null;
    }
}
