using System.Diagnostics;
using SkiaSharp;
using WislandSharp.Core;
using WislandSharp.Services;

namespace WislandSharp.UI;

public sealed partial class IslandRenderer
{
    public const float WinW = 700f;
    public const float WinH = 500f;
    private const float ExpW = 640f;
    private const float Pad = 12f;
    private const float NavH = 36f;
    private const float NavSlot = 32f;
    private const float NavIconSize = 16.5f;
    private const float NavLabelGap = 10f;
    private const float NavLabelPad = 14f;
    private const float PageGap = 8f;
    private const float Fillet = 13f;
    private const float TopShoulder = 12f;

    private readonly object _lock = new();
    private readonly WislandConfig _config;
    private readonly IslandActions _actions;
    private readonly MediaService _media;
    private readonly WeatherService _weather;
    private readonly StockService _stocks;
    private readonly SystemService _system;
    private readonly ClipboardService _clipboard;
    private readonly LyricsService _lyricsService;
    private readonly NotificationService _notifications;
    private readonly TranslationService _translate;
    private readonly LiveSubtitleService _subtitles;
    private readonly ThemeEngine _theme;
    private readonly PetFace _pet = new();
    private Backdrop? _backdrop;
    private SKBitmap? _mediaCover;
    private SongLyrics? _lyrics;
    private float _lyricWidth;
    private string _pendingLyricsKey = "";
    private SongLyrics? _pendingLyrics;

    private MediaSnapshot _mediaState = new();
    private WeatherSnapshot _weatherState = new();
    private IReadOnlyList<StockQuote> _stockState = Array.Empty<StockQuote>();
    private SystemSnapshot _systemState = new();
    private IReadOnlyList<ClipboardEntry> _clipState = Array.Empty<ClipboardEntry>();
    private NotificationSnapshot _notificationState = new();
    private long _notificationVersion;
    private TranslationSnapshot _translationState = new();
    private SubtitleSnapshot _subtitleState = new();
    private long _subtitleUntil;

    private readonly Spring _expand = new(0);
    private readonly Spring _pageHeight = new(252);
    private readonly Spring _compactW = new(214);
    private readonly Spring _compactH = new(34);
    private readonly Spring _navSlide = new(1);
    private Spring _volumeGlow = new(0);

    private bool _expanded;
    private bool _hover;
    private bool _pinned;
    private bool _passthrough;
    private bool _longOff;
    private long _hoverSince;
    private long _leaveSince;
    private long _lastClick;
    private float _lastClickX, _lastClickY;
    private float _mouseX, _mouseY;
    private float _peak;
    private float _dpiScale = 1f;

    private string _view;
    private string _previousView = "clock";
    private long _lastPlayingAt;
    private long _viewChangedAt;
    private long _mediaStoppedAt;

    private int _navIndex;
    private int _navFromIndex;
    private int _hoverNav = -1;
    private int _hoverClipboardRow = -1;
    private bool _draggingVolume;
    private bool _draggingBrightness;
    private bool _translateInputActive;
    private bool _translateInputHovered;
    private long _translateInputHoldUntil;
    private bool _translateTargetMenuOpen;
    private string _translateFeedback = "";
    private long _translateFeedbackUntil;
    private bool _translateFeedbackError;
    private IslandHit _translatePulseHit;
    private long _translatePulseAt;
    private long _translatePulseUntil;
    private bool _translatePulseError;
    private float _volumeUi;
    private float _brightnessUi = -1f;
    private long _volumeUiAt;
    private long _brightnessUiAt;
    private long _lastVolumeApplyAt;

    private SKPath _path = new();
    private SKRect _body;
    private readonly NavHit[] _navHits =
    {
        new(), new(), new(), new(), new(), new(), new(), new()
    };
    private readonly SKRect[] _navFromRects = new SKRect[8];
    private readonly SKRect[] _navTargetRects = new SKRect[8];
    private readonly float[] _navFromLabelAlphas = new float[8];
    private readonly float[] _navLabelAlphas = new float[8];
    private SKRect _navPillRect;
    private bool _navTransitionPending;
    private bool _navAnimating;
    private readonly List<(IslandHit Hit, SKRect Rect, int Index)> _pageHits = new();
    private SKRect _compactPlayRect;
    private SKRect _mediaProgressRect;
    private SKRect _translateInputRect;
    private SKRect _volumeRect;
    private SKRect _brightnessRect;

    private string _activityTitle = "";
    private string _activitySub = "";
    private long _activityUntil;
    private long _activityStart;
    private SKColor _activityColor;
    private string _activityGlyph = "\uE946";

    private readonly Dictionary<string, SKBitmap?> _iconCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly string[] _navIcons =
    {
        LucideIcons.Home, LucideIcons.MessageCircleMore, LucideIcons.TrendingUp,
        LucideIcons.Sun, LucideIcons.SlidersHorizontal, LucideIcons.Clipboard,
        LucideIcons.Languages, LucideIcons.Mic
    };
    private readonly string[] _navLabels =
    {
        "主页", "消息", "股票", "天气", "控制", "剪贴板", "翻译", "字幕"
    };

    private sealed class NavHit
    {
        public SKRect Rect;
        public IslandHit Hit;
        public string Label = "";
    }

    public IslandRenderer(WislandConfig config, IslandActions actions, MediaService media,
        WeatherService weather, StockService stocks, SystemService system, ClipboardService clipboard,
        LyricsService lyricsService, NotificationService notifications,
        TranslationService translate, LiveSubtitleService subtitles)
    {
        _config = config;
        _actions = actions;
        _media = media;
        _weather = weather;
        _stocks = stocks;
        _system = system;
        _clipboard = clipboard;
        _lyricsService = lyricsService;
        _notifications = notifications;
        _translate = translate;
        _subtitles = subtitles;
        _theme = new ThemeEngine(config.Island.Theme);
        _view = string.IsNullOrWhiteSpace(config.Island.CompactView) ? "clock" : config.Island.CompactView;
        if (!config.Island.ShowIdlePet && _view == "pet") _view = "clock";
        _pinned = string.Equals(config.Island.ExpandMode, "always", StringComparison.OrdinalIgnoreCase);
        _passthrough = config.Island.Passthrough;
        _viewChangedAt = Environment.TickCount64;

        _media.Changed += SetMedia;
        _weather.Changed += SetWeather;
        _stocks.Changed += SetStocks;
        _system.Changed += SetSystem;
        _clipboard.Changed += SetClipboard;
        _lyricsService.Changed += SetLyrics;
        _notifications.Changed += SetNotifications;
        _notifications.NewNotification += OnNewNotification;
        _translate.Changed += SetTranslation;
        _subtitles.Changed += SetSubtitles;
        _weatherState = _weather.Snapshot;
        _stockState = _stocks.Snapshot;
        _systemState = _system.Snapshot;
        _volumeUi = _systemState.Volume;
        _brightnessUi = _systemState.Brightness >= 0 ? _systemState.Brightness / 100f : -1f;
        long now = Environment.TickCount64;
        _volumeUiAt = now - 1000;
        _brightnessUiAt = now - 1000;
        _clipState = _clipboard.Items;
        _notificationState = _notifications.Snapshot;
        _translationState = _translate.Snapshot;
        _subtitleState = _subtitles.Snapshot;
    }

