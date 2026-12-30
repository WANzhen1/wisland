using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using WislandSharp.Core;

namespace WislandSharp.Services;

public sealed class WeatherService : IDisposable
{
    private readonly WislandConfig _config;
    private readonly HttpClient _http = new(new SocketsHttpHandler
    {
        PooledConnectionLifetime = TimeSpan.FromMinutes(2),
        ConnectTimeout = TimeSpan.FromSeconds(8)
    })
    {
        Timeout = TimeSpan.FromSeconds(15)
    };
    private readonly CancellationTokenSource _cts = new();
    private readonly AutoResetEvent _wake = new(false);
    private readonly Thread _thread;
    private bool _coordsResolved;
    private double _lat;
    private double _lon;
    private string _city;

    public event Action<WeatherSnapshot>? Changed;
    public WeatherSnapshot Snapshot { get; private set; } = new();

    private static readonly Dictionary<int, string> Descriptions = new()
    {
        [0] = "晴", [1] = "晴间多云", [2] = "多云", [3] = "阴",
        [45] = "雾", [48] = "雾凇", [51] = "小毛毛雨", [53] = "毛毛雨", [55] = "大毛毛雨",
        [56] = "冻毛毛雨", [57] = "冻毛毛雨", [61] = "小雨", [63] = "中雨", [65] = "大雨",
        [66] = "冻雨", [67] = "冻雨", [71] = "小雪", [73] = "中雪", [75] = "大雪",
        [77] = "雪粒", [80] = "阵雨", [81] = "阵雨", [82] = "强阵雨",
        [85] = "阵雪", [86] = "强阵雪", [95] = "雷暴", [96] = "雷暴伴冰雹", [99] = "雷暴伴冰雹"
    };

    public WeatherService(WislandConfig config)
    {
        _config = config;
        _city = string.IsNullOrWhiteSpace(config.Weather.City) ? "上海" : config.Weather.City;
        _lat = config.Weather.Latitude ?? double.NaN;
        _lon = config.Weather.Longitude ?? double.NaN;
        _coordsResolved = config.Weather.Latitude.HasValue && config.Weather.Longitude.HasValue;
        _thread = new Thread(Run) { IsBackground = true, Name = "Wisland weather" };
    }

    public void Start() => _thread.Start();

    public void ReloadConfig()
    {
        _city = string.IsNullOrWhiteSpace(_config.Weather.City) ? "上海" : _config.Weather.City;
        _lat = _config.Weather.Latitude ?? double.NaN;
        _lon = _config.Weather.Longitude ?? double.NaN;
        _coordsResolved = _config.Weather.Latitude.HasValue && _config.Weather.Longitude.HasValue;
        _wake.Set();
    }

    public void Dispose()
    {
        _cts.Cancel();
        _wake.Set();
        _http.Dispose();
        try { _thread.Join(800); } catch { }
        _wake.Dispose();
        _cts.Dispose();
    }

    private void Run()
    {
        while (!_cts.IsCancellationRequested)
        {
            bool failed = false;
            try
            {
                var next = FetchAsync().GetAwaiter().GetResult();
                Snapshot = next;
                Changed?.Invoke(next);
            }
            catch (Exception ex) when (!_cts.IsCancellationRequested)
            {
                failed = true;
                var failedSnapshot = new WeatherSnapshot
                {
                    Ok = false,
                    Error = FriendlyWeatherError(ex),
                    City = _city,
                    Temperature = double.NaN,
                    Description = "天气获取失败"
                };
                Snapshot = failedSnapshot;
                Changed?.Invoke(failedSnapshot);
            }

            int minutes = Math.Clamp(_config.Weather.IntervalMinutes, 1, 180);
            int delayMs = failed ? 15_000 : minutes * 60_000;
            _wake.WaitOne(delayMs);
        }
    }

