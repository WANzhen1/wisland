using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using WislandSharp.Core;

namespace WislandSharp.Services;

public sealed class LyricLine
{
    public double Time { get; init; }
    public string Text { get; init; } = "";
    public string Translation { get; init; } = "";
}

public sealed class SongLyrics
{
    public IReadOnlyList<double> Times { get; init; } = Array.Empty<double>();
    public IReadOnlyList<LyricLine> Lines { get; init; } = Array.Empty<LyricLine>();
    public float MaxLineWidth { get; init; }

    public LyricLine? At(double position)
    {
        if (Lines.Count == 0) return null;
        int lo = 0, hi = Times.Count - 1, found = -1;
        double t = position + 0.15;
        while (lo <= hi)
        {
            int mid = (lo + hi) / 2;
            if (Times[mid] <= t) { found = mid; lo = mid + 1; }
            else hi = mid - 1;
        }
        return found >= 0 ? Lines[found] : null;
    }
}

/// <summary>
/// 歌词服务：优先网易云公开接口（按歌名、歌手、时长精确匹配，取 LRC 与翻译），
/// 未收录时回退 LRCLIB；网络失败按冷却时间重试，避免把临时断网当成无歌词。
/// 全部在后台线程完成，界面只读缓存。
/// </summary>
public sealed class LyricsService : IDisposable
{
    private const string Api = "https://music.163.com/api";
    private const string LrclibApi = "https://lrclib.net/api";
    private const double RetryDelaySeconds = 15.0;
    private const int MaxTries = 3;
    private static readonly Regex Stamp = new(@"\[(\d{1,3}):(\d{1,2})(?:[.:](\d{1,3}))?\]", RegexOptions.Compiled);
    private static readonly Regex Credit = new(@"^\s*[^\s:：]{1,12}\s*[:：]", RegexOptions.Compiled);
    private static readonly Regex Bracket = new(@"\s*[\(（\[【].*?[\)）\]】]\s*", RegexOptions.Compiled);
    private static readonly Regex Whitespace = new(@"\s+", RegexOptions.Compiled);

    private readonly WislandConfig _config;
    private readonly HttpClient _http;
    private readonly HttpClient _lrclib;
    private readonly MediaService _media;
    private readonly Dictionary<string, SongLyrics?> _cache = new();
    private readonly HashSet<string> _pending = new();
    private readonly Dictionary<string, int> _tries = new();
    private readonly Dictionary<string, long> _retryAt = new();
    private readonly object _lock = new();
    private string _lastKey = "";
    private bool _disposed;

    public event Action<string, SongLyrics?>? Changed;