    public void SetBackdrop(Backdrop backdrop) => _backdrop = backdrop;
    public ThemeEngine Theme => _theme;
    public bool Expanded { get { lock (_lock) return _expanded; } }
    public bool Pinned { get { lock (_lock) return _pinned; } }
    public bool Passthrough { get { lock (_lock) return _passthrough; } }
    public int NavIndex { get { lock (_lock) return _navIndex; } }
    public string ThemeMode => _theme.Mode;

    public (bool Visible, SKRect Rect, SKColor Background, SKColor Foreground, string Hint)
        GetTranslationInputState()
    {
        lock (_lock)
        {
            bool visible = _expanded && _navIndex == 6 &&
                           _translateInputRect.Width > 1f && _expand.Value > 0.82f;
            return (visible, _translateInputRect, InputSurfaceColor(), _theme.Text(1f),
                "输入要翻译的内容，Ctrl+Enter 翻译");
        }
    }
    public bool NeedsFastFrames
    {
        get
        {
            lock (_lock)
            {
                return !_expand.Rest || !_compactW.Rest || !_compactH.Rest || !_pageHeight.Rest ||
                       !_navSlide.Rest || _navTransitionPending || _navAnimating ||
                       _activityUntil > Environment.TickCount64 ||
                       _translatePulseUntil > Environment.TickCount64 ||
                       _draggingVolume || _draggingBrightness;
            }
        }
    }

    public bool NeedsMediumFrames
    {
        get
        {
            lock (_lock)
            {
                long now = Environment.TickCount64;
                return _hover ||
                       (_mediaState.HasSession && (_mediaState.Playing || _view == "music")) ||
                       _view == "pet" || SubtitleVisibleLocked(now);
            }
        }
    }

    public bool NeedsSlowFrames
    {
        get
        {
            lock (_lock) return _expanded;
        }
    }

    public void SetDpiScale(float scale)
    {
        lock (_lock) _dpiScale = Math.Clamp(scale, 0.75f, 3f);
    }

    public void SetTranslationInputActive(bool active)
    {
        lock (_lock)
        {
            _translateInputActive = active;
            if (active) _leaveSince = 0;
        }
        _actions.RequestRender?.Invoke();
    }

    public void SetTranslationInputHover(bool hover)
    {
        long now = Environment.TickCount64;
        lock (_lock)
        {
            if (_translateInputHovered == hover) return;
            _translateInputHovered = hover;
            if (hover)
                _leaveSince = 0;
            else if (!_hover)
                _leaveSince = now;
        }
        _actions.RequestRender?.Invoke();
    }

    public void HoldTranslationInputOpen(int milliseconds = 1200)
    {
        long now = Environment.TickCount64;
        lock (_lock)
        {
            _translateInputHoldUntil = Math.Max(_translateInputHoldUntil,
                now + Math.Max(300, milliseconds));
            _leaveSince = 0;
        }
        _actions.RequestRender?.Invoke();
    }

    public void SetMedia(MediaSnapshot state)
    {
        lock (_lock)
        {
            if (_lyrics != null &&
                (!string.Equals(_mediaState.Title, state.Title, StringComparison.Ordinal) ||
                 !string.Equals(_mediaState.Artist, state.Artist, StringComparison.Ordinal)))
            {
                _lyrics = null;
                _lyricWidth = 0;
            }
            SKBitmap? clone = null;
            try { clone = state.Cover?.Copy(); } catch { }
            _mediaCover?.Dispose();
            _mediaCover = clone;
            _mediaState = state;
            ApplyLyricsLocked();
            bool playing = state.HasSession && state.Playing && !string.IsNullOrWhiteSpace(state.Title);
            if (playing)
            {
                _lastPlayingAt = Environment.TickCount64;
                _mediaStoppedAt = 0;
                if (_config.Media.AutoShow && _view != "music")
                {
                    _previousView = _view;
                    _view = "music";
                    _viewChangedAt = Environment.TickCount64;
                }
            }
            else if (_mediaStoppedAt == 0)
            {
                _mediaStoppedAt = Environment.TickCount64;
            }
        }
    }

    public void SetWeather(WeatherSnapshot state) { lock (_lock) _weatherState = state; }
    public void SetStocks(IReadOnlyList<StockQuote> state) { lock (_lock) _stockState = state; }
    public void SetSystem(SystemSnapshot state)
    {
        lock (_lock)
        {
            _systemState = state;
            long now = Environment.TickCount64;
            if (!_draggingVolume && now - _volumeUiAt > 250)
                _volumeUi = state.Volume;
            if (!_draggingBrightness && now - _brightnessUiAt > 250)
                _brightnessUi = state.Brightness >= 0 ? state.Brightness / 100f : -1f;
        }
    }
    public void SetClipboard(IReadOnlyList<ClipboardEntry> state) { lock (_lock) _clipState = state; }
    public void SetNotifications(NotificationSnapshot state)
    {
        lock (_lock)
        {
            if (state.Version < _notificationVersion) return;
            _notificationVersion = state.Version;
            _notificationState = state;
        }
    }

    private void SetTranslation(TranslationSnapshot state)
    {
        bool completed;
        bool failed;
        bool expanded;
        string detail;
        lock (_lock)
        {
            bool wasBusy = _translationState.Busy;
            _translationState = state;
            expanded = _expanded;
            completed = wasBusy && !state.Busy && !string.IsNullOrWhiteSpace(state.Result);
            failed = wasBusy && !state.Busy && !string.IsNullOrWhiteSpace(state.Error);
            detail = failed ? state.Error : state.Result;
        }

        if (completed && !expanded)
        {
            string first = string.Join(" ", detail.Split((char[]?)null,
                StringSplitOptions.RemoveEmptyEntries));
            if (first.Length > 72) first = first[..72];
            ShowActivity("翻译完成", first, "\uE8C1",
                seconds: Math.Min(12, 4 + first.Length * 0.1));
        }
        else if (failed && !expanded)
        {
            ShowActivity("翻译失败", detail, "\uE8C1", seconds: 4);
        }
        _actions.RequestRender?.Invoke();
    }

