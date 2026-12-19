using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Media;

namespace CloudLitePlayer.Models;

public enum AudioQuality
{
    Standard = 0,
    Higher = 1,
    ExHigh = 2,
    Lossless = 3,
    HiRes = 4,
    Spatial = 5, // 网易云：高清臻音 (jyeffect, VIP) / QQ：臻品全景声
    Master = 6,  // 网易云：超清母带 (jymaster, SVIP) / QQ：臻品母带 2.0
    Dolby = 7,   // 网易云：臻音全景声 (dolby, VIP)
    Sky = 8      // 网易云：沉浸环绕声 (sky, SVIP)
}

public static class AudioQualityExtensions
{
    public static int ToRank(this AudioQuality q) => q switch
    {
        AudioQuality.Standard => 0,
        AudioQuality.Higher => 1,
        AudioQuality.ExHigh => 2,
        AudioQuality.Lossless => 3,
        AudioQuality.HiRes => 4,
        AudioQuality.Spatial => 5,
        AudioQuality.Dolby => 6,
        AudioQuality.Sky => 7,
        AudioQuality.Master => 8,
        _ => 2
    };

    public static string ToApiLevel(this AudioQuality q) => q switch
    {
        AudioQuality.Standard => "standard",
        AudioQuality.Higher => "higher",
        AudioQuality.ExHigh => "exhigh",
        AudioQuality.Lossless => "lossless",
        AudioQuality.HiRes => "hires",
        AudioQuality.Spatial => "jyeffect",
        AudioQuality.Dolby => "dolby",
        AudioQuality.Sky => "sky",
        AudioQuality.Master => "jymaster",
        _ => "exhigh"
    };

    public static AudioQuality? FromApiLevel(string? level) => (level ?? string.Empty).ToLowerInvariant() switch
    {
        "jymaster" => AudioQuality.Master,
        "sky" => AudioQuality.Sky,
        "dolby" => AudioQuality.Dolby,
        "jyeffect" => AudioQuality.Spatial,
        "hires" => AudioQuality.HiRes,
        "lossless" => AudioQuality.Lossless,
        "exhigh" => AudioQuality.ExHigh,
        "higher" => AudioQuality.Higher,
        "standard" => AudioQuality.Standard,
        _ => null
    };

    public static string ToDisplayName(this AudioQuality q, MusicSource source = MusicSource.Netease)
    {
        if (source == MusicSource.QQ)
        {
            return q switch
            {
                AudioQuality.Master => "臻品母带 2.0",
                AudioQuality.Spatial or AudioQuality.Sky or AudioQuality.Dolby => "臻品全景声",
                AudioQuality.HiRes => "Hi-Res 品质",
                AudioQuality.Lossless => "SQ 无损",
                AudioQuality.ExHigh or AudioQuality.Higher => "HQ 高品质",
                AudioQuality.Standard => "标准品质",
                _ => "HQ 高品质"
            };
        }

        return q switch
        {
            AudioQuality.Master => "超清母带",
            AudioQuality.Sky => "沉浸环绕声",
            AudioQuality.Dolby => "臻音全景",
            AudioQuality.Spatial => "高清臻音",
            AudioQuality.HiRes => "Hi-Res",
            AudioQuality.Lossless => "无损",
            AudioQuality.ExHigh => "极高",
            AudioQuality.Higher => "较高",
            AudioQuality.Standard => "标准",
            _ => "极高"
        };
    }

    public static string ToBadgeText(this AudioQuality q, MusicSource source = MusicSource.Netease)
    {
        if (source == MusicSource.QQ)
            return q.ToDisplayName(MusicSource.QQ);

        return q switch
        {
            AudioQuality.Master => "超清母带",
            AudioQuality.Sky => "沉浸环绕声",
            AudioQuality.Dolby => "臻音全景",
            AudioQuality.Spatial => "高清臻音",
            AudioQuality.HiRes => "Hi-Res",
            AudioQuality.Lossless => "无损音质",
            AudioQuality.ExHigh => "极高音质",
            AudioQuality.Higher => "较高音质",
            AudioQuality.Standard => "标准音质",
            _ => "极高音质"
        };
    }
}

