using System.Diagnostics;
using System.Text.RegularExpressions;
using SkiaSharp;
using Windows.Media.Control;
using Windows.Storage.Streams;
using WislandSharp.Core;

namespace WislandSharp.Services;

/// <summary>
/// 系统媒体会话检测。事件触发刷新，空闲时低频轮询，并沿用 NotchPeninsula
/// 的会话选择、标题纠偏和 B 站残留会话处理。
/// </summary>
public sealed class MediaService : IDisposable
{
    private static readonly string[] BrowserAppIds =
    [
        "chrome", "edge", "firefox", "brave", "opera", "vivaldi",
        "qqbrowser", "360se", "360chrome", "sogou"
    ];

    private static readonly string[] BrowserVideoSuffixes =
    [
        "_哔哩哔哩_bilibili",
        "-电视剧-高清完整正版视频在线观看-优酷",
        "-电影-高清完整正版视频在线观看-优酷",
        "-综艺-高清完整正版视频在线观看-优酷",
        "-最新热门短剧大全-免费短剧在线观看",
        "-动漫-高清完整正版视频在线观看-优酷",
        "-少儿-高清完整正版视频在线观看-优酷",
        "-纪录片-高清完整正版视频在线观看-优酷",
        "-体育-高清完整正版视频在线观看-优酷",
        "-文化-高清完整正版视频在线观看-优酷",
        "-游戏-高清完整正版视频在线观看-优酷",
        "-音乐-高清完整正版视频在线观看-优酷",
        " - YouTube",
        " - YouTube Music"
    ];

    private static readonly Regex PlayingTitleRegex = new(
        @"^正在播放[:：]\s*(.*?)\s*-\s*(.*)$",
        RegexOptions.Compiled);

    private readonly WislandConfig _config;
    private readonly CancellationTokenSource _cts = new();
    private readonly AutoResetEvent _wake = new(false);
    private readonly object _gate = new();
    private readonly Thread _thread;
    private readonly Dictionary<string, GlobalSystemMediaTransportControlsSession> _watchedSessions
        = new(StringComparer.OrdinalIgnoreCase);

    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private GlobalSystemMediaTransportControlsSession? _session;
    private MediaSnapshot _snapshot = new();

    private bool _started;
    private bool _disposed;
    private bool _hasSession;
    private bool _playing;
    private bool _canPrevious;
    private bool _canNext;
    private string _currentAppId = "";
    private string _appName = "";
    private string _trackKey = "";
    private string _title = "";
    private string _artist = "";
    private string _album = "";
    private double _position;
    private double _duration;
    private long _stamp;
    private SKBitmap? _cover;
    private DateTime _coverTryAt = DateTime.MinValue;

    private volatile string _staleAppId = "";
    private string _staleTitle = "";

    public event Action<MediaSnapshot>? Changed;

    public MediaSnapshot Snapshot
    {
        get { lock (_gate) return _snapshot; }
    }

    public MediaService(WislandConfig config)
    {
        _config = config;
        _thread = new Thread(Run)
        {
            IsBackground = true,
            Name = "Wisland media"
        };
    }

    public void Start()
    {
        if (_started) return;
        _started = true;
        _thread.Start();
    }

    public void RequestRefresh() => _wake.Set();

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _cts.Cancel();
        _wake.Set();
        try { _thread.Join(1600); } catch { }