    private void SetSubtitles(SubtitleSnapshot state)
    {
        lock (_lock)
        {
            _subtitleState = state;
            if (!string.IsNullOrWhiteSpace(state.Source) ||
                !string.IsNullOrWhiteSpace(state.Translation))
            {
                int hold = Math.Clamp(_config.Live.HoldSeconds, 1, 30);
                _subtitleUntil = Environment.TickCount64 + hold * 1000L;
            }
            else if (!state.Running && !state.Starting)
            {
                _subtitleUntil = 0;
            }
        }
        _actions.RequestRender?.Invoke();
    }

    private void OnNewNotification(NotificationItem item)
    {
        lock (_lock)
        {
            _notificationState = _notifications.Snapshot;
            _notificationVersion = _notificationState.Version;
        }
        if (item.Kind is "qq" or "wechat" or "mail")
        {
            string sub = string.IsNullOrWhiteSpace(item.Sender) ? item.Preview : item.Sender;
            ShowActivity($"{item.AppName} 新消息", sub, "\uE8BD",
                item.Kind == "qq" ? new SKColor(18, 183, 245) :
                item.Kind == "wechat" ? new SKColor(7, 193, 96) : new SKColor(255, 159, 10),
                seconds: 3.2);
        }
    }

    private void SetLyrics(string key, SongLyrics? lyrics)
    {
        lock (_lock)
        {
            _pendingLyricsKey = key;
            _pendingLyrics = lyrics;
            ApplyLyricsLocked();
        }
    }

    private void ApplyLyricsLocked()
    {
        string current = $"{_mediaState.Title}|{_mediaState.Artist}|{Math.Round(_mediaState.DurationSeconds)}";
        if (!string.Equals(_pendingLyricsKey, current, StringComparison.Ordinal)) return;
        _lyrics = _pendingLyrics;
        _lyricWidth = _lyrics == null ? 0 : Math.Clamp(_lyrics.MaxLineWidth + 170, 360, 760);
    }

    public void ShowActivity(string title, string sub = "", string glyph = "\uE946", SKColor? color = null, double seconds = 2.4)
    {
        lock (_lock)
        {
            _activityTitle = title;
            _activitySub = sub;
            _activityGlyph = glyph;
            _activityColor = color ?? SKColors.Transparent;
            _activityStart = Environment.TickCount64;
            _activityUntil = _activityStart + (long)(seconds * 1000);
        }
        _actions.RequestRender?.Invoke();
    }

    private void ShowTranslateFeedback(string text, bool error, IslandHit hit,
        double seconds = 3.0)
    {
        long now = Environment.TickCount64;
        lock (_lock)
        {
            _translateFeedback = text;
            _translateFeedbackUntil = now + (long)(seconds * 1000);
            _translateFeedbackError = error;
            _translatePulseHit = hit;
            _translatePulseAt = now;
            _translatePulseUntil = now + 430;
            _translatePulseError = error;
        }
        _actions.RequestRender?.Invoke();
    }

    public void SetTheme(string mode)
    {
        lock (_lock)
        {
            _theme.SetMode(mode);
            _theme.FallbackToSystemTheme();
            _config.Island.Theme = mode;
            try { _config.Save(); } catch { }
        }
    }

    public void SetPinned(bool pinned)
    {
        lock (_lock)
        {
            _pinned = pinned;
            _config.Island.ExpandMode = pinned ? "always" : "hover";
            try { _config.Save(); } catch { }
            _actions.SetPinned?.Invoke(pinned);
        }
    }

    public void SetPassthrough(bool on)
    {
        lock (_lock) SetPassthroughLocked(on);
        _actions.RequestRender?.Invoke();
    }

    public void TogglePassthrough()
    {
        lock (_lock) SetPassthroughLocked(!_passthrough);
        _actions.RequestRender?.Invoke();
    }

    public void ToggleExpanded()
    {
        lock (_lock)
        {
            _expanded = !_expanded;
            if (_expanded) _leaveSince = 0;
        }
    }

    public void ShowPage(int index)
    {
        lock (_lock)
        {
            _expanded = true;
            _leaveSince = 0;
            SetNavIndexLocked(index);
        }
    }

    private void SetNavIndexLocked(int index, bool animate = true)
    {
        index = Math.Clamp(index, 0, _navIcons.Length - 1);
        if (index == _navIndex)
        {
            _translateTargetMenuOpen = false;
            return;
        }

        bool hasRects = true;
        for (int i = 0; i < _navHits.Length; i++)
        {
            if (_navHits[i].Rect.Width > 1f && _navHits[i].Rect.Height > 1f) continue;
            hasRects = false;
            break;
        }
        bool canAnimate = animate && _expanded && _expand.Value > 0.92f && hasRects;
        if (canAnimate)
        {
            for (int i = 0; i < _navHits.Length; i++)
            {
                _navFromRects[i] = _navHits[i].Rect;
                _navFromLabelAlphas[i] = _navLabelAlphas[i];
            }
            _navFromIndex = _navIndex;
            _navIndex = index;
            BuildNavTargetsLocked(_navTargetRects);
            _navTransitionPending = true;
            _navAnimating = false;
            _navSlide.Snap(0f);
            _navSlide.To(1f);
        }
        else
        {
            _navIndex = index;
            _navTransitionPending = false;
            _navAnimating = false;
            _navSlide.Snap(1f);
        }
        _translateTargetMenuOpen = false;
    }

    public void ReloadConfig(WislandConfig config)
    {
        lock (_lock)
        {
            _config.Reload(config);
            _theme.SetMode(config.Island.Theme);
            _theme.FallbackToSystemTheme();
            _view = string.IsNullOrWhiteSpace(config.Island.CompactView) ? "clock" : config.Island.CompactView;
            if (!config.Island.ShowIdlePet && _view == "pet") _view = "clock";
            _pinned = string.Equals(config.Island.ExpandMode, "always", StringComparison.OrdinalIgnoreCase);
            _passthrough = config.Island.Passthrough;
            _actions.SetPassthrough?.Invoke(_passthrough);
        }
    }

    public bool HitTestShape(float x, float y)
    {
        lock (_lock)
        {
            if (_body.Width < 1f || _body.Height < 1f) return false;
            if (_body.Contains(x, y)) return true;
            if (x >= _body.Left - Fillet && x <= _body.Right + Fillet && y >= 0 && y <= TopShoulder)
                return true;
            return false;
        }
    }

    public void MouseMove(float x, float y)
    {
        lock (_lock)
        {
            _mouseX = x;
            _mouseY = y;
            _hover = true;
            if (_hoverSince == 0) _hoverSince = Environment.TickCount64;
            _leaveSince = 0;

            _hoverNav = -1;
            for (int i = 0; i < _navHits.Length; i++)
                if (_navHits[i].Rect.Contains(x, y)) _hoverNav = i;

            _hoverClipboardRow = -1;
            if (_expanded && _navIndex == 5)
            {
                for (int i = 0; i < _clipState.Count; i++)
                {
                    var r = ClipboardRowRect(i);
                    if (r.Contains(x, y)) { _hoverClipboardRow = i; break; }
                }
            }

            if (_draggingVolume) SetVolumeLocked(x);
            else if (_draggingBrightness) SetBrightnessLocked(x);
        }
    }