public enum MusicSource
{
    Netease,
    QQ,
    Local
}

public enum PlayMode
{
    Sequential,
    SingleLoop,
    Shuffle,
    Heartbeat
}

public class ArtistRef
{
    public long Id { get; set; }
    public string Name { get; set; } = string.Empty;
    /// <summary>QQ 音乐侧用来定位歌手的 mid（网易云为空字符串）。</summary>
    public string ExternalId { get; set; } = string.Empty;
    public bool HasTrailingSeparator { get; set; }
}

/// <summary>听歌统计页里"最常听"的一行。</summary>
public class StatsRankRow
{
    public string Rank { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Artists { get; set; } = string.Empty;
    public string CountText { get; set; } = string.Empty;
    public string CoverUrl { get; set; } = string.Empty;
    public TrackItem? Track { get; set; }
}

/// <summary>听歌统计页里"好友日榜"的一行。</summary>
public class StatsFriendRow
{
    public string Rank { get; set; } = string.Empty;
    public string Nickname { get; set; } = string.Empty;
    public string DurationText { get; set; } = string.Empty;
}

public class TrackItem : INotifyPropertyChanged
{
    public long Id { get; set; }
    /// <summary>网易云「音乐云盘」上传文件的 songId；普通曲目为 0。云盘播放时优先使用此 ID。</summary>
    public long CloudSongId { get; set; }
    /// <summary>曲目来源；Id 与 ExternalId 都只在各自来源内唯一。</summary>
    public MusicSource Source { get; set; } = MusicSource.Netease;
    /// <summary>源站自己的标识（QQ 音乐是 songmid），网易云曲目留空。</summary>
    public string ExternalId { get; set; } = string.Empty;
    /// <summary>QQ 音乐音频文件标识（file.media_mid，常与 songmid 不同，取直链必须用它）；网易云曲目留空。</summary>
    public string MediaMid { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Artists { get; set; } = string.Empty;
    public long PrimaryArtistId { get; set; }
    public string PrimaryArtistName { get; set; } = string.Empty;
    /// <summary>QQ 音乐的歌手 mid（歌手主页/关注用）；网易云曲目留空。</summary>
    public string ExternalArtistId { get; set; } = string.Empty;
    /// <summary>QQ 音乐的专辑 mid（专辑页用）；网易云曲目留空。</summary>
    public string ExternalAlbumId { get; set; } = string.Empty;

    private List<ArtistRef>? _artistList;
    public List<ArtistRef> ArtistList
    {
        get
        {
            if (_artistList is { Count: > 0 })
                return _artistList;
            // Fallback for older cached tracks without ArtistList
            var parts = Artists.Split([" / ", "/"], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            _artistList = parts.Select((name, i) => new ArtistRef
            {
                Id = i == 0 ? PrimaryArtistId : 0,
                Name = name,
                HasTrailingSeparator = i < parts.Length - 1
            }).ToList();
            return _artistList;
        }
        set => _artistList = value;
    }

    public long AlbumId { get; set; }
    public string Album { get; set; } = string.Empty;
    private string _coverUrl = string.Empty;
    public string CoverUrl
    {
        get => _coverUrl;
        set
        {
            if (_coverUrl != value)
            {
                _coverUrl = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(ThumbCoverUrl));
            }
        }
    }
    public string ThumbCoverUrl => string.IsNullOrWhiteSpace(CoverUrl)
        ? string.Empty
        : (Source == MusicSource.QQ
            ? CoverUrl.Replace("R300x300", "R150x150", StringComparison.OrdinalIgnoreCase)
            : (CoverUrl.StartsWith("embedded:", StringComparison.Ordinal) ||
               CoverUrl.Contains("param=", StringComparison.OrdinalIgnoreCase))
                ? CoverUrl
                : $"{CoverUrl}{(CoverUrl.Contains('?') ? "&" : "?")}param=80y80");
    public long DurationMs { get; set; }
    public int Fee { get; set; }
    public int Index { get; set; }
    public string IndexText => Index > 0 ? Index.ToString("D2") : string.Empty;

    public string DurationText
    {
        get
        {
            var ts = TimeSpan.FromMilliseconds(DurationMs);
            return ts.TotalHours >= 1
                ? $"{(int)ts.TotalHours}:{ts.Minutes:D2}:{ts.Seconds:D2}"
                : $"{ts.Minutes:D2}:{ts.Seconds:D2}";
        }
    }

    public string VipBadge => Fee == 1 ? "VIP" : string.Empty;

    private bool _isPlaying;
    public bool IsPlaying
    {
        get => _isPlaying;
        set
        {
            if (_isPlaying != value)
            {
                _isPlaying = value;
                OnPropertyChanged();
            }
        }
    }

    private bool _isLiked;
    public bool IsLiked
    {
        get => _isLiked;
        set
        {
            if (_isLiked != value)
            {
                _isLiked = value;
                OnPropertyChanged();
            }
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    protected void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public class PlaylistItem : INotifyPropertyChanged
{
    public long Id { get; set; }
    public string Name { get; set; } = string.Empty;

    /// <summary>所属音源；侧边栏里的歌单按当前音源切换。</summary>
    public MusicSource Source { get; set; } = MusicSource.Netease;

    /// <summary>音源内的原始 id（QQ 音乐是 dissid，专门用于取歌单歌曲）。</summary>
    public string ExternalId { get; set; } = string.Empty;

    /// <summary>QQ 音乐的 dirId（201 表示"我喜欢"）。</summary>
    public int ExternalKind { get; set; }
    private bool _isActive;
    public bool IsActive
    {
        get => _isActive;
        set
        {
            if (_isActive != value)
            {
                _isActive = value;
                OnPropertyChanged();
            }
        }
    }
    private string _coverUrl = string.Empty;
    public string CoverUrl
    {
        get => _coverUrl;
        set
        {
            if (_coverUrl != value)
            {
                _coverUrl = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(ThumbCoverUrl));
            }
        }
    }
    public string ThumbCoverUrl => string.IsNullOrWhiteSpace(CoverUrl)
        ? string.Empty
        : (Source == MusicSource.QQ
            ? CoverUrl.Replace("R300x300", "R150x150", StringComparison.OrdinalIgnoreCase)
            : CoverUrl.Contains("param=", StringComparison.OrdinalIgnoreCase)
                ? CoverUrl
                : $"{CoverUrl}{(CoverUrl.Contains('?') ? "&" : "?")}param=80y80");

    private int _trackCount;
    public int TrackCount
    {
        get => _trackCount;
        set
        {
            if (_trackCount != value)
            {
                _trackCount = value;
                OnPropertyChanged();
            }
        }
    }

    public long PlayCount { get; set; }
    public string PlayCountText => PlayCount switch
    {
        >= 100_000_000 => $"{PlayCount / 100_000_000.0:0.#}亿",
        >= 10_000 => $"{PlayCount / 10_000}万",
        > 0 => PlayCount.ToString(),
        _ => string.Empty
    };
    public string UpdateFrequency { get; set; } = string.Empty;
    public string CreatorName { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public bool IsMine { get; set; }

    public event PropertyChangedEventHandler? PropertyChanged;
    protected void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public class UserProfile
{
    public long UserId { get; set; }
    public string Nickname { get; set; } = string.Empty;
    public string AvatarUrl { get; set; } = string.Empty;
    public int VipType { get; set; }
    public bool IsLoggedIn => UserId > 0;
}

public sealed class LyricWord
{
    public TimeSpan Start { get; init; }
    public TimeSpan Duration { get; init; }
    public string Text { get; init; } = string.Empty;
}

public class LyricLine : INotifyPropertyChanged
{
    public TimeSpan Time { get; set; }
    public TimeSpan Duration { get; set; }
    public List<LyricWord> Words { get; set; } = [];
    public string Text { get; set; } = string.Empty;
    public string Translation { get; set; } = string.Empty;
    public string Romaji { get; set; } = string.Empty;
    public bool HasTranslation => !string.IsNullOrWhiteSpace(Translation);
    public bool HasRomaji => !string.IsNullOrWhiteSpace(Romaji);

    private bool _showTranslation = true;
    public bool ShowTranslation
    {
        get => _showTranslation;
        set
        {
            if (_showTranslation != value)
            {
                _showTranslation = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(DisplayTranslation));
            }
        }
    }

    private bool _showRomaji = false;
    public bool ShowRomaji
    {
        get => _showRomaji;
        set
        {
            if (_showRomaji != value)
            {
                _showRomaji = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(DisplayRomaji));
            }
        }
    }

    public bool DisplayTranslation => _showTranslation && HasTranslation;
    public bool DisplayRomaji => _showRomaji && HasRomaji;

    private bool _isActive;
    public bool IsActive
    {
        get => _isActive;
        set
        {
            if (_isActive != value)
            {
                _isActive = value;
                OnPropertyChanged();
            }
        }
    }

    private bool _isPast;
    public bool IsPast
    {
        get => _isPast;
        set
        {
            if (_isPast != value)
            {
                _isPast = value;
                OnPropertyChanged();
            }
        }
    }

    private double _blurRadius;
    public double BlurRadius
    {
        get => _blurRadius;
        set
        {
            if (Math.Abs(_blurRadius - value) > 0.01)
            {
                _blurRadius = value;
                OnPropertyChanged();
            }
        }
    }

    private double _lineOpacity = 0.45;
    public double LineOpacity
    {
        get => _lineOpacity;
        set
        {
            if (Math.Abs(_lineOpacity - value) > 0.01)
            {
                _lineOpacity = value;
                OnPropertyChanged();
            }
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    protected void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public class AlbumItem
{
    public long Id { get; set; }
    public MusicSource Source { get; set; } = MusicSource.Netease;
    public string ExternalId { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string ArtistName { get; set; } = string.Empty;
    public string CoverUrl { get; set; } = string.Empty;
    public int Size { get; set; }
    public long PublishTimeMs { get; set; }
    public string YearText => PublishTimeMs > 0
        ? DateTimeOffset.FromUnixTimeMilliseconds(PublishTimeMs).LocalDateTime.ToString("yyyy年")
        : string.Empty;
    public string DateText => PublishTimeMs > 0
        ? DateTimeOffset.FromUnixTimeMilliseconds(PublishTimeMs).LocalDateTime.ToString("yyyy年M月d日")
        : string.Empty;
}

public class ArtistSuggestion
{
    public long Id { get; set; }
    public MusicSource Source { get; set; } = MusicSource.Netease;
    public string ExternalId { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string AvatarUrl { get; set; } = string.Empty;
}

public class SearchSuggestResult
{
    public List<string> Keywords { get; set; } = [];
    public List<ArtistSuggestion> Artists { get; set; } = [];
    public List<TrackItem> Songs { get; set; } = [];
}

public class AmbientPalette
{
    public Color Primary { get; set; } = Color.FromRgb(48, 36, 78);
    public Color Secondary { get; set; } = Color.FromRgb(28, 52, 88);
    public Color Accent { get; set; } = Color.FromRgb(96, 42, 74);
    public Color DeepBase { get; set; } = Color.FromRgb(14, 14, 20);
}

public enum CommentTargetType
{
    Song,
    Album
}

public enum CommentSortMode
{
    Hot,
    Latest
}

public sealed record CommentTarget(
    MusicSource Source,
    CommentTargetType TargetType,
    long NumericId,
    string ExternalId,
    string Title,
    string Subtitle);

public sealed class CommentItem : INotifyPropertyChanged
{
    public string CommentId { get; init; } = string.Empty;
    public string Nickname { get; init; } = string.Empty;
    public string AvatarUrl { get; init; } = string.Empty;
    public string InitialText { get; init; } = "?";
    public string Content { get; init; } = string.Empty;
    public long TimeMs { get; init; }
    public string TimeText { get; init; } = string.Empty;
    public int LikedCount { get; init; }
    public string LikedCountText { get; init; } = string.Empty;
    public int ReplyCount { get; init; }
    public string Location { get; init; } = string.Empty;
    public string RepliedSummary { get; init; } = string.Empty;
    public bool HasRepliedSummary => !string.IsNullOrWhiteSpace(RepliedSummary);
    public string MetaLine { get; init; } = string.Empty;

    private ImageSource? _avatarSource;
    public ImageSource? AvatarSource
    {
        get => _avatarSource;
        set
        {
            if (!ReferenceEquals(_avatarSource, value))
            {
                _avatarSource = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(HasAvatar));
            }
        }
    }

    public bool HasAvatar => _avatarSource != null;

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public sealed record CommentPageResult(
    List<CommentItem> Items,
    int TotalCount,
    bool HasMore,
    string NextCursor,
    int PageIndex);

internal static class CommentText
{
    public const int MaxRepliedLength = 120;
    public const int MaxContentLength = 1500;

    public static string FirstGlyph(string? nickname)
    {
        var trimmed = (nickname ?? string.Empty).Trim();
        if (trimmed.Length == 0) return "?";
        return char.IsHighSurrogate(trimmed[0]) && trimmed.Length >= 2
            ? trimmed[..2]
            : trimmed[..1].ToUpperInvariant();
    }

    public static string TruncateContent(string? text, int maxLength = MaxContentLength)
    {
        if (string.IsNullOrWhiteSpace(text) || maxLength <= 0) return string.Empty;
        var trimmed = text.Trim();
        return trimmed.Length <= maxLength ? trimmed : string.Concat(trimmed.AsSpan(0, maxLength - 1), "…");
    }

    public static string TruncateSingleLine(string? text, int maxLength = MaxRepliedLength)
    {
        if (string.IsNullOrWhiteSpace(text) || maxLength <= 0) return string.Empty;
        var flat = text.Replace("\r\n", " ", StringComparison.Ordinal)
                       .Replace('\r', ' ')
                       .Replace('\n', ' ')
                       .Trim();
        while (flat.Contains("  ", StringComparison.Ordinal))
            flat = flat.Replace("  ", " ", StringComparison.Ordinal);
        return flat.Length <= maxLength ? flat : string.Concat(flat.AsSpan(0, maxLength - 1), "…");
    }

    public static string FormatTime(long timeMs)
    {
        if (timeMs <= 0) return string.Empty;
        try
        {
            var local = DateTimeOffset.FromUnixTimeMilliseconds(timeMs).LocalDateTime;
            return local.Year == DateTime.Now.Year
                ? local.ToString("MM-dd HH:mm")
                : local.ToString("yyyy-MM-dd HH:mm");
        }
        catch (ArgumentOutOfRangeException)
        {
            return string.Empty;
        }
    }

    public static string FormatCount(int count)
    {
        if (count <= 0) return string.Empty;
        if (count >= 100000) return $"{count / 10000}万";
        if (count >= 10000) return $"{count / 10000.0:0.0}万";
        return count.ToString();
    }

    public static string BuildMetaLine(string timeText, string location, int replyCount)
    {
        var parts = new List<string>(3);
        if (!string.IsNullOrWhiteSpace(timeText)) parts.Add(timeText);
        if (!string.IsNullOrWhiteSpace(location)) parts.Add(location.Trim());
        if (replyCount > 0) parts.Add($"{replyCount} 条回复");
        return string.Join(" · ", parts);
    }
}