    private async Task<WeatherSnapshot> FetchAsync()
    {
        if (!_coordsResolved)
            await GeocodeAsync();

        string lat = _lat.ToString("F4", CultureInfo.InvariantCulture);
        string lon = _lon.ToString("F4", CultureInfo.InvariantCulture);
        string url = "https://api.open-meteo.com/v1/forecast" +
                     $"?latitude={lat}&longitude={lon}" +
                     "&current=temperature_2m,relative_humidity_2m,apparent_temperature,is_day,weather_code,wind_speed_10m" +
                     "&hourly=temperature_2m,weather_code,precipitation_probability,is_day" +
                     "&daily=weather_code,temperature_2m_max,temperature_2m_min" +
                     "&timezone=auto&forecast_days=5";

        using JsonDocument doc = JsonDocument.Parse(await GetStringAsync(url));
        JsonElement root = doc.RootElement;
        JsonElement cur = root.GetProperty("current");
        JsonElement daily = root.GetProperty("daily");
        JsonElement hourly = root.GetProperty("hourly");

        int code = cur.GetProperty("weather_code").GetInt32();
        bool isDay = cur.GetProperty("is_day").GetInt32() != 0;
        double temp = cur.GetProperty("temperature_2m").GetDouble();
        double feels = cur.GetProperty("apparent_temperature").GetDouble();
        double hum = cur.GetProperty("relative_humidity_2m").GetDouble();
        double wind = cur.GetProperty("wind_speed_10m").GetDouble();

        var times = hourly.GetProperty("time").EnumerateArray().Select(x => x.GetString() ?? "").ToList();
        var temps = hourly.GetProperty("temperature_2m").EnumerateArray().Select(x => x.GetDouble()).ToList();
        var codes = hourly.GetProperty("weather_code").EnumerateArray().Select(x => x.GetInt32()).ToList();
        var pops = hourly.GetProperty("precipitation_probability").EnumerateArray()
            .Select(x => x.ValueKind == JsonValueKind.Null ? 0 : x.GetDouble()).ToList();
        var days = hourly.GetProperty("is_day").EnumerateArray().Select(x => x.GetInt32() != 0).ToList();

        int start = 0;
        for (int i = 0; i < times.Count; i++)
        {
            if (DateTime.TryParse(times[i], CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt) &&
                dt >= DateTime.Now.AddMinutes(-30))
            {
                start = i;
                break;
            }
        }

        var hourlyOut = new List<HourlyWeather>();
        for (int i = start; i < times.Count && hourlyOut.Count < 8; i += 3)
        {
            DateTime.TryParse(times[i], CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt);
            hourlyOut.Add(new HourlyWeather
            {
                Time = dt,
                Temperature = i < temps.Count ? temps[i] : double.NaN,
                Code = i < codes.Count ? codes[i] : 0,
                Precipitation = i < pops.Count ? pops[i] / 100.0 : 0,
                IsDay = i < days.Count && days[i]
            });
        }

        var dailyOut = new List<DailyWeather>();
        var dTimes = daily.GetProperty("time").EnumerateArray().Select(x => x.GetString() ?? "").ToList();
        var dCodes = daily.GetProperty("weather_code").EnumerateArray().Select(x => x.GetInt32()).ToList();
        var dMax = daily.GetProperty("temperature_2m_max").EnumerateArray().Select(x => x.GetDouble()).ToList();
        var dMin = daily.GetProperty("temperature_2m_min").EnumerateArray().Select(x => x.GetDouble()).ToList();
        for (int i = 0; i < dTimes.Count && i < 5; i++)
        {
            DateTime.TryParse(dTimes[i], CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt);
            dailyOut.Add(new DailyWeather
            {
                Date = dt,
                Code = i < dCodes.Count ? dCodes[i] : 0,
                Max = i < dMax.Count ? dMax[i] : double.NaN,
                Min = i < dMin.Count ? dMin[i] : double.NaN
            });
        }

        return new WeatherSnapshot
        {
            Ok = true,
            City = _city,
            Latitude = _lat,
            Longitude = _lon,
            Temperature = temp,
            FeelsLike = feels,
            Humidity = hum,
            Wind = wind,
            Code = code,
            IsDay = isDay,
            Description = Descriptions.TryGetValue(code, out string? desc) ? desc : "未知",
            TempMin = dailyOut.Count > 0 ? dailyOut[0].Min : double.NaN,
            TempMax = dailyOut.Count > 0 ? dailyOut[0].Max : double.NaN,
            Hourly = hourlyOut,
            Daily = dailyOut
        };
    }