    public void MouseLeave()
    {
        lock (_lock)
        {
            _hover = false;
            _hoverSince = 0;
            _leaveSince = Environment.TickCount64;
            _hoverNav = -1;
            _hoverClipboardRow = -1;
        }
    }

    private long _downAt;
    private float _downX, _downY;
    private bool _downLeft;

    public void MouseDown(float x, float y, bool left)
    {
        lock (_lock)
        {
            _downAt = Environment.TickCount64;
            _downX = x;
            _downY = y;
            _downLeft = left;
            if (left && _expanded && _navIndex == 4)
            {
                if (TrackContains(_volumeRect, x, y))
                {
                    _draggingVolume = true;
                    SetVolumeLocked(x, true);
                }
                else if (_brightnessUi >= 0f && TrackContains(_brightnessRect, x, y))
                {
                    _draggingBrightness = true;
                    SetBrightnessLocked(x);
                }
            }
        }
    }

    public void MouseUp(float x, float y, bool left)
    {
        lock (_lock)
        {
            bool wasDragging = _draggingVolume || _draggingBrightness;
            if (_draggingVolume) SetVolumeLocked(x, true);
            else if (_draggingBrightness) SetBrightnessLocked(x);
            _draggingVolume = false;
            _draggingBrightness = false;
            if (!left) return;
            if (wasDragging) return;
            if (Math.Abs(x - _downX) > 6 || Math.Abs(y - _downY) > 6) return;
            ClickLocked(x, y);
        }
    }

    public void MouseCaptureLost()
    {
        lock (_lock)
        {
            _draggingVolume = false;
            _draggingBrightness = false;
        }
    }

    private static bool TrackContains(SKRect track, float x, float y)
        => track.Width > 0f &&
           x >= track.Left - 8f && x <= track.Right + 8f &&
           y >= track.Top - 10f && y <= track.Bottom + 10f;

    private void SetVolumeLocked(float x, bool force = false)
    {
        if (_volumeRect.Width <= 0f) return;
        float value = Math.Clamp((x - _volumeRect.Left) / _volumeRect.Width, 0f, 1f);
        _volumeUi = value;
        long now = Environment.TickCount64;
        _volumeUiAt = now;
        if (force || now - _lastVolumeApplyAt >= 16)
        {
            _lastVolumeApplyAt = now;
            _system.SetVolume(value);
        }
    }

    private void SetBrightnessLocked(float x)
    {
        if (_brightnessRect.Width <= 0f) return;
        float value = Math.Clamp((x - _brightnessRect.Left) / _brightnessRect.Width, 0f, 1f);
        _brightnessUi = value;
        _brightnessUiAt = Environment.TickCount64;
        _system.SetBrightness((int)Math.Round(value * 100f));
    }

    public void RightClick()
    {
        _actions.ShowMenu?.Invoke();
    }

    public void TranslateClipboard()
    {
        string text = "";
        try
        {
            text = System.Windows.Forms.Clipboard.GetText()?.Trim() ?? "";
        }
        catch { }
        if (text.Length == 0)
        {
            ShowActivity("剪贴板里没有文字", "", "\uE8C1", seconds: 2.5);
            return;
        }

        lock (_lock)
        {
            _expanded = true;
            _leaveSince = 0;
            SetNavIndexLocked(6);
        }
        _actions.FillTranslationInput?.Invoke(text);
        SubmitTranslation(text);
        ShowActivity("翻译中…", text[..Math.Min(30, text.Length)], "\uE8C1", seconds: 20);
        _actions.RequestRender?.Invoke();
    }

    public void SubmitTranslation(string text)
    {
        text = (text ?? "").Trim();
        if (text.Length == 0) return;
        lock (_lock)
        {
            _expanded = true;
            _leaveSince = 0;
            SetNavIndexLocked(6);
        }
        _ = _translate.TranslateTextAsync(text);
        _actions.RequestRender?.Invoke();
    }

    public void PasteTranslationClipboard()
    {
        string text = "";
        try { text = System.Windows.Forms.Clipboard.GetText()?.Trim() ?? ""; }
        catch { }
        if (text.Length == 0)
        {
            ShowActivity("剪贴板里没有文字", "", "\uE8C1", seconds: 2.5);
            return;
        }
        _actions.FillTranslationInput?.Invoke(text);
        _actions.FocusTranslationInput?.Invoke();
    }

    private void SetTranslateTargetLocked(string code)
    {
        TranslationLanguage language = TranslationLanguages.Resolve(code);
        _translateTargetMenuOpen = false;
        _config.IndexTranslate.TargetLanguage = language.Code;
        try { _config.Save(); } catch { }
        ShowTranslateFeedback("目标语言：" + language.Label, false, IslandHit.TranslateTarget, 2.4);
        _actions.SubmitTranslationInput?.Invoke();
    }

    public void ClearTranslation()
    {
        _translate.Clear();
        _actions.ClearTranslationInput?.Invoke();
        _actions.FocusTranslationInput?.Invoke();
        _actions.RequestRender?.Invoke();
    }

    private void CopyTranslation()
    {
        string text;
        lock (_lock) text = _translationState.Result;
        if (string.IsNullOrWhiteSpace(text))
        {
            ShowTranslateFeedback("没有可复制的译文", true, IslandHit.TranslateCopy);
            return;
        }
        try
        {
            System.Windows.Forms.Clipboard.SetText(text);
            ShowTranslateFeedback("已复制译文", false, IslandHit.TranslateCopy, 2.6);
        }
        catch
        {
            ShowTranslateFeedback("复制失败", true, IslandHit.TranslateCopy);
        }
    }

    private void SpeakTranslation()
    {
        string text;
        lock (_lock) text = _translationState.Result;
        if (string.IsNullOrWhiteSpace(text))
        {
            ShowTranslateFeedback("还没有可朗读的译文", true, IslandHit.TranslateSpeak);
            return;
        }
        ShowTranslateFeedback("正在合成语音…", false, IslandHit.TranslateSpeak, 15);
        _ = Task.Run(async () =>
        {
            try
            {
                await _translate.SpeakAsync(text);
                ShowTranslateFeedback("朗读完成", false, IslandHit.TranslateSpeak, 3);
            }
            catch (Exception ex)
            {
                string detail = string.IsNullOrWhiteSpace(ex.Message) ? "朗读失败" : ex.Message;
                ShowTranslateFeedback("朗读失败：" + detail, true, IslandHit.TranslateSpeak, 4);
            }
        });
    }

