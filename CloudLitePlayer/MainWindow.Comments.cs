using System.Windows;
using CloudLitePlayer.Models;
using CloudLitePlayer.Views;

namespace CloudLitePlayer;

public partial class MainWindow
{
    private CommentsOverlay? _commentsOverlay;

    private bool IsCommentsOverlayOpen =>
        _commentsOverlay != null && CommentsOverlayHost?.Visibility == Visibility.Visible;

    private void CurrentTrackCommentsBtn_Click(object sender, RoutedEventArgs e)
    {
        var track = _player.CurrentTrack ?? _pendingResumeTrack;
        if (track == null)
        {
            ShowToast("当前没有正在播放的歌曲");
            return;
        }
        if (track.Source == MusicSource.Local)
        {
            ShowToast("本地音乐暂无在线评论");
            return;
        }
        OpenSongComments(track);
    }

    private void AlbumCommentsBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_currentViewingAlbum == null)
            return;
        OpenAlbumComments(_currentViewingAlbum);
    }

    private void OpenSongComments(TrackItem track)
    {
        var target = new CommentTarget(
            track.Source,
            CommentTargetType.Song,
            track.Id,
            track.ExternalId,
            track.Name,
            track.Artists);
        OpenCommentsOverlay(target);
    }

    private void OpenAlbumComments(AlbumItem album)
    {
        var target = new CommentTarget(
            album.Source,
            CommentTargetType.Album,
            album.Id,
            album.ExternalId,
            album.Name,
            album.ArtistName);
        OpenCommentsOverlay(target);
    }

    private void OpenCommentsOverlay(CommentTarget target)
    {
        if (CommentsOverlayHost == null) return;

        if (_commentsOverlay == null)
        {
            var overlay = new CommentsOverlay(
                FetchCommentsForOverlayAsync,
                (url, ct) => _imageCache.FetchTransientImageBytesAsync(url, ct),
                ultraLowMemoryMode: _settings.UltraLowMemoryMode);
            overlay.CloseRequested += CloseCommentsOverlay;
            _commentsOverlay = overlay;
            CommentsOverlayHost.Content = overlay;
        }

        SetImmersiveCursorHidden(false);
        SetImmersiveIdleState(false);
        _idleHideTimer?.Stop();
        CommentsOverlayHost.Visibility = Visibility.Visible;
        _ = _commentsOverlay.SetTargetAsync(target);
    }

    private void CloseCommentsOverlay()
    {
        if (_commentsOverlay != null)
        {
            _commentsOverlay.CloseRequested -= CloseCommentsOverlay;
            _commentsOverlay.Dispose();
            _commentsOverlay = null;
        }
        if (CommentsOverlayHost != null)
        {
            CommentsOverlayHost.Content = null;
            CommentsOverlayHost.Visibility = Visibility.Collapsed;
        }
        if (_isLyricsViewOpen && _idleHideTimer != null)
            SyncImmersiveAutoHideTimer();
    }

    private Task<CommentPageResult> FetchCommentsForOverlayAsync(
        CommentTarget target,
        CommentSortMode sortMode,
        int pageIndex,
        int pageSize,
        string cursor,
        CancellationToken ct)
    {
        return target.Source == MusicSource.QQ
            ? _qq.GetCommentsAsync(target.TargetType, target.NumericId, target.ExternalId, sortMode, pageIndex, pageSize, cursor, ct)
            : _api.GetCommentsAsync(target.TargetType, target.NumericId, sortMode, pageIndex, pageSize, ct);
    }

    private void OnCommentsTrackChanged(TrackItem? track)
    {
        if (!IsCommentsOverlayOpen || _commentsOverlay?.CurrentTarget?.TargetType != CommentTargetType.Song)
            return;

        if (track == null || track.Source == MusicSource.Local)
        {
            CloseCommentsOverlay();
            return;
        }

        OpenSongComments(track);
    }
}
