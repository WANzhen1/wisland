using System.Net.Http;
using System.Text.Json;

namespace WislandSharp.Services;

public sealed record CitySearchResult(
    string Name,
    string Admin1,
    string Country,
    string CountryCode,
    double Latitude,
    double Longitude)
{
    public string DisplayName
    {
        get
        {
            var parts = new List<string> { Name };
            if (!string.IsNullOrWhiteSpace(Admin1) &&
                !string.Equals(Admin1, Name, StringComparison.OrdinalIgnoreCase) &&
                !parts.Contains(Admin1, StringComparer.OrdinalIgnoreCase))
                parts.Add(Admin1);
            if (!string.IsNullOrWhiteSpace(Country) &&
                !string.Equals(Country, Name, StringComparison.OrdinalIgnoreCase) &&
                !parts.Contains(Country, StringComparer.OrdinalIgnoreCase))
                parts.Add(Country);
            if (parts.Count == 1 && !string.IsNullOrWhiteSpace(CountryCode))
                parts.Add(CountryCode);
            return string.Join(" · ", parts);
        }
    }

    public override string ToString() => DisplayName;
}

public static class GeocodingService
{
    private static readonly HttpClient Http = new(new SocketsHttpHandler
    {
        PooledConnectionLifetime = TimeSpan.FromMinutes(2),
        ConnectTimeout = TimeSpan.FromSeconds(8)
    })
    {
        Timeout = TimeSpan.FromSeconds(15)
    };

    public static async Task<IReadOnlyList<CitySearchResult>> SearchAsync(
        string query, int count = 8, CancellationToken ct = default)
    {
        query = (query ?? "").Trim();
        if (query.Length == 0) return Array.Empty<CitySearchResult>();
        count = Math.Clamp(count, 1, 20);

        Exception? lastError = null;
        foreach (string candidate in CityQueries(query))
        {
            try
            {
                string url = "https://geocoding-api.open-meteo.com/v1/search" +
                             $"?count={count}&language=zh&format=json&name=" +
                             Uri.EscapeDataString(candidate);
                using HttpResponseMessage response = await Http.GetAsync(url, ct).ConfigureAwait(false);
                response.EnsureSuccessStatusCode();
                string json = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                using JsonDocument doc = JsonDocument.Parse(json);
                if (!doc.RootElement.TryGetProperty("results", out JsonElement results) ||
                    results.ValueKind != JsonValueKind.Array || results.GetArrayLength() == 0)
                    continue;

                var output = new List<CitySearchResult>();
                foreach (JsonElement item in results.EnumerateArray())
                {
                    string name = GetString(item, "name");
                    if (name.Length == 0) continue;
                    if (!item.TryGetProperty("latitude", out JsonElement lat) ||
                        !item.TryGetProperty("longitude", out JsonElement lon) ||
                        lat.ValueKind != JsonValueKind.Number || lon.ValueKind != JsonValueKind.Number)
                        continue;
                    output.Add(new CitySearchResult(
                        name,
                        GetString(item, "admin1"),
                        GetString(item, "country"),
                        GetString(item, "country_code"),
                        lat.GetDouble(),
                        lon.GetDouble()));
                }
                if (output.Count > 0) return output;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                lastError = ex;
            }
        }

        if (lastError != null)
            throw new HttpRequestException("城市搜索失败，请检查网络或系统代理", lastError);
        return Array.Empty<CitySearchResult>();
    }

    internal static IReadOnlyList<string> CityQueries(string raw)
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

    private static string GetString(JsonElement item, string name)
        => item.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? ""
            : "";
}