    public void OnShellFlash(IntPtr hwnd) => _notifications.OnShellFlash(hwnd);

    public void OpenConfig() => _actions.EditConfig?.Invoke();

    public void DebugClick(float x, float y)
    {
        MouseMove(x, y);
        MouseDown(x, y, true);
        MouseUp(x, y, true);
    }

    public void LoadDemoData()
    {
        lock (_lock)
        {
            var cover = new SKBitmap(160, 160);
            using (var c = new SKCanvas(cover))
            using (var shader = SKShader.CreateLinearGradient(
                       new SKPoint(0, 0), new SKPoint(160, 160),
                       new[]
                       {
                           new SKColor(72, 92, 220), new SKColor(180, 112, 232),
                           new SKColor(255, 148, 178)
                       }, null, SKShaderTileMode.Clamp))
            using (var paint = new SKPaint { Shader = shader, IsAntialias = true })
            {
                c.DrawRect(new SKRect(0, 0, 160, 160), paint);
                TextUtil.Draw(c, "\uE8D6", 80, 105, 58, SKColors.White.WithAlpha(225),
                    Fonts.Icon, SKTextAlign.Center);
            }
            _mediaCover?.Dispose();
            _mediaCover = cover;
            _mediaState = new MediaSnapshot
            {
                HasSession = true,
                AppId = "demo",
                AppName = "演示",
                Title = "示例歌曲 Sample Song",
                Artist = "wisland",
                Album = "Demo",
                Playing = true,
                PositionSeconds = 85,
                DurationSeconds = 213,
                StampTicks = Environment.TickCount64,
                CanPrevious = true,
                CanNext = true
            };
            var demoLines = new[]
            {
                "沿着光照进来的方向",
                "把整座城市的噪音调成静音",
                "让时间在指尖慢慢发光",
                "这一刻只听见心跳"
            }.Select((text, i) => new LyricLine
            {
                Time = i * 12,
                Text = text,
                Translation = ""
            }).ToList();
            _lyrics = new SongLyrics
            {
                Times = demoLines.Select(x => x.Time).ToList(),
                Lines = demoLines,
                MaxLineWidth = demoLines.Max(x => TextUtil.Measure(x.Text, 13f, Fonts.UiSemi))
            };
            _lyricWidth = Math.Clamp(_lyrics.MaxLineWidth + 170, 360, 760);
            _pendingLyricsKey = "";
            _pendingLyrics = null;

            var now = DateTime.Now;
            _weatherState = new WeatherSnapshot
            {
                Ok = true,
                City = "上海",
                Temperature = 18,
                FeelsLike = 17,
                Code = 1,
                IsDay = now.Hour is >= 7 and < 19,
                Description = "晴间多云",
                Humidity = 62,
                Wind = 12,
                TempMin = 12,
                TempMax = 23,
                Hourly = Enumerable.Range(0, 8).Select(i => new HourlyWeather
                {
                    Time = now.AddHours(i * 3),
                    Temperature = 18 + Math.Sin(i * 0.8) * 3,
                    Code = i % 4 == 0 ? 1 : i % 4 == 1 ? 2 : i % 4 == 2 ? 61 : 3,
                    Precipitation = i % 4 == 2 ? 0.35 : 0,
                    IsDay = true
                }).ToList(),
                Daily = Enumerable.Range(0, 5).Select(i => new DailyWeather
                {
                    Date = now.Date.AddDays(i),
                    Min = 11 + i,
                    Max = 22 + i,
                    Code = i % 3 == 0 ? 1 : i % 3 == 1 ? 2 : 61
                }).ToList()
            };

            _stockState = new[]
            {
                new StockQuote { Code = "sh000001", Name = "上证指数", Price = 3388.12, Percent = 0.72, Change = 24.1, Time = "15:00" },
                new StockQuote { Code = "sz399001", Name = "深证成指", Price = 10821.44, Percent = -0.35, Change = -38.2, Time = "15:00" },
                new StockQuote { Code = "sz399006", Name = "创业板指", Price = 2241.76, Percent = 1.12, Change = 24.7, Time = "15:00" },
                new StockQuote { Code = "hk00700", Name = "腾讯控股", Price = 401.20, Percent = 0.44, Change = 1.8, Time = "16:08" },
                new StockQuote { Code = "usAAPL", Name = "苹果", Price = 227.52, Percent = -0.23, Change = -0.52, Time = "05:00" },
                new StockQuote { Code = "usNVDA", Name = "英伟达", Price = 142.11, Percent = 2.04, Change = 2.84, Time = "05:00" },
                new StockQuote { Code = "usQQQ", Name = "纳指100ETF", Price = 498.31, Percent = 0.60, Change = 2.97, Time = "05:00" }
            };

            _systemState = new SystemSnapshot { Volume = 0.62f, Muted = false, Peak = 0.5f, Brightness = 72 };
            _volumeUi = 0.62f;
            _brightnessUi = 0.72f;
            _clipState = new[]
            {
                new ClipboardEntry { Id = 1, Text = "把 Wisland 的视觉外壳移植到 C# + SkiaSharp，去掉 PySide6 常驻开销。", Time = now.AddMinutes(-2) },
                new ClipboardEntry { Id = 2, Text = "https://github.com/AsamiAkito/wisland", Time = now.AddMinutes(-12) },
                new ClipboardEntry { Id = 3, Text = "今晚 22:00 前提交第一版可运行预览。", Time = now.AddMinutes(-36) },
                new ClipboardEntry { Id = 4, Text = "示例复制文本：液态玻璃 / 悬停展开 / 媒体控制 / 天气 / 股票", Time = now.AddHours(-1) }
            };
            _notificationState = new NotificationSnapshot
            {
                Available = true,
                History = new[]
                {
                    new NotificationItem { Id = 4, Kind = "qq", AppName = "QQ", Sender = "张同学", Preview = "晚上一起开黑吗？", Time = now.AddMinutes(-3) },
                    new NotificationItem { Id = 3, Kind = "wechat", AppName = "微信", Sender = "项目群", Preview = "新的设计稿已经发到群文件", Time = now.AddMinutes(-11) },
                    new NotificationItem { Id = 2, Kind = "mail", AppName = "邮件", Sender = "GitHub", Preview = "你的 Pull Request 已被合并", Time = now.AddMinutes(-26) },
                    new NotificationItem { Id = 1, Kind = "qq", AppName = "QQ", Sender = "产品经理", Preview = "消息页的视觉再对一下", Time = now.AddHours(-1) }
                },
                Counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
                {
                    ["qq"] = 2, ["wechat"] = 1, ["mail"] = 1
                }
            };
            _view = "music";
            _expanded = false;
            _expand.Snap(0);
            _viewChangedAt = Environment.TickCount64;
        }
    }