    public LyricsService(WislandConfig config, MediaService media)
    {
        _config = config;
        _media = media;
        _http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        _http.DefaultRequestHeaders.Referrer = new Uri("https://music.163.com/");
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64)");
        _lrclib = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        _lrclib.DefaultRequestHeaders.Referrer = new Uri("https://lrclib.net/");
        _lrclib.DefaultRequestHeaders.UserAgent.ParseAdd("WislandSharp (https://github.com/WANzhen1/wisland)");
        _media.Changed += OnMediaChanged;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _media.Changed -= OnMediaChanged;
        _http.Dispose();
        _lrclib.Dispose();
    }

    private void OnMediaChanged(MediaSnapshot state)
    {
        if (_disposed || !_config.Media.Lyrics) return;
        if (string.IsNullOrWhiteSpace(state.Title) || !state.HasSession)
        {
            _lastKey = "";
            return;
        }
        if (state.DurationSeconds < 30 || state.DurationSeconds > 15 * 60)
        {
            _lastKey = "";
            return;
        }

        string key = BuildKey(state);
        if (key == _lastKey)
        {
            lock (_lock) TryStartFetchLocked(key, state);
            return;
        }
        _lastKey = key;

        bool cacheHit = false;
        SongLyrics? cached = null;
        lock (_lock)
        {
            if (_cache.TryGetValue(key, out cached)) cacheHit = true;
            else TryStartFetchLocked(key, state);
        }
        if (cacheHit) Notify(key, cached);
    }

    private void TryStartFetchLocked(string key, MediaSnapshot state)
    {
        if (_disposed || _pending.Contains(key) || _cache.ContainsKey(key)) return;
        if (_tries.GetValueOrDefault(key) >= MaxTries) return;
        if (Environment.TickCount64 < _retryAt.GetValueOrDefault(key)) return;
        _pending.Add(key);
        _ = Task.Run(() => FetchAndStoreAsync(key, state));
    }

    private async Task FetchAndStoreAsync(string key, MediaSnapshot state)
    {
        SongLyrics? result = null;
        bool failed = false;
        try
        {
            result = await FetchAsync(state).ConfigureAwait(false);
        }
        catch
        {
            failed = true;
        }

        bool notify = false;
        bool retry = false;
        int delayMs = 0;
        lock (_lock)
        {
            if (_disposed)
            {
                _pending.Remove(key);
                return;
            }
            _pending.Remove(key);
            if (failed)
            {
                int tries = _tries.GetValueOrDefault(key) + 1;
                if (tries >= MaxTries)
                {
                    _tries.Remove(key);
                    _retryAt.Remove(key);
                    _cache[key] = null;
                    TrimCacheLocked();
                    notify = true;
                }
                else
                {
                    _tries[key] = tries;
                    delayMs = (int)(RetryDelaySeconds * tries * 1000);
                    _retryAt[key] = Environment.TickCount64 + delayMs;
                    retry = true;
                }
            }
            else
            {
                _tries.Remove(key);
                _retryAt.Remove(key);
                _cache[key] = result;
                TrimCacheLocked();
                notify = true;
            }
        }

        if (notify) Notify(key, result);
        if (retry && _lastKey == key)
            _ = Task.Run(() => RetryAfterAsync(key, state, delayMs));
    }

    private async Task RetryAfterAsync(string key, MediaSnapshot state, int delayMs)
    {
        await Task.Delay(delayMs).ConfigureAwait(false);
        bool start = false;
        while (!_disposed && !start)
        {
            long remaining;
            lock (_lock)
            {
                if (_disposed || key != _lastKey || _pending.Contains(key) ||
                    _cache.ContainsKey(key) || _tries.GetValueOrDefault(key) >= MaxTries)
                    return;
                remaining = _retryAt.GetValueOrDefault(key) - Environment.TickCount64;
                if (remaining <= 0)
                {
                    _pending.Add(key);
                    start = true;
                    break;
                }
            }
            await Task.Delay((int)Math.Clamp(remaining, 20, 1000)).ConfigureAwait(false);
        }
        if (start) await FetchAndStoreAsync(key, state).ConfigureAwait(false);
    }

    private void TrimCacheLocked()
    {
        if (_cache.Count > 80)
            _cache.Remove(_cache.Keys.First());
    }

    private void Notify(string key, SongLyrics? lyrics)
    {
        try { Changed?.Invoke(key, lyrics); } catch { }
    }

    private async Task<SongLyrics?> FetchAsync(MediaSnapshot media)
    {
        SongLyrics? lyrics = null;
        try
        {
            lyrics = await FetchNeteaseAsync(media).ConfigureAwait(false);
        }
        catch
        {
        }
        return lyrics ?? await FetchLrclibAsync(media).ConfigureAwait(false);
    }

    private async Task<SongLyrics?> FetchNeteaseAsync(MediaSnapshot media)
    {
        string id = await SearchAsync(media);
        if (string.IsNullOrWhiteSpace(id)) return null;
        string url = $"{Api}/song/lyric?id={id}&lv=1&tv=-1";
        using JsonDocument doc = JsonDocument.Parse(await _http.GetStringAsync(url).ConfigureAwait(false));
        if (doc.RootElement.TryGetProperty("nolyric", out var nolyric) && nolyric.ValueKind == JsonValueKind.True)
            return null;
        if (doc.RootElement.TryGetProperty("uncollected", out var uncollected) && uncollected.ValueKind == JsonValueKind.True)
            return null;

        string lrc = doc.RootElement.TryGetProperty("lrc", out var l) &&
                     l.TryGetProperty("lyric", out var lt) ? lt.GetString() ?? "" : "";
        string trans = doc.RootElement.TryGetProperty("tlyric", out var tl) &&
                       tl.TryGetProperty("lyric", out var tlt) ? tlt.GetString() ?? "" : "";
        var lines = ParseLrc(lrc);
        if (lines.Count == 0) return null;
        var transMap = ParseLrc(trans).GroupBy(x => Math.Round(x.Time, 1)).ToDictionary(g => g.Key, g => g.First().Text);
        return BuildLyrics(lines, transMap);
    }

    private async Task<SongLyrics?> FetchLrclibAsync(MediaSnapshot media)
    {
        string artist = media.Artist ?? "";
        if (string.IsNullOrWhiteSpace(artist) ||
            media.DurationSeconds < 30 || media.DurationSeconds > 15 * 60)
            return null;

        string url = $"{LrclibApi}/search?track_name={Uri.EscapeDataString(media.Title ?? "")}" +
                     $"&artist_name={Uri.EscapeDataString(artist)}";
        using JsonDocument doc = JsonDocument.Parse(
            await _lrclib.GetStringAsync(url).ConfigureAwait(false));
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return null;

        string title = NormalizeName(media.Title);
        string normalizedArtist = NormalizeName(artist);
        string album = NormalizeName(media.Album);
        var matches = new List<(int AlbumRank, double Delta, string Synced)>();
        foreach (JsonElement record in doc.RootElement.EnumerateArray())
        {
            string trackName = record.TryGetProperty("trackName", out var tn) && tn.ValueKind == JsonValueKind.String
                ? tn.GetString() ?? "" : "";
            string artistName = record.TryGetProperty("artistName", out var an) && an.ValueKind == JsonValueKind.String
                ? an.GetString() ?? "" : "";
            if (NormalizeName(trackName) != title || NormalizeName(artistName) != normalizedArtist)
                continue;

            double duration = record.TryGetProperty("duration", out var de) &&
                              de.ValueKind == JsonValueKind.Number ? de.GetDouble() : 0;
            double delta = Math.Abs(duration - media.DurationSeconds);
            if (delta > 8) continue;

            string synced = record.TryGetProperty("syncedLyrics", out var sl) &&
                            sl.ValueKind == JsonValueKind.String ? sl.GetString() ?? "" : "";
            if (string.IsNullOrWhiteSpace(synced)) continue;
            string albumName = record.TryGetProperty("albumName", out var al) &&
                               al.ValueKind == JsonValueKind.String ? al.GetString() ?? "" : "";
            matches.Add((NormalizeName(albumName) == album ? 0 : 1, delta, synced));
        }

        foreach (var match in matches.OrderBy(x => x.AlbumRank).ThenBy(x => x.Delta))
        {
            var lines = ParseLrc(match.Synced);
            if (lines.Count > 0) return BuildLyrics(lines, null);
        }
        return null;
    }

    private static SongLyrics? BuildLyrics(List<(double Time, string Text)> lines,
        IReadOnlyDictionary<double, string>? transMap)
    {
        if (lines.Count == 0) return null;
        var output = lines.Select(x => new LyricLine
        {
            Time = x.Time,
            Text = x.Text,
            Translation = transMap != null &&
                          transMap.TryGetValue(Math.Round(x.Time, 1), out string? tr) ? tr : ""
        }).ToList();
        float maxW = output.Count == 0 ? 0 : output.Max(x => TextUtilMeasure(x.Text));
        return new SongLyrics
        {
            Times = output.Select(x => x.Time).ToList(),
            Lines = output,
            MaxLineWidth = maxW
        };
    }

    private static float TextUtilMeasure(string text)
    {
        using var paint = new SkiaSharp.SKPaint
        {
            Typeface = SkiaSharp.SKTypeface.FromFamilyName("Microsoft YaHei UI")
                ?? SkiaSharp.SKTypeface.Default,
            TextSize = 13f,
            IsAntialias = true
        };
        return paint.MeasureText(text ?? "");
    }

    private async Task<string> SearchAsync(MediaSnapshot media)
    {
        if (media.DurationSeconds < 30 || media.DurationSeconds > 15 * 60) return "";
        string title = Bracket.Replace(media.Title, " ").Trim();
        if (string.IsNullOrWhiteSpace(title)) title = media.Title;
        string query = $"{title} {media.Artist}".Trim();
        string url = $"{Api}/search/get/web?s={Uri.EscapeDataString(query)}&type=1&limit=8";
        using JsonDocument doc = JsonDocument.Parse(await _http.GetStringAsync(url).ConfigureAwait(false));
        if (!doc.RootElement.TryGetProperty("result", out var result) ||
            !result.TryGetProperty("songs", out var songs) ||
            songs.ValueKind != JsonValueKind.Array)
            return "";

        string normalizedTitle = NormalizeName(title);
        string normalizedOriginal = NormalizeName(media.Title);
        string bestId = "";
        double bestDiff = double.MaxValue;
        foreach (JsonElement song in songs.EnumerateArray())
        {
            string name = song.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
            string normalizedName = NormalizeName(name);
            if (normalizedName != normalizedOriginal && normalizedName != normalizedTitle)
                continue;
            double duration = song.TryGetProperty("duration", out var d) ? d.GetDouble() / 1000.0 : 0;
            double diff = Math.Abs(duration - media.DurationSeconds);
            if (diff > 8 || diff >= bestDiff) continue;
            bestDiff = diff;
            bestId = song.TryGetProperty("id", out var id) ? id.ToString() : "";
        }
        return bestId;
    }

    private static string BuildKey(MediaSnapshot media)
        => $"q:{NormalizeName(media.Title)}|{NormalizeName(media.Artist)}|" +
           $"{NormalizeName(media.Album)}|{Math.Round(media.DurationSeconds):0}";

    private static string NormalizeName(string? value)
    {
        string text = (value ?? "").Normalize(NormalizationForm.FormKC).ToLowerInvariant();
        return Whitespace.Replace(text, " ").Trim();
    }

    private static List<(double Time, string Text)> ParseLrc(string lrc)
    {
        var output = new List<(double, string)>();
        foreach (string raw in (lrc ?? "").Split('\n'))
        {
            var stamps = Stamp.Matches(raw);
            if (stamps.Count == 0) continue;
            string body = raw[(stamps[^1].Index + stamps[^1].Length)..].Trim();
            foreach (Match m in stamps)
            {
                int min = int.Parse(m.Groups[1].Value);
                int sec = int.Parse(m.Groups[2].Value);
                string frac = m.Groups[3].Success ? m.Groups[3].Value : "0";
                double t = min * 60 + sec + int.Parse(frac) / Math.Pow(10, frac.Length);
                output.Add((t, body));
            }
        }
        output.Sort((a, b) => a.Item1.CompareTo(b.Item1));
        int i = 0;
        while (i < output.Count &&
               (string.IsNullOrWhiteSpace(output[i].Item2) ||
                (output[i].Item1 < 40 && Credit.IsMatch(output[i].Item2))))
            i++;
        return output.Skip(i).ToList();
    }
}