        if (_manager != null)
        {
            try { _manager.SessionsChanged -= OnSessionsChanged; } catch { }
            _manager = null;
        }
        SetCurrentSession(null);
        lock (_watchedSessions)
        {
            foreach (var session in _watchedSessions.Values)
            {
                try { session.PlaybackInfoChanged -= OnPlaybackInfoChanged; } catch { }
            }
            _watchedSessions.Clear();
        }
        lock (_gate)
        {
            _cover?.Dispose();
            _cover = null;
        }
        _cts.Dispose();
        _wake.Dispose();
    }

    private void Run()
    {
        while (!_cts.IsCancellationRequested)
        {
            try
            {
                UpdateAsync().GetAwaiter().GetResult();
            }
            catch
            {
                // 单个会话属性异常不能让媒体线程退出。
            }

            if (_cts.IsCancellationRequested) break;
            int delay = Volatile.Read(ref _hasSession) ? 220 : 500;
            _wake.WaitOne(delay);
        }
    }

    private async Task UpdateAsync()
    {
        await EnsureManagerAsync().ConfigureAwait(false);
        var manager = _manager;
        if (manager == null) return;

        IReadOnlyList<GlobalSystemMediaTransportControlsSession> sessions;
        try { sessions = manager.GetSessions(); }
        catch { return; }

        SyncWatchers(sessions);
        if (_staleAppId.Length > 0)
            await TryRecoverStaleAsync(sessions).ConfigureAwait(false);

        var candidates = new List<GlobalSystemMediaTransportControlsSession>(sessions.Count);
        for (int i = 0; i < sessions.Count; i++)
        {
            string appId = sessions[i].SourceAppUserModelId ?? "";
            if (appId.Length == 0) continue;
            if (_staleAppId.Length > 0 &&
                string.Equals(appId, _staleAppId, StringComparison.OrdinalIgnoreCase))
                continue;
            candidates.Add(sessions[i]);
        }

        var chosen = PickAutoSession(candidates);
        if (chosen == null)
        {
            ClearSession();
            Publish();
            return;
        }

        await ReadSessionAsync(chosen).ConfigureAwait(false);
    }

    private async Task EnsureManagerAsync()
    {
        if (_manager != null) return;
        try
        {
            _manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            if (_manager != null)
                _manager.SessionsChanged += OnSessionsChanged;
        }
        catch
        {
            _manager = null;
        }
    }

    private void OnSessionsChanged(
        GlobalSystemMediaTransportControlsSessionManager sender,
        SessionsChangedEventArgs args) => _wake.Set();

    private void OnPlaybackInfoChanged(
        GlobalSystemMediaTransportControlsSession sender,
        PlaybackInfoChangedEventArgs args) => _wake.Set();

    private void OnCurrentMediaPropertiesChanged(
        GlobalSystemMediaTransportControlsSession sender,
        MediaPropertiesChangedEventArgs args) => _wake.Set();

    private void SyncWatchers(
        IReadOnlyList<GlobalSystemMediaTransportControlsSession> sessions)
    {
        lock (_watchedSessions)
        {
            if (_watchedSessions.Count > 0)
            {
                var stale = new List<string>();
                foreach (var pair in _watchedSessions)
                {
                    bool alive = false;
                    for (int i = 0; i < sessions.Count; i++)
                    {
                        if (string.Equals(sessions[i].SourceAppUserModelId, pair.Key,
                                StringComparison.OrdinalIgnoreCase))
                        {
                            alive = true;
                            break;
                        }
                    }
                    if (!alive) stale.Add(pair.Key);
                }

                foreach (string key in stale)
                {
                    try { _watchedSessions[key].PlaybackInfoChanged -= OnPlaybackInfoChanged; }
                    catch { }
                    _watchedSessions.Remove(key);
                }
            }

            for (int i = 0; i < sessions.Count; i++)
            {
                var session = sessions[i];
                string appId = session.SourceAppUserModelId ?? "";
                if (appId.Length == 0) continue;

                if (_watchedSessions.TryGetValue(appId, out var watched))
                {
                    if (ReferenceEquals(watched, session)) continue;
                    try { watched.PlaybackInfoChanged -= OnPlaybackInfoChanged; } catch { }
                }

                session.PlaybackInfoChanged += OnPlaybackInfoChanged;
                _watchedSessions[appId] = session;
            }
        }
    }

    private GlobalSystemMediaTransportControlsSession? PickAutoSession(
        IReadOnlyList<GlobalSystemMediaTransportControlsSession> sessions)
    {
        if (sessions.Count == 0) return null;

        var priority = _config.Media.Priority;
        int Rank(GlobalSystemMediaTransportControlsSession session)
        {
            string appId = (session.SourceAppUserModelId ?? "").ToLowerInvariant();
            for (int i = 0; i < priority.Count; i++)
                if (appId.Contains(priority[i], StringComparison.OrdinalIgnoreCase))
                    return i;
            return priority.Count;
        }

        return sessions
            .OrderByDescending(IsSessionPlaying)
            .ThenBy(Rank)
            .ThenBy(session => string.Equals(session.SourceAppUserModelId, _currentAppId,
                StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .FirstOrDefault();
    }

    private static bool IsSessionPlaying(GlobalSystemMediaTransportControlsSession session)
    {
        try
        {
            return session.GetPlaybackInfo()?.PlaybackStatus ==
                   GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
        }
        catch
        {
            return false;
        }
    }

    private async Task TryRecoverStaleAsync(
        IReadOnlyList<GlobalSystemMediaTransportControlsSession> sessions)
    {
        string staleId = _staleAppId;
        GlobalSystemMediaTransportControlsSession? staleSession = null;
        for (int i = 0; i < sessions.Count; i++)
        {
            if (string.Equals(sessions[i].SourceAppUserModelId, staleId,
                    StringComparison.OrdinalIgnoreCase))
            {
                staleSession = sessions[i];
                break;
            }
        }

        if (staleSession == null)
        {
            if (!MediaSessionValidity.HasVisibleWindow(staleId))
                ClearStale();
            return;
        }

        if (IsSessionPlaying(staleSession))
        {
            ClearStale();
            return;
        }

        string title = await ReadTitleAsync(staleSession).ConfigureAwait(false);
        bool newContent = title.Length > 0 &&
                          !string.Equals(title, _staleTitle, StringComparison.Ordinal);
        if (newContent && MediaSessionValidity.HasVisibleWindowWithTitle(staleId, title))
            ClearStale();
    }

    private void ClearStale()
    {
        _staleAppId = "";
        _staleTitle = "";
        MediaSessionValidity.Reset();
        _wake.Set();
    }

    private async Task ReadSessionAsync(GlobalSystemMediaTransportControlsSession session)
    {
        GlobalSystemMediaTransportControlsSessionMediaProperties? props = null;
        try
        {
            props = await WithTimeout(session.TryGetMediaPropertiesAsync().AsTask(), 2500);
        }
        catch { }

        GlobalSystemMediaTransportControlsSessionPlaybackInfo? playback = null;
        try { playback = session.GetPlaybackInfo(); }
        catch { }

        bool playing = playback?.PlaybackStatus ==
                       GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
        bool canPrevious = playback?.Controls?.IsPreviousEnabled == true;
        bool canNext = playback?.Controls?.IsNextEnabled == true;

        string appId = session.SourceAppUserModelId ?? "";
        bool sameApp = string.Equals(appId, _currentAppId, StringComparison.OrdinalIgnoreCase);
        string title = props?.Title ?? (sameApp ? _title : "");
        string artist = props?.Artist ?? "";
        string album = props?.AlbumTitle ?? (sameApp ? _album : "");

        if (IsBilibili(appId))
        {
            artist = "";
            title = CleanBilibiliTitle(title);
        }
        else if (IsBrowser(appId))
        {
            title = CleanBrowserTitle(title, out artist);
        }

        if (MediaSessionValidity.InspectLiveWindows(appId, title,
                out bool titleConfirmed, out string liveTitle) &&
            !titleConfirmed && liveTitle.Length > 0)
        {
            title = CleanBilibiliTitle(liveTitle);
        }

        if (string.IsNullOrWhiteSpace(title))
            title = sameApp && _title.Length > 0 ? _title : FriendlyName(appId);
        if (string.IsNullOrWhiteSpace(artist) && sameApp &&
            string.Equals(title, _title, StringComparison.Ordinal))
            artist = _artist;

        string key = appId + "|" + title + "|" + artist;
        if (!string.Equals(key, _trackKey, StringComparison.Ordinal))
        {
            _trackKey = key;
            _coverTryAt = DateTime.MinValue;
            lock (_gate)
            {
                _cover = null;
            }
        }

        if (_cover == null &&
            (DateTime.UtcNow - _coverTryAt).TotalMilliseconds >= 900)
        {
            _coverTryAt = DateTime.UtcNow;
            SKBitmap? loaded = null;
            try { loaded = await ReadCoverAsync(session); }
            catch { }

            if (loaded != null)
            {
                if (string.Equals(key, _trackKey, StringComparison.Ordinal))
                {
                    lock (_gate)
                    {
                        _cover = loaded;
                    }
                    loaded = null;
                }
                loaded?.Dispose();
            }
        }

        var (position, duration) = ReadTimeline(session, playing);

        if (MediaSessionValidity.IsTrackedApp(appId))
        {
            if (playing)
            {
                MediaSessionValidity.NoteAlive(appId);
            }
            else if (title.Length > 0 && MediaSessionValidity.IsStale(appId, title))
            {
                _staleAppId = appId;
                _staleTitle = title;
                ClearSession();
                Publish();
                return;
            }
        }

        SetCurrentSession(session);
        lock (_gate)
        {
            _hasSession = true;
            _playing = playing;
            _canPrevious = canPrevious;
            _canNext = canNext;
            _currentAppId = appId;
            _appName = FriendlyName(appId);
            _title = title;
            _artist = artist;
            _album = album;
            _position = position;
            _duration = duration;
            _stamp = Environment.TickCount64;
        }
        Publish();
    }

    private static (double Position, double Duration) ReadTimeline(
        GlobalSystemMediaTransportControlsSession session, bool playing)
    {
        double position = 0;
        double duration = 0;
        try
        {
            var timeline = session.GetTimelineProperties();
            double start = timeline.StartTime.TotalSeconds;
            double end = timeline.EndTime.TotalSeconds;
            if (end <= start) end = timeline.MaxSeekTime.TotalSeconds;
            duration = Math.Max(0, end - start);
            position = Math.Max(0, timeline.Position.TotalSeconds - start);

            if (playing)
            {
                double age = (DateTimeOffset.UtcNow - timeline.LastUpdatedTime).TotalSeconds;
                if (age > 0 && age < 6 * 3600) position += age;
            }
            if (duration > 0) position = Math.Min(position, duration);
        }
        catch { }
        return (position, duration);
    }

    private void SetCurrentSession(GlobalSystemMediaTransportControlsSession? session)
    {
        if (ReferenceEquals(_session, session)) return;
        if (_session != null)
        {
            try { _session.MediaPropertiesChanged -= OnCurrentMediaPropertiesChanged; }
            catch { }
        }
        _session = session;
        if (_session != null)
        {
            try { _session.MediaPropertiesChanged += OnCurrentMediaPropertiesChanged; }
            catch { }
        }
    }

    private void ClearSession()
    {
        SetCurrentSession(null);
        lock (_gate)
        {
            _hasSession = false;
            _playing = false;
            _canPrevious = false;
            _canNext = false;
            _currentAppId = "";
            _appName = "";
            _trackKey = "";
            _title = "";
            _artist = "";
            _album = "";
            _position = 0;
            _duration = 0;
            _stamp = Environment.TickCount64;
            _cover = null;
        }
    }

    private void Publish()
    {
        MediaSnapshot previous;
        MediaSnapshot next;
        lock (_gate)
        {
            if (!_hasSession && !_snapshot.HasSession &&
                _snapshot.Title.Length == 0 && _snapshot.Cover == null)
                return;

            previous = _snapshot;
            next = new MediaSnapshot
            {
                HasSession = _hasSession,
                AppId = _currentAppId,
                AppName = _appName,
                Title = _title,
                Artist = _artist,
                Album = _album,
                Playing = _playing,
                PositionSeconds = _position,
                DurationSeconds = _duration,
                StampTicks = _stamp,
                CanPrevious = _canPrevious,
                CanNext = _canNext,
                Cover = _cover
            };
            _snapshot = next;
        }

        if (previous.Cover != null && !ReferenceEquals(previous.Cover, next.Cover))
            previous.Cover.Dispose();
        try { Changed?.Invoke(next); } catch { }
    }

    private static async Task<string> ReadTitleAsync(
        GlobalSystemMediaTransportControlsSession session)
    {
        try
        {
            var props = await WithTimeout(session.TryGetMediaPropertiesAsync().AsTask(), 2500);
            return props?.Title ?? "";
        }
        catch
        {
            return "";
        }
    }

    private static async Task<SKBitmap?> ReadCoverAsync(
        GlobalSystemMediaTransportControlsSession session)
    {
        try
        {
            var props = await WithTimeout(session.TryGetMediaPropertiesAsync().AsTask(), 2500);
            if (props?.Thumbnail == null) return null;

            using IRandomAccessStreamWithContentType stream =
                await WithTimeout(props.Thumbnail.OpenReadAsync().AsTask(), 2500)
                ?? throw new TimeoutException();
            uint size = (uint)Math.Min(stream.Size, 8 * 1024 * 1024);
            if (size == 0) return null;

            using var reader = new DataReader(stream.GetInputStreamAt(0));
            await WithTimeout(reader.LoadAsync(size).AsTask(), 2500)
                .ConfigureAwait(false);
            byte[] bytes = new byte[size];
            reader.ReadBytes(bytes);
            return SKBitmap.Decode(bytes);
        }
        catch
        {
            return null;
        }
    }

    private static async Task<T?> WithTimeout<T>(Task<T> task, int milliseconds)
    {
        Task completed = await Task.WhenAny(task, Task.Delay(milliseconds));
        if (completed != task) return default;
        return await task;
    }

    private static bool IsBrowser(string appId)
    {
        foreach (string key in BrowserAppIds)
            if (appId.Contains(key, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    private static bool IsBilibili(string appId) =>
        appId.Contains("bilibili", StringComparison.OrdinalIgnoreCase);

    private static string CleanBrowserTitle(string title, out string artist)
    {
        artist = "";
        string trimmed = title.TrimEnd();
        var match = PlayingTitleRegex.Match(trimmed);
        if (match.Success)
        {
            artist = match.Groups[2].Value.Trim();
            trimmed = match.Groups[1].Value.Trim();
        }
        else if (trimmed.StartsWith("正在播放", StringComparison.Ordinal) &&
                 trimmed.Length > 4 && (trimmed[4] == ':' || trimmed[4] == '：'))
        {
            trimmed = trimmed[5..].Trim();
        }

        foreach (string suffix in BrowserVideoSuffixes)
            if (trimmed.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                return trimmed[..^suffix.Length].TrimEnd();
        return trimmed;
    }

    private static string CleanBilibiliTitle(string title)
    {
        string result = title.Trim();
        foreach (string suffix in new[] { " - 哔哩哔哩", "_哔哩哔哩_bilibili" })
            if (result.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                return result[..^suffix.Length].TrimEnd();
        return result;
    }

    private static string FriendlyName(string appId)
    {
        string low = appId.ToLowerInvariant();
        (string Key, string Name)[] known =
        {
            ("cloudmusic", "网易云音乐"), ("bilibili", "哔哩哔哩"),
            ("qqmusic", "QQ音乐"), ("kugou", "酷狗音乐"),
            ("spotify", "Spotify"), ("chrome", "Chrome"), ("msedge", "Edge"),
            ("firefox", "Firefox"), ("zen", "Zen"), ("potplayer", "PotPlayer"),
            ("vlc", "VLC"), ("justsolo", "Just Solo")
        };
        foreach (var item in known)
            if (low.Contains(item.Key, StringComparison.Ordinal)) return item.Name;

        string value = appId;
        foreach (char separator in new[] { '!', '\\', '/' })
        {
            int index = value.LastIndexOf(separator);
            if (index >= 0) value = value[(index + 1)..];
        }
        if (value.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            value = value[..^4];
        return string.IsNullOrWhiteSpace(value) ? "媒体" : value;
    }

    public void TogglePlay()
    {
        var session = _session;
        if (session == null) return;
        _ = Task.Run(async () =>
        {
            try { await session.TryTogglePlayPauseAsync(); } catch { }
        });
    }

    public void Next()
    {
        var session = _session;
        if (session == null) return;
        _ = Task.Run(async () =>
        {
            try { await session.TrySkipNextAsync(); } catch { }
        });
    }

    public void Previous()
    {
        var session = _session;
        if (session == null) return;
        _ = Task.Run(async () =>
        {
            try { await session.TrySkipPreviousAsync(); } catch { }
        });
    }

    public void Seek(double seconds)
    {
        var session = _session;
        if (session == null) return;
        long ticks = (long)(Math.Max(0, seconds) * 10_000_000);
        _ = Task.Run(async () =>
        {
            try { await session.TryChangePlaybackPositionAsync(ticks); } catch { }
        });
    }
}