    public void Wheel(int delta)
    {
        lock (_lock)
        {
            if (!_config.Island.WheelSwitch) return;
            if (_expanded)
            {
                int next = (_navIndex + (delta < 0 ? 1 : _navIcons.Length - 1)) % _navIcons.Length;
                SetNavIndexLocked(next);
                return;
            }
            var views = new[] { "clock", "pet", "music" };
            int i = Array.IndexOf(views, _view);
            if (i < 0) i = 0;
            _view = views[(i + (delta < 0 ? 1 : views.Length - 1)) % views.Length];
            _viewChangedAt = Environment.TickCount64;
        }
    }

    private void ClickLocked(float x, float y)
    {
        long now = Environment.TickCount64;
        bool dbl = now - _lastClick < 360 &&
                   Math.Abs(x - _lastClickX) < 8 && Math.Abs(y - _lastClickY) < 8;
        _lastClick = now;
        if (_translateTargetMenuOpen)
        {
            bool keepOpen = false;
            foreach (var pageHit in _pageHits)
            {
                if (!pageHit.Rect.Contains(x, y)) continue;
                if (pageHit.Hit is IslandHit.TranslateTarget or IslandHit.TranslateTargetOption)
                {
                    keepOpen = true;
                    break;
                }
            }
            if (!keepOpen)
            {
                _translateTargetMenuOpen = false;
                _actions.RequestRender?.Invoke();
            }
        }
        _lastClickX = x;
        _lastClickY = y;

        if (!_expanded)
        {
            if (_compactPlayRect.Contains(x, y))
            {
                _media.TogglePlay();
                return;
            }
            if (dbl)
            {
                _longOff = !_longOff;
                if (_longOff) _expanded = false;
                ShowActivity(_longOff ? "已长关" : "已恢复悬停展开", _longOff ? "双击灵动岛可恢复" : "", "\uE7E8");
                return;
            }
            _expanded = true;
            return;
        }

        for (int i = 0; i < _navHits.Length; i++)
        {
            if (_navHits[i].Rect.Contains(x, y))
            {
                SetNavIndexLocked(i);
                return;
            }
        }

        foreach (var hit in _pageHits)
        {
            if (!hit.Rect.Contains(x, y)) continue;
            switch (hit.Hit)
            {
                case IslandHit.Settings:
                    _actions.ShowMenu?.Invoke();
                    return;
                case IslandHit.CompactPlay:
                    _media.TogglePlay();
                    return;
                case IslandHit.MediaPrevious:
                    _media.Previous();
                    return;
                case IslandHit.MediaPlay:
                    _media.TogglePlay();
                    return;
                case IslandHit.MediaNext:
                    _media.Next();
                    return;
                case IslandHit.MediaProgress:
                    if (_mediaState.DurationSeconds > 0)
                    {
                        double ratio = Math.Clamp((x - hit.Rect.Left) / hit.Rect.Width, 0, 1);
                        _media.Seek(ratio * _mediaState.DurationSeconds);
                    }
                    return;
                case IslandHit.ActionPin:
                    SetPinnedLocked(!_pinned);
                    return;
                case IslandHit.ActionPassthrough:
                    SetPassthroughLocked(!_passthrough);
                    return;
                case IslandHit.ActionMute:
                    _system.ToggleMute();
                    ShowActivity(_system.Snapshot.Muted ? "已静音" : "已取消静音", "", "\uE767");
                    return;
                case IslandHit.ActionLive:
                    _subtitles.Toggle();
                    _expanded = true;
                    _leaveSince = 0;
                    SetNavIndexLocked(7);
                    return;
                case IslandHit.Launcher:
                    Launch(_config.Launcher.ElementAtOrDefault(hit.Index));
                    return;
                case IslandHit.ClipboardRow:
                    if (hit.Index >= 0 && hit.Index < _clipState.Count)
                    {
                        var entry = _clipState[hit.Index];
                        _clipboard.Copy(entry);
                        ShowActivity("已复制到剪贴板", entry.Text, "\uE8C8");
                    }
                    return;
                case IslandHit.MuteTile:
                    _system.ToggleMute();
                    return;
                case IslandHit.WifiTile:
                    OpenSettings("ms-settings:network-wifi");
                    return;
                case IslandHit.BluetoothTile:
                    OpenSettings("ms-settings:bluetooth");
                    return;
                case IslandHit.VolumeTrack:
                    SetVolumeLocked(x, true);
                    return;
                case IslandHit.BrightnessTrack:
                    SetBrightnessLocked(x);
                    return;
                case IslandHit.WeatherAdd:
                    ShowActivity("城市管理请编辑 config.json", "weather.city / weather.lat / weather.lon", "\uE710");
                    return;
                case IslandHit.MessageQq:
                    OpenNotification("qq");
                    return;
                case IslandHit.MessageWechat:
                    OpenNotification("wechat");
                    return;
                case IslandHit.MessageMail:
                    OpenNotification("mail");
                    return;
                case IslandHit.MessageClear:
                    _notifications.ClearAll();
                    ShowActivity("消息已清空", "", "\uE74D");
                    return;
                case IslandHit.NotificationRow:
                    if (hit.Index >= 0 && hit.Index < _notificationState.History.Count)
                        OpenNotification(_notificationState.History[hit.Index].Kind);
                    return;
                case IslandHit.TranslateClipboard:
                    TranslateClipboard();
                    return;
                case IslandHit.TranslateTarget:
                    _translateTargetMenuOpen = !_translateTargetMenuOpen;
                    _actions.RequestRender?.Invoke();
                    return;
                case IslandHit.TranslateTargetOption:
                    if (hit.Index >= 0 && hit.Index < TranslationLanguages.All.Count)
                        SetTranslateTargetLocked(TranslationLanguages.All[hit.Index].Code);
                    return;
                case IslandHit.TranslateInput:
                    _actions.FocusTranslationInput?.Invoke();
                    return;
                case IslandHit.TranslateSubmit:
                    _actions.SubmitTranslationInput?.Invoke();
                    return;
                case IslandHit.TranslatePaste:
                    PasteTranslationClipboard();
                    return;
                case IslandHit.TranslateClear:
                    ClearTranslation();
                    return;
                case IslandHit.TranslateCopy:
                    CopyTranslation();
                    return;
                case IslandHit.TranslateSpeak:
                    SpeakTranslation();
                    return;
                case IslandHit.SubtitleToggle:
                    _subtitles.Toggle();
                    return;
                case IslandHit.SubtitleClear:
                    _subtitles.Clear();
                    return;
            }
        }
    }