    private async Task GeocodeAsync()
    {
        string original = _city;
        Exception? lastError = null;
        foreach (string city in CityQueries(original))
        {
            try
            {
                string url = "https://geocoding-api.open-meteo.com/v1/search?count=1&language=zh&format=json&name=" +
                             Uri.EscapeDataString(city);
                using JsonDocument doc = JsonDocument.Parse(await GetStringAsync(url));
                if (!doc.RootElement.TryGetProperty("results", out JsonElement results) ||
                    results.ValueKind != JsonValueKind.Array || results.GetArrayLength() == 0)
                    continue;

                JsonElement first = results[0];
                _lat = first.GetProperty("latitude").GetDouble();
                _lon = first.GetProperty("longitude").GetDouble();
                if (first.TryGetProperty("name", out JsonElement name))
                    _city = name.GetString() ?? _city;
                _coordsResolved = true;
                return;
            }
            catch (OperationCanceledException) when (_cts.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                lastError = ex;
            }
        }

        if (lastError != null)
            throw new InvalidOperationException("天气服务连接失败，请检查网络或系统代理", lastError);
        throw new InvalidOperationException(
            $"未找到城市「{original}」，请尝试填写更简短的城市名");
    }

    private async Task<string> GetStringAsync(string url)
    {
        Exception? lastError = null;
        for (int attempt = 0; attempt < 2; attempt++)
        {
            try
            {
                return await _http.GetStringAsync(url, _cts.Token);
            }
            catch (OperationCanceledException) when (_cts.IsCancellationRequested)
            {
                throw;
            }
            catch (HttpRequestException ex)
            {
                lastError = ex;
                if (attempt == 0)
                    await Task.Delay(350, _cts.Token);
            }
        }
        throw lastError ?? new HttpRequestException("天气服务连接失败");
    }

    private static IReadOnlyList<string> CityQueries(string raw)
    {
        string city = (raw ?? "").Trim();
        var output = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Add(string value)
        {
            value = value.Trim();
            if (value.Length > 0 && seen.Add(value)) output.Add(value);
        }

        Add(city);
        string compact = city.Replace(" ", "", StringComparison.Ordinal);
        Add(compact);
        string[] suffixes =
        {
            "特别行政区", "维吾尔自治区", "回族自治区", "壮族自治区",
            "自治区", "省", "市"
        };
        foreach (string suffix in suffixes)
        {
            if (compact.EndsWith(suffix, StringComparison.Ordinal) &&
                compact.Length > suffix.Length)
            {
                Add(compact[..^suffix.Length]);
                break;
            }
        }
        if (compact is "香港特别行政区" or "香港") Add("Hong Kong");
        if (compact is "澳门特别行政区" or "澳门") Add("Macau");
        return output;
    }

    private static string FriendlyWeatherError(Exception ex)
    {
        if (ex is InvalidOperationException) return ex.Message;
        if (ex is HttpRequestException)
            return "天气服务连接失败，请检查网络、系统代理或稍后重试";
        if (ex is OperationCanceledException or TaskCanceledException)
            return "天气请求超时";
        string message = string.IsNullOrWhiteSpace(ex.Message) ? "天气获取失败" : ex.Message.Trim();
        return "天气获取失败：" + message[..Math.Min(60, message.Length)];
    }
}
