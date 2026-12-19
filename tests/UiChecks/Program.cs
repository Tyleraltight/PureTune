using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CloudLitePlayer;
using CloudLitePlayer.Models;
using CloudLitePlayer.Services;
using CloudLitePlayer.Views;

internal static class Program
{
    private const BindingFlags InstanceMembers = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private static int _checks;

    [STAThread]
    private static int Main()
    {
        try
        {
            // 加载真实生产资源，但不 Run/Shutdown：不进入 App.OnStartup/OnExit。
            var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            app.InitializeComponent();
            Check(app.Resources.Contains("IconHeartOutlineGeometry"), "production application resources loaded");

            int failures = 0;
            void Run(string name, Action<WindowFixture> check)
            {
                try
                {
                    using var fixture = new WindowFixture();
                    check(fixture);
                    fixture.CheckIsolation();
                }
                catch (Exception error)
                {
                    ++failures;
                    Console.Error.WriteLine($"FAIL {name}: {error}");
                }
            }

            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
            Run(nameof(CheckReconnectTransport), CheckReconnectTransport);
            Run(nameof(CheckCoverQueue), CheckCoverQueue);
            Run(nameof(CheckLyricControls), CheckLyricControls);
            Run(nameof(CheckPlayingFlags), CheckPlayingFlags);
            Run(nameof(CheckTrackChanges), CheckTrackChanges);
            Run(nameof(CheckZeroTrackChanges), CheckZeroTrackChanges);
            Run(nameof(CheckPlaybackOrderChanged), CheckPlaybackOrderChanged);
            Run(nameof(CheckCommentsOverlayMemoryInvariants), CheckCommentsOverlayMemoryInvariants);
            if (failures != 0)
            {
                Console.Error.WriteLine($"UI checks failed ({failures} groups, {_checks} assertions passed).");
                return 1;
            }
            Console.WriteLine($"UI checks passed ({_checks} assertions): real MainWindow XAML, source + ID highlighting and titles, duplicate identity, ID zero, prefetch invalidation and reconnect transport; no Loaded/Closing, playback, or music HTTP clients.");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            return 1;
        }
    }