    private void OpenNotification(string kind)
    {
        bool ok = _notifications.Open(kind);
        string name = kind switch { "qq" => "QQ", "wechat" => "微信", "mail" => "邮件", _ => "通知应用" };
        ShowActivity(ok ? $"已切换到{name}" : $"未找到{name}",
            ok ? "" : "请先启动对应应用，或在 config.json 的 notify.open 里填写路径",
            kind == "qq" ? "\uE8BD" : kind == "wechat" ? "\uE8F2" : "\uE715",
            seconds: ok ? 2.0 : 3.6);
    }

    private void SetPinnedLocked(bool pinned)
    {
        _pinned = pinned;
        _config.Island.ExpandMode = pinned ? "always" : "hover";
        try { _config.Save(); } catch { }
        _actions.SetPinned?.Invoke(pinned);
    }

    private void SetPassthroughLocked(bool on)
    {
        _passthrough = on;
        _config.Island.Passthrough = on;
        try { _config.Save(); } catch { }
        _actions.SetPassthrough?.Invoke(on);
        if (!on) ShowActivity("已关闭鼠标穿透", "现在可以操作灵动岛", "\uE8B0");
    }

    private static void Launch(LauncherItem? item)
    {
        if (item == null || string.IsNullOrWhiteSpace(item.Path)) return;
        try
        {
            var psi = new ProcessStartInfo(item.Path) { UseShellExecute = true };
            if (!string.IsNullOrWhiteSpace(item.Args)) psi.Arguments = item.Args;
            Process.Start(psi);
        }
        catch { }
    }

    private static void OpenSettings(string uri)
    {
        try { Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true }); }
        catch { }
    }

    public void Tick(float dt, float maxSpringDt)
    {
        lock (_lock)
        {
            long now = Environment.TickCount64;
            float springDt = Math.Min(dt, maxSpringDt);

            if (_mediaStoppedAt > 0 && now - _mediaStoppedAt > 8000 && _view == "music" &&
                _previousView is "clock" or "pet")
            {
                _view = !_config.Island.ShowIdlePet && _previousView == "pet" ? "clock" : _previousView;
                _viewChangedAt = now;
                _mediaStoppedAt = 0;
            }

            if (_config.Island.AutoCycleSeconds > 0 && !_expanded &&
                !(_mediaState.HasSession && _mediaState.Playing) &&
                (_view is "clock" or "pet") &&
                now - _viewChangedAt > _config.Island.AutoCycleSeconds * 1000L)
            {
                _view = _view == "clock" && _config.Island.ShowIdlePet ? "pet" : "clock";
                _viewChangedAt = now;
            }

            if (_longOff)
            {
                if (_expanded && !_pinned) _expanded = false;
            }
            else if (_config.Island.ExpandMode.Equals("always", StringComparison.OrdinalIgnoreCase))
            {
                _expanded = true;
            }
            else if (_config.Island.ExpandMode.Equals("never", StringComparison.OrdinalIgnoreCase))
            {
                if (!_pinned) _expanded = false;
            }
            else
            {
                if (!_expanded && _hover && now - _hoverSince >= _config.Island.HoverExpandMs)
                    _expanded = true;
                if (_expanded && !_pinned && !_hover && !_translateInputHovered &&
                    !_translateInputActive && now >= _translateInputHoldUntil &&
                    _leaveSince > 0 &&
                    now - _leaveSince >= _config.Island.CollapseDelayMs)
                    _expanded = false;
            }
            if (!_expanded) _translateTargetMenuOpen = false;

            _expand.To(_expanded ? 1f : 0f);
            _expand.Step(springDt, 260f, 30f);

            string mode = CompactMode(now);
            var (cw, ch) = CompactSize(mode);
            _compactW.To(cw);
            _compactH.To(ch);
            _compactW.Step(springDt, 260f, 30f);
            _compactH.Step(springDt, 260f, 30f);

            int pageHeight = PageHeight(_navIndex);
            _pageHeight.To(pageHeight);
            _pageHeight.Step(springDt, 260f, 30f);

            if (_navTransitionPending)
            {
                _navAnimating = true;
                _navTransitionPending = false;
            }
            _navSlide.Step(springDt, 300f, 28f);
            if (_navAnimating && _navSlide.Rest)
            {
                _navAnimating = false;
                _navSlide.Snap(1f);
            }

            float e = Ease.InOut(Math.Clamp(_expand.Value, 0f, 1f));
            float w = Lerp(_compactW.Value, ExpW, e);
            float h = Lerp(_compactH.Value, Pad * 2 + NavH + PageGap + _pageHeight.Value, e);
            w = Math.Max(140f, w);
            h = Math.Max(30f, h);
            _body = new SKRect((WinW - w) / 2f, 2f, (WinW + w) / 2f, 2f + h);
            var shape = new SKRect(_body.Left, 0f, _body.Right, _body.Bottom);
            Shapes.TopAttachedInto(_path, shape, Fillet,
                Math.Min(30f, _body.Height / 2f), topOverscan: 2f, shoulderHeight: TopShoulder);

            float mx = (_mouseX - _body.MidX) / Math.Max(1f, _body.Width / 2f);
            float my = (_mouseY - _body.MidY) / Math.Max(1f, _body.Height / 2f);
            _pet.Update(dt, mx, my, _hover && _body.Contains(_mouseX, _mouseY));

            _volumeGlow.To(_draggingVolume ? 1f : 0f);
            _volumeGlow.Step(springDt, 300f, 34f);
            _peak = _systemState.Peak;

            if (_backdrop != null) _theme.FeedLuminance(_backdrop.Luminance);
            UpdateLayoutLocked(e);
        }
    }

    private string CompactMode(long now)
    {
        if (_activityUntil > now) return "activity";
        if (SubtitleVisibleLocked(now)) return "subtitle";
        if (_mediaState.HasSession && !string.IsNullOrWhiteSpace(_mediaState.Title) &&
            (_mediaState.Playing || _view == "music"))
            return "media";
        return _view == "pet" ? "pet" : "clock";
    }

    private bool SubtitleVisibleLocked(long now)
    {
        if (!_config.Live.ShowInCompact) return false;
        if (string.IsNullOrWhiteSpace(_subtitleState.Source) &&
            string.IsNullOrWhiteSpace(_subtitleState.Translation))
            return false;
        return _subtitleState.Running || _subtitleState.Starting || now <= _subtitleUntil;
    }

    private (float W, float H) CompactSize(string mode)
    {
        if (mode == "activity")
        {
            float tw = TextUtil.Measure(_activityTitle, 13f, Fonts.UiSemi);
            float sw = TextUtil.Measure(_activitySub, 12f, Fonts.Ui);
            return (Math.Clamp(74 + tw + sw, 220, 460), 40);
        }
        if (mode == "media")
        {
            int badgeW = _notificationState.TotalCount > 0 ? 12 : 0;
            if (_lyrics != null && _lyricWidth > 0)
                return (Math.Clamp(_lyricWidth, 340, 760) + badgeW, 36);
            string text = string.IsNullOrWhiteSpace(_mediaState.Title) ? "未在播放" :
                (_mediaState.Artist.Length > 0 ? $"{_mediaState.Title}  ·  {_mediaState.Artist}" : _mediaState.Title);
            float tw = TextUtil.Measure(text, 13f, Fonts.UiSemi);
            return (Math.Clamp(tw + 160, 330, 620) + badgeW, 36);
        }
        if (mode == "subtitle")
            return (640 + (_notificationState.TotalCount > 0 ? 12 : 0), 56);
        if (mode == "pet") return (150 + (_notificationState.TotalCount > 0 ? 12 : 0), 34);
        int badge = _notificationState.TotalCount > 0 ? 12 : 0;
        float w = 150 + (_weatherState.Ok ? 70 : 0) + badge;
        return (w, 34);
    }

    private int PageHeight(int page)
    {
        if (page == 6 && _translateTargetMenuOpen) return 416;
        return page switch
        {
            0 => 252,
            1 => 300,
            2 => 300,
            3 => 338,
            4 => 300,
            5 => 300,
            6 => 356,
            7 => 330,
            _ => 260
        };
    }

    private void UpdateLayoutLocked(float expand)
    {
        for (int i = 0; i < _navHits.Length; i++)
        {
            _navHits[i].Rect = default;
            _navHits[i].Hit = IslandHit.None;
        }
        _pageHits.Clear();
        _compactPlayRect = default;
        _mediaProgressRect = default;
        _volumeRect = default;
        _brightnessRect = default;
        if (_body.Width < 1f) return;

        if (expand < 0.05f)
        {
            _navTransitionPending = false;
            _navAnimating = false;
            _navSlide.Snap(1f);
            _navPillRect = default;
            Array.Clear(_navLabelAlphas);
            var crash = _body;
            _compactPlayRect = new SKRect(crash.Right - 38, crash.MidY - 14, crash.Right - 10, crash.MidY + 14);
            return;
        }

        float contentL = _body.Left + Pad;
        float contentR = _body.Right - Pad;
        float navY = _body.Top + Pad;
        float contentW = contentR - contentL;

        BuildNavTargetsLocked(_navTargetRects);
        if (_navTransitionPending)
        {
            _navAnimating = true;
            _navTransitionPending = false;
        }
        if (_navAnimating)
        {
            float slide = _navSlide.Value;
            float fade = Math.Clamp(slide, 0f, 1f);
            float outgoing = 1f - SmoothStep(0f, 0.32f, fade);
            float incoming = SmoothStep(0.78f, 1f, fade);
            for (int i = 0; i < _navHits.Length; i++)
            {
                _navHits[i].Rect = LerpRect(_navFromRects[i], _navTargetRects[i], slide);
                _navHits[i].Hit = (IslandHit)((int)IslandHit.NavHome + i);
                _navHits[i].Label = _navLabels[i];
                float previous = _navFromLabelAlphas[i];
                _navLabelAlphas[i] = i == _navIndex
                    ? Math.Max(previous * outgoing, incoming)
                    : previous * outgoing;
            }
            _navPillRect = LerpRect(_navFromRects[_navFromIndex], _navTargetRects[_navIndex], slide);
        }
        else
        {
            for (int i = 0; i < _navHits.Length; i++)
            {
                _navHits[i].Rect = _navTargetRects[i];
                _navHits[i].Hit = (IslandHit)((int)IslandHit.NavHome + i);
                _navHits[i].Label = _navLabels[i];
                _navLabelAlphas[i] = i == _navIndex ? 1f : 0f;
            }
            _navPillRect = _navTargetRects[_navIndex];
        }
        _pageHits.Add((IslandHit.Settings,
            new SKRect(contentR - NavSlot, navY + 2, contentR, navY + NavH - 2), 0));

        switch (_navIndex)
        {
            case 0: BuildHomeHits(contentL, contentR, navY + NavH + PageGap); break;
            case 1: BuildMessageHits(contentL, contentR, navY + NavH + PageGap); break;
            case 2: break;
            case 3:
                _pageHits.Add((IslandHit.WeatherAdd,
                    new SKRect(contentR - 34, navY + NavH + PageGap, contentR, navY + NavH + PageGap + 30), 0));
                break;
            case 4: BuildControlHits(contentL, contentR, navY + NavH + PageGap); break;
            case 5: BuildClipboardHits(contentL, contentR, navY + NavH + PageGap); break;
            case 6: break;
            case 7: break;
        }
    }

    private void BuildNavTargetsLocked(SKRect[] target)
    {
        float contentL = _body.Left + Pad;
        float contentR = _body.Right - Pad;
        float navY = _body.Top + Pad;

        // 主页标签对准左侧播放卡中心，最后一个标签与右侧对称，整组按比例铺开。
        float firstCenter = contentL + 106f;
        float lastCenter = contentR - 112f;
        float[] widths = new float[_navIcons.Length];
        for (int i = 0; i < widths.Length; i++)
            widths[i] = i == _navIndex
                ? NavSlot + NavLabelGap + TextUtil.Measure(_navLabels[i], 12.5f, Fonts.UiSemi) + NavLabelPad
                : NavSlot;
        float sum = widths.Sum();
        float gap = Math.Max(10f, (lastCenter - firstCenter - sum) / (_navIcons.Length - 1));
        float x = firstCenter - widths[0] / 2f;
        for (int i = 0; i < widths.Length; i++)
        {
            target[i] = new SKRect(x, navY + 2, x + widths[i], navY + NavH - 2);
            x += widths[i] + gap;
        }
    }

    private static float Lerp(float a, float b, float t) => a + (b - a) * t;

    private static float SmoothStep(float edge0, float edge1, float value)
    {
        float t = Math.Clamp((value - edge0) / (edge1 - edge0), 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    private static SKRect LerpRect(SKRect a, SKRect b, float t)
        => new(Lerp(a.Left, b.Left, t), Lerp(a.Top, b.Top, t),
            Lerp(a.Right, b.Right, t), Lerp(a.Bottom, b.Bottom, t));

    private static SKColor LerpColor(SKColor a, SKColor b, float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        return new SKColor(
            (byte)Math.Round(a.Red + (b.Red - a.Red) * t),
            (byte)Math.Round(a.Green + (b.Green - a.Green) * t),
            (byte)Math.Round(a.Blue + (b.Blue - a.Blue) * t),
            (byte)Math.Round(a.Alpha + (b.Alpha - a.Alpha) * t));
    }
}