    private static void CheckLyricControls(WindowFixture fixture)
    {
        var window = fixture.Window;
        var settings = (AppSettings)Get(window, "_settings")!;
        settings.EnableLyricBlur = true;
        settings.GlobalLyricOffsetSteps = 2;
        settings.SongLyricOffsetSteps = new() { ["Netease:id:1"] = -1 };
        var track = Track(MusicSource.Netease, 1, "Timing");
        fixture.Select(track, [track]);
        fixture.ChangeTrack(track);
        Check((TimeSpan)Get(window, "_lyricOffset")! == TimeSpan.FromMilliseconds(100), "combine global and song offsets");
        var other = Track(MusicSource.QQ, 1, "Other");
        fixture.Select(other, [other]);
        fixture.ChangeTrack(other);
        Check((TimeSpan)Get(window, "_lyricOffset")! == TimeSpan.FromMilliseconds(200), "do not leak offsets across providers");

        var lines = Enumerable.Range(0, 50).Select(i => new LyricLine { Time = TimeSpan.FromSeconds(i) }).ToList();
        Set(window, "_lyrics", lines);
        Set(window, "_activeLyricIndex", 12);
        Set(window, "_lyricReturnTimer", new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) });
        Call(window, "RefreshLyricDepth");
        Check(lines[12].BlurRadius == 0 && lines[13].BlurRadius > 0, "normal playback depth");
        Call(window, "BeginLyricBrowse");
        Check(lines.All(line => line.BlurRadius == 0), "browsing clears all lyric blur");
        Call(window, "EndLyricBrowse", false);
        Check(lines[12].BlurRadius == 0 && lines[13].BlurRadius > 0, "restore playback depth");
        settings.EnableLyricBlur = false;
        Call(window, "BeginLyricBrowse");
        Call(window, "EndLyricBrowse", false);
        Check(lines.All(line => line.BlurRadius == 0), "honor disabled blur after browsing");
    }

    private static void CheckCoverQueue(WindowFixture fixture)
    {
        var window = fixture.Window;
        Set(window, "_monitorRefreshHz", 160);
        Set(window, "_idleHideTimer", new DispatcherTimer());
        Set(window, "_globalSmoothScrolls", new Dictionary<ScrollViewer, (double, double)>());
        var rows = Enumerable.Range(1, 2000).Select(i => Track(MusicSource.QQ, i, "Track " + i)).ToList();
        fixture.Select(rows[0], rows);
        var list = fixture.Control<ListBox>("CoverQueueList");
        var panel = fixture.Control<Grid>("CoverQueuePanel");
        Call(window, "SetCoverQueue", true, false);
        panel.Measure(new Size(360, 420));
        panel.Arrange(new Rect(0, 0, 360, 420));
        panel.UpdateLayout();
        Check(panel.Visibility == Visibility.Visible && panel.IsHitTestVisible, "queue opens in isolated window");
        Check(list.Items.Count == rows.Count && ReferenceEquals(list.SelectedItem, rows[0]), "shared queue and current track");
        Check(list.ItemContainerGenerator.ContainerFromIndex(0) != null &&
            list.ItemContainerGenerator.ContainerFromIndex(1000) == null, "long queues only materialize viewport rows");
        Call(window, "SetCoverQueue", false, false);
        Check(panel.Visibility == Visibility.Collapsed && !panel.IsHitTestVisible, "closing disables the queue");
        Call(window, "SetCoverQueue", true, true);
        Call(window, "SetCoverQueue", false, true);
        Call(window, "SetCoverQueue", true, true);
        Check(panel.IsHitTestVisible && list.Items.Count == rows.Count, "rapid reversal keeps queue interactive");
        Call(window, "SetCoverQueue", false, false);
        Check(list.ItemContainerGenerator.ContainerFromIndex(0) != null, "reopening reuses visible queue rows");
        Call(window, "RefreshCoverQueue", true);
        Check(list.ItemsSource == null, "discard hidden queue bindings on mutation");
        var player = (AudioPlayerService)Get(window, "_player")!;
        for (int i = 0; i < 100; ++i)
            if (!player.MoveQueuedTrack(rows[0], i % 2 == 0 ? rows.Count - 1 : 0))
                throw new InvalidOperationException("reorder failed");
        Check(ReferenceEquals(player.CurrentTrack, rows[0]) && player.Queue.SequenceEqual(rows), "reorders preserve playback identity");
        Check(player.RemoveFromQueue(rows[5]).Removed && !player.Queue.Contains(rows[5]), "remove a queued track");
        player.ClearQueue();
        Check(player.Queue.Count == 0 && player.CurrentTrack == null, "empty queue resets playback selection");
        ((AppSettings)Get(window, "_settings")!).QueueCleared = true;
        Set(window, "_recentTracks", new List<TrackItem> { rows[0] });
        Call(window, "RestoreLastPlayedTrack", new object[] { null! });
        Check(player.CurrentTrack == null, "recent history cannot repopulate a deliberately cleared queue");
    }

    private static void CheckPlayingFlags(WindowFixture fixture)
    {
        var ne = Track(MusicSource.Netease, 42, "NetEase 42");
        var neCopy = Track(MusicSource.Netease, 42, "NetEase duplicate row");
        var qq = Track(MusicSource.QQ, 42, "QQ 42");
        var other = Track(MusicSource.Netease, 43, "Other");
        var zeroNe = Track(MusicSource.Netease, 0, "NetEase zero");
        var zeroQq = Track(MusicSource.QQ, 0, "QQ zero");
        TrackItem[] rows = [ne, neCopy, qq, other, zeroNe, zeroQq];
        fixture.SetRows(rows);

        foreach (var row in rows) row.IsPlaying = true;
        fixture.Sync(rows);
        Check(rows.All(row => !row.IsPlaying), "no current track clears stale row highlights");

        fixture.Select(ne, rows);
        fixture.Sync(rows);
        Check(ne.IsPlaying && neCopy.IsPlaying && !qq.IsPlaying && !other.IsPlaying && !zeroNe.IsPlaying && !zeroQq.IsPlaying,
            "NetEase 42 highlights both matching rows, not QQ 42 or another ID");

        fixture.Select(qq, rows);
        fixture.Sync(rows);
        Check(qq.IsPlaying && rows.Where(row => !ReferenceEquals(row, qq)).All(row => !row.IsPlaying),
            "QQ 42 highlights only its own source");

        fixture.Select(zeroNe, rows);
        fixture.Sync(rows);
        Check(zeroNe.IsPlaying && !zeroQq.IsPlaying && !ne.IsPlaying && !qq.IsPlaying,
            "ID zero is a valid current identity, still scoped by source");
        fixture.Select(ne, []);
        foreach (var row in rows) row.IsPlaying = true;
        fixture.Sync(rows);
        Check(rows.All(row => !row.IsPlaying), "clearing the queue clears every row highlight");
        Console.WriteLine("PASS SyncPlayingFlags: no current track, cross-source ID 42, duplicate matching rows, ID zero, cleared queue");
    }

    private static void CheckTrackChanges(WindowFixture fixture)
    {
        var ne = Track(MusicSource.Netease, 42, "NetEase first");
        var qq = Track(MusicSource.QQ, 42, "QQ second");
        var other = Track(MusicSource.QQ, 43, "QQ third");
        TrackItem[] rows = [ne, qq, other];
        fixture.SetRows(rows);

        fixture.Select(ne, rows);
        fixture.ChangeTrack(ne);
        CheckMetadata(fixture, ne);
        Check(ne.IsPlaying, "NetEase callback highlights its current row");

        fixture.Select(qq, rows);
        fixture.ChangeTrack(qq);
        CheckMetadata(fixture, qq);
        Check(qq.IsPlaying && !ne.IsPlaying && !other.IsPlaying, "same-ID QQ callback synchronizes highlights");
        Console.WriteLine("PASS OnTrackChanged: source transition at ID 42 updates mini title, big title, window title, artists, album and rows");

        // 用另一个对象携带相同身份与不同元数据，证明去重按值且完整 UI 路径保持幂等。
        var sameIdentity = Track(MusicSource.QQ, 42, "Duplicate callback metadata");
        var miniArtists = fixture.Control<ItemsControl>("MiniArtistsControl").ItemsSource;
        var bigArtists = fixture.Control<ItemsControl>("BigArtistsControl").ItemsSource;
        Set(fixture.Window, "_desktopLyricIndex", 17);
        fixture.ChangeTrack(sameIdentity);
        CheckMetadata(fixture, qq);
        Check(ReferenceEquals(miniArtists, fixture.Control<ItemsControl>("MiniArtistsControl").ItemsSource) &&
              ReferenceEquals(bigArtists, fixture.Control<ItemsControl>("BigArtistsControl").ItemsSource),
            "same source + ID preserves artist item sources");
        Check((int)Get(fixture.Window, "_desktopLyricIndex")! == 17,
            "same source + ID skips the UI reset path");
        Check(fixture.Window.TaskbarItemInfo.Description == $"{sameIdentity.Name} — {sameIdentity.Artists} | PureTune",
            "duplicate callback still reaches the real preview service before UI deduplication");

        fixture.Select(other, rows);
        fixture.ChangeTrack(other);
        CheckMetadata(fixture, other);
        Check((int)Get(fixture.Window, "_desktopLyricIndex")! == -1,
            "different ID in the same source executes the complete UI reset path");
        Console.WriteLine("PASS OnTrackChanged: equal source + ID avoids refresh; a different ID refreshes and resets lyrics");
    }

    private static void CheckZeroTrackChanges(WindowFixture fixture)
    {
        var ne = Track(MusicSource.Netease, 0, "NetEase zero first");
        var qq = Track(MusicSource.QQ, 0, "QQ zero second");
        TrackItem[] rows = [ne, qq];
        fixture.SetRows(rows);
        // 第一次回调就是 Id=0，揭露 long 字段默认值造成的错误早退。
        fixture.Select(ne, rows);
        fixture.ChangeTrack(ne);
        CheckMetadata(fixture, ne);
        Check(ne.IsPlaying && !qq.IsPlaying, "first zero-ID callback synchronizes visible rows");
        fixture.Select(qq, rows);
        fixture.ChangeTrack(qq);
        CheckMetadata(fixture, qq);
        Check(qq.IsPlaying && !ne.IsPlaying, "zero-ID source transition updates highlights");
        Console.WriteLine("PASS OnTrackChanged: first callback with ID zero and cross-source zero-ID transition update the real UI");
    }

    private static void CheckPlaybackOrderChanged(WindowFixture fixture)
    {
        using var pending = new CancellationTokenSource();
        var window = fixture.Window;
        var keyType = Nullable.GetUnderlyingType(Field(window, "_audioPrefetchKey").FieldType)!;
        var key = Activator.CreateInstance(keyType, MusicSource.QQ, 42L, AudioQuality.ExHigh, 0, -1L, -1)!;
        var prefetchedType = Field(window, "_prefetchedUrl").FieldType;
        var resolutionType = prefetchedType.GetConstructors().Single().GetParameters()[0].ParameterType;
        var resolution = Activator.CreateInstance(resolutionType, [key, "https://fixture.invalid/audio", AudioQuality.ExHigh, null])!;
        var prefetched = Activator.CreateInstance(prefetchedType, resolution, DateTime.UtcNow)!;
        Set(window, "_prefetchRevision", 7);
        Set(window, "_prefetchedUrl", prefetched);
        Set(window, "_audioPrefetchKey", key);
        Set(window, "_audioPrefetchCts", pending);
        try
        {
            Call(window, "OnPlaybackOrderChanged");
            Check((int)Get(window, "_prefetchRevision")! == 8, "playback order handler advances the prefetch revision");
            Check(pending.IsCancellationRequested, "playback order handler cancels pending audio preparation");
            Check(Get(window, "_prefetchedUrl") == null && Get(window, "_audioPrefetchKey") == null,
                "playback order handler clears the URL and pending audio key");
            Call(window, "OnPlaybackOrderChanged");
            Check((int)Get(window, "_prefetchRevision")! == 9, "repeated order changes with empty caches remain valid");
        }
        finally { Set(window, "_audioPrefetchCts", null); }
        Console.WriteLine("PASS OnPlaybackOrderChanged: revision advances, pending audio is cancelled and cached URL/key are cleared");
    }

    private static void CheckReconnectTransport(WindowFixture fixture)
    {
        var window = fixture.Window;
        var player = (AudioPlayerService)Get(window, "_player")!;
        var track = Track(MusicSource.Netease, 51, "Interrupted track");
        track.DurationMs = 100000;
        fixture.Select(track, [track]);
        using var parent = new CancellationTokenSource();
        Set(window, "_playTrackCts", parent);
        // 模拟原生重连尚未提交：实际 Playing=false，用户意图仍为播放。
        Set(player, "_playWhenReady", true);
        Set(player, "_pendingGeneration", 1L);
        try
        {
            var reconnect = (Task)typeof(MainWindow).GetMethod("ReconnectCurrentTrackAsync", InstanceMembers)!
                .Invoke(window, [track, TimeSpan.FromSeconds(30)])!;
            Check(Get(window, "_reconnectCts") != null && !player.IsPlaying && player.PlayWhenReady,
                "real reconnect accepts pending play intent without a playing native stream");
            Call(window, "PlayPauseBtn_Click", window, new RoutedEventArgs());
            PumpUntil(() => reconnect.IsCompleted);
            reconnect.GetAwaiter().GetResult();
            Check(!player.PlayWhenReady && Get(window, "_reconnectCts") == null && Get(window, "_pendingResumeTrack") == null,
                "pause during real reconnect backoff exits without opening HTTP or treating pause as resume");

            Set(player, "_playWhenReady", true);
            var beforeSeek = (Task)typeof(MainWindow).GetMethod("ReconnectCurrentTrackAsync", InstanceMembers)!
                .Invoke(window, [track, TimeSpan.FromSeconds(30)])!;
            var oldCts = (CancellationTokenSource)Get(window, "_reconnectCts")!;
            var oldToken = oldCts.Token;
            Call(window, "SeekCurrentTrack", TimeSpan.FromSeconds(45));
            Check(oldToken.IsCancellationRequested && Get(window, "_reconnectCts") is CancellationTokenSource afterSeek &&
                  !ReferenceEquals(oldCts, afterSeek) && (int)Get(window, "_transportRevision")! == 2,
                "real seek cancels old reconnect and advances transport before restarting");
            Check(player.GetResumePosition(track) == TimeSpan.FromSeconds(45) &&
                  fixture.Control<TextBlock>("ToastText").Text.Contains("0:45"),
                "restarted reconnect receives the new seek position instead of the stale EOF position");
            parent.Cancel();
            PumpUntil(() => beforeSeek.IsCompleted && Get(window, "_reconnectCts") == null);
            beforeSeek.GetAwaiter().GetResult();
        }
        finally
        {
            parent.Cancel();
            ((CancellationTokenSource?)Get(window, "_toastCts"))?.Cancel();
            Set(window, "_playTrackCts", null);
            Set(player, "_pendingGeneration", 0L);
            Set(player, "_playWhenReady", false);
        }
        Console.WriteLine("PASS real MainWindow reconnect: pending intent, backoff pause, seek cancellation and new position; no music HTTP");
    }

    private static void CheckCommentsOverlayMemoryInvariants(WindowFixture fixture)
    {
        var window = fixture.Window;
        var host = fixture.Control<ContentControl>("CommentsOverlayHost");
        Check(host.Content == null && host.Visibility == Visibility.Collapsed,
            "comments host starts empty and collapsed");

        var testPng = CreateTinyPngBytes();
        var overlay = new CommentsOverlay((target, sort, pageIndex, pageSize, cursor, ct) =>
        {
            var items = Enumerable.Range(0, pageSize).Select(i => new CommentItem
            {
                CommentId = $"{pageIndex}-{i}",
                Nickname = $"User{pageIndex}_{i}",
                AvatarUrl = $"https://p1.music.126.net/u-{pageIndex}-{i}.jpg",
                InitialText = "U",
                Content = $"Comment body page {pageIndex} row {i}",
                MetaLine = "12-19 12:00"
            }).ToList();
            return Task.FromResult(new CommentPageResult(items, 500, HasMore: true, NextCursor: $"cur-{pageIndex}", PageIndex: pageIndex));
        }, (url, ct) => Task.FromResult<byte[]?>(testPng), ultraLowMemoryMode: false);

        Set(window, "_commentsOverlay", overlay);
        host.Content = overlay;
        host.Visibility = Visibility.Visible;

        var settings = (AppSettings)Get(window, "_settings")!;
        settings.AutoHideImmersiveControls = true;
        settings.AutoHideOnLyricsPage = true;
        Check(!(bool)typeof(MainWindow).GetProperty("ShouldAutoHideImmersiveControlsNow", InstanceMembers)!.GetValue(window)!,
            "opening comments suppresses immersive auto-hide and cursor hiding");

        var target = new CommentTarget(MusicSource.Netease, CommentTargetType.Song, 186016, "", "晴天", "周杰伦");
        var firstLoad = overlay.SetTargetAsync(target);
        PumpUntil(() => firstLoad.IsCompleted);
        firstLoad.GetAwaiter().GetResult();
        Check(overlay.RetainedCount == CommentsOverlay.PageSize, "initial page retains 20 comments");
        PumpUntil(() => overlay.CachedAvatarCount > 0);
        Check(overlay.CachedAvatarCount > 0 && overlay.CachedAvatarCount <= CommentAvatarPool.MaxEntries,
            "avatar pool populates during active view and stays bounded");

        for (int p = 1; p < 7; p++)
        {
            var next = overlay.LoadNextPageForTestOrActionAsync();
            PumpUntil(() => next.IsCompleted);
            next.GetAwaiter().GetResult();
            Check(overlay.RetainedCount <= CommentsOverlay.MaxRetainedItems,
                $"retained count stays capped at {CommentsOverlay.MaxRetainedItems} after page {p}");
        }
        // 5 pages fill 100 -> page 6 clears window to 20 -> page 7 reaches 40
        Check(overlay.RetainedCount == 40, "window rollover drops previous 100 items cleanly");

        overlay.Measure(new Size(800, 500));
        overlay.Arrange(new Rect(0, 0, 800, 500));
        overlay.UpdateLayout();
        var list = (ListBox)overlay.FindName("CommentsList")!;
        Check(list.ItemContainerGenerator.ContainerFromIndex(0) != null &&
              list.ItemContainerGenerator.ContainerFromIndex(39) == null,
            "comments ListBox virtualizes off-screen rows");

        using (var pool = new CommentAvatarPool())
        {
            var png = CreateTinyPngBytes();
            for (int i = 0; i < 40; i++)
            {
                var bmp = new BitmapImage();
                using var ms = new System.IO.MemoryStream(png);
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.DecodePixelWidth = CommentAvatarPool.DecodeSize;
                bmp.DecodePixelHeight = CommentAvatarPool.DecodeSize;
                bmp.StreamSource = ms;
                bmp.EndInit();
                bmp.Freeze();
                pool.Put($"https://p1.music.126.net/avatar-{i}.jpg", bmp);
            }
            Check(pool.CachedCount == CommentAvatarPool.MaxEntries,
                $"avatar pool caps entries at {CommentAvatarPool.MaxEntries}");
            pool.Clear();
            Check(pool.CachedCount == 0, "avatar pool Clear empties cached bitmaps");
        }

        PumpUntil(() => overlay.CachedAvatarCount > 0);
        Call(window, "CloseCommentsOverlay");
        Check(Get(window, "_commentsOverlay") == null &&
              host.Content == null &&
              host.Visibility == Visibility.Collapsed &&
              overlay.RetainedCount == 0 &&
              overlay.CachedAvatarCount == 0,
            "CloseCommentsOverlay disposes overlay and clears host");
        Console.WriteLine("PASS CommentsOverlay: lazy host, 100-item cap rollover, virtualization, 28-entry avatar pool cap and full dispose");
    }

    private static byte[] CreateTinyPngBytes()
    {
        var wb = new WriteableBitmap(2, 2, 96, 96, PixelFormats.Bgra32, null);
        byte[] pixels = new byte[2 * 2 * 4];
        wb.WritePixels(new Int32Rect(0, 0, 2, 2), pixels, 8, 0);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(wb));
        using var ms = new System.IO.MemoryStream();
        encoder.Save(ms);
        return ms.ToArray();
    }

    private static void PumpUntil(Func<bool> completed)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!completed() && DateTime.UtcNow < deadline)
        {
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() => frame.Continue = false));
            Dispatcher.PushFrame(frame);
        }
        if (!completed()) throw new TimeoutException("MainWindow reconnect did not settle");
    }

    private static TrackItem Track(MusicSource source, long id, string name) => new()
    {
        Source = source,
        Id = id,
        Name = name,
        Artists = name + " artist",
        Album = name + " album"
    };

    private static void CheckMetadata(WindowFixture fixture, TrackItem track)
    {
        Check(fixture.Control<TextBlock>("MiniTitleText").Text == track.Name, $"mini title displays {track.Name}");
        Check(fixture.Control<TextBlock>("BigTitleText").Text == track.Name, $"big title displays {track.Name}");
        Check(fixture.Window.Title == $"{track.Name} - {track.Artists} | PureTune", $"window title displays {track.Name}");
        Check(ReferenceEquals(fixture.Control<ItemsControl>("MiniArtistsControl").ItemsSource, track.ArtistList) &&
              ReferenceEquals(fixture.Control<ItemsControl>("BigArtistsControl").ItemsSource, track.ArtistList),
            $"both artist controls display {track.Name}");
        var album = fixture.Control<TextBlock>("BigAlbumText");
        Check(album.Text == track.Album && album.Visibility == Visibility.Visible, $"album displays {track.Name}");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
        ++_checks;
    }

    private static FieldInfo Field(object target, string name) =>
        target.GetType().GetField(name, InstanceMembers) ?? throw new MissingFieldException(target.GetType().FullName, name);

    private static object? Get(object target, string name) => Field(target, name).GetValue(target);
    private static void Set(object target, string name, object? value) => Field(target, name).SetValue(target, value);

    private static void Call(object target, string name, params object[] arguments)
    {
        var method = target.GetType().GetMethod(name, InstanceMembers) ?? throw new MissingMethodException(target.GetType().FullName, name);
        try { method.Invoke(target, arguments); }
        catch (TargetInvocationException error) when (error.InnerException != null)
        {
            ExceptionDispatchInfo.Capture(error.InnerException).Throw();
            throw;
        }
    }

    private sealed class WindowFixture : IDisposable
    {
        public MainWindow Window { get; }
        private readonly AudioPlayerService _player;
        private IDisposable? _preview;
        private int _loaded;
        private int _closing;

        public WindowFixture()
        {
            _player = new AudioPlayerService();
            Window = (MainWindow)RuntimeHelpers.GetUninitializedObject(typeof(MainWindow));
            try
            {
                // 旧审计仅分配对象，没初始化 DependencyObject，且只走 OnTrackChanged 的 early return。
                // 此处确实调用 Window 基类构造，再加载完整生产 BAML；保留真实 WPF 对象和命名控件。
                // 跳过 MainWindow 构造，避免 ImageCacheService 启动时创建/修剪用户封面缓存。
                typeof(Window).GetConstructor(Type.EmptyTypes)!.Invoke(Window, BindingFlags.Default, null, [], null);
                Set(Window, "_player", _player);
                Set(Window, "_settings", new AppSettings());
                Set(Window, "_likedSongIds", new HashSet<long>());
                Set(Window, "_allTracksInView", new List<TrackItem>());
                Set(Window, "_initializingSettings", true);
                Set(Window, "_syncingVolume", true);
                Set(Window, "_suppressFilterRebuild", true);
                Window.InitializeComponent();

                var previewType = typeof(MainWindow).Assembly.GetType("CloudLitePlayer.Services.TaskbarPreviewService", throwOnError: true)!;
                _preview = (IDisposable)Activator.CreateInstance(previewType, Window, (Action)(() => { }), (Action)(() => { }), (Action)(() => { }))!;
                Set(Window, "_taskbarPreview", _preview);
                Window.Loaded += (_, _) => ++_loaded;
                Window.Closing += (_, _) => ++_closing;

                Check(Window.IsInitialized && Window.Content is FrameworkElement,
                    "real Window base and complete production XAML initialize successfully");
                Check(ReferenceEquals(Window.FindName("MiniTitleText"), Control<TextBlock>("MiniTitleText")) &&
                      ReferenceEquals(Window.FindName("BigTitleText"), Control<TextBlock>("BigTitleText")),
                    "assertions use the actual named controls from the production XAML tree");
                CheckIsolation();
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        public T Control<T>(string name) where T : class =>
            Get(Window, name) as T ?? throw new InvalidOperationException($"Missing production XAML control: {name}");

        public void SetRows(IEnumerable<TrackItem> rows)
        {
            var list = rows.ToList();
            Set(Window, "_allTracksInView", list);
            Control<ListBox>("TracksListBox").ItemsSource = list;
        }

        public void Select(TrackItem selected, IEnumerable<TrackItem> queue) => _player.SetQueueAndSelect(queue, selected);
        public void Sync(IEnumerable<TrackItem> rows) => Call(Window, "SyncPlayingFlags", rows);
        public void ChangeTrack(TrackItem track) => Call(Window, "OnTrackChanged", track);

        public void CheckIsolation()
        {
            Check(!Window.IsLoaded && !Window.IsVisible && new WindowInteropHelper(Window).Handle == IntPtr.Zero && _loaded == 0 && _closing == 0,
                "fixture never shows a window, creates an HWND, or runs Loaded/Closing");
            Check(Get(Window, "_api") == null && Get(Window, "_qq") == null && Get(Window, "_imageCache") == null,
                "fixture never constructs music HTTP clients or the disk image cache");
            Check(!((DispatcherTimer)Get(_player, "_timer")!).IsEnabled && !_player.IsPlaying,
                "fixture never starts playback or its position timer");
        }

        public void Dispose()
        {
            // 不 Close/Shutdown，不触发产品的会话、最近播放、设置持久化退出路径。
            foreach (var field in typeof(MainWindow).GetFields(InstanceMembers))
                if (field.GetValue(Window) is DispatcherTimer timer) timer.Stop();
            _preview?.Dispose();
            _preview = null;
            _player.Dispose();
        }
    }
}
