using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using WislandSharp.Core;

namespace WislandSharp.Services;

public sealed class AiApiException : Exception
{
    public AiApiException(string message, HttpStatusCode? status = null) : base(message)
    {
        Status = status;
    }

    public HttpStatusCode? Status { get; }
}

public sealed class AiApiClient : IDisposable
{
    private readonly WislandConfig _config;
    private readonly HttpClient _http = new()
    {
        Timeout = TimeSpan.FromSeconds(75)
    };

    public AiApiClient(WislandConfig config)
    {
        _config = config;
    }

    public bool HasKey => !string.IsNullOrWhiteSpace(_config.Ai.ApiKey);
    public string ProviderName => _config.Ai.ProviderLabel;

    public async Task<string> TranscribeAsync(byte[] wav, CancellationToken ct = default)
    {
        string key = RequireKey();
        if (string.Equals(_config.Ai.AsrProtocol, "transcriptions", StringComparison.OrdinalIgnoreCase))
            return await TranscribeOpenAiAsync(wav, key, ct).ConfigureAwait(false);

        string audio = Convert.ToBase64String(wav);
        var payload = new
        {
            model = RequireModel(_config.Ai.AsrModel, "STT 模型"),
            messages = new object[]
            {
                new
                {
                    role = "user",
                    content = new object[]
                    {
                        new
                        {
                            type = "input_audio",
                            input_audio = new { data = "data:audio/wav;base64," + audio }
                        }
                    }
                }
            },
            asr_options = new
            {
                language = string.IsNullOrWhiteSpace(_config.Ai.AsrLanguage)
                    ? "auto"
                    : _config.Ai.AsrLanguage
            }
        };

        using var doc = await PostJsonAsync(key, BaseUrl + "/chat/completions", payload, ct)
            .ConfigureAwait(false);
        return ReadMessageContent(doc.RootElement, "STT");
    }

    public async Task<string> ChatAsync(string systemPrompt, string userContent,
        CancellationToken ct = default)
    {
        string key = RequireKey();
        var payload = new
        {
            model = RequireModel(_config.Ai.ChatModel, "文本模型"),
            messages = new object[]
            {
                new { role = "system", content = systemPrompt },
                new { role = "user", content = userContent }
            },
            temperature = 0.7,
            stream = false
        };

        using var doc = await PostJsonAsync(key, BaseUrl + "/chat/completions", payload, ct)
            .ConfigureAwait(false);
        return ReadMessageContent(doc.RootElement, "文本");
    }

    public async Task<byte[]> SynthesizeAsync(string text, CancellationToken ct = default)
    {
        string key = RequireKey();
        if (string.Equals(_config.Ai.TtsProtocol, "speech", StringComparison.OrdinalIgnoreCase))
            return await SynthesizeOpenAiAsync(text, key, ct).ConfigureAwait(false);

        var payload = new
        {
            model = RequireModel(_config.Ai.TtsModel, "TTS 模型"),
            messages = new object[]
            {
                new { role = "user", content = "Use a natural, clear and friendly reading tone." },
                new { role = "assistant", content = text }
            },
            audio = new
            {
                format = "wav",
                voice = RequireModel(_config.Ai.Voice, "TTS 音色")
            }
        };

        using var doc = await PostJsonAsync(key, BaseUrl + "/chat/completions", payload, ct)
            .ConfigureAwait(false);
        if (!doc.RootElement.TryGetProperty("choices", out var choices) ||
            choices.ValueKind != JsonValueKind.Array || choices.GetArrayLength() == 0)
            throw new AiApiException($"{ProviderName} TTS 未返回音频");

        if (choices[0].ValueKind != JsonValueKind.Object ||
            !choices[0].TryGetProperty("message", out var message) ||
            message.ValueKind != JsonValueKind.Object ||
            !message.TryGetProperty("audio", out var audio) ||
            audio.ValueKind != JsonValueKind.Object ||
            !audio.TryGetProperty("data", out var data))
            throw new AiApiException($"{ProviderName} TTS 未返回音频");

        string? b64 = data.GetString();
        if (string.IsNullOrWhiteSpace(b64))
            throw new AiApiException($"{ProviderName} TTS 返回了空音频");
        try
        {
            return Convert.FromBase64String(b64);
        }
        catch (FormatException)
        {
            throw new AiApiException($"{ProviderName} TTS 返回了无法解析的音频");
        }
    }

    private async Task<string> TranscribeOpenAiAsync(byte[] wav, string key, CancellationToken ct)
    {
        using var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(wav);
        file.Headers.ContentType = new MediaTypeHeaderValue("audio/wav");
        form.Add(file, "file", "audio.wav");
        form.Add(new StringContent(RequireModel(_config.Ai.AsrModel, "STT 模型")), "model");
        string language = (_config.Ai.AsrLanguage ?? "").Trim();
        if (language.Length > 0 && !language.Equals("auto", StringComparison.OrdinalIgnoreCase))
            form.Add(new StringContent(language), "language");

        using var request = new HttpRequestMessage(HttpMethod.Post, BaseUrl + "/audio/transcriptions")
        {
            Content = form
        };
        ApplyAuth(request, key);
        using HttpResponseMessage response = await SendAsync(request, ct).ConfigureAwait(false);
        string body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
            throw BuildError(response.StatusCode, body);

        try
        {
            using var doc = JsonDocument.Parse(body);
            string? text = doc.RootElement.TryGetProperty("text", out var textElement)
                ? textElement.GetString()
                : null;
            if (string.IsNullOrWhiteSpace(text))
                throw new AiApiException($"{ProviderName} STT 未返回文本");
            return text.Trim();
        }
        catch (JsonException)
        {
            throw new AiApiException($"{ProviderName} STT 返回了无法解析的响应");
        }
    }

    private async Task<byte[]> SynthesizeOpenAiAsync(string text, string key, CancellationToken ct)
    {
        var payload = new
        {
            model = RequireModel(_config.Ai.TtsModel, "TTS 模型"),
            input = text,
            voice = RequireModel(_config.Ai.Voice, "TTS 音色"),
            response_format = "wav"
        };
        using var request = new HttpRequestMessage(HttpMethod.Post, BaseUrl + "/audio/speech");
        ApplyAuth(request, key);
        request.Content = new StringContent(JsonSerializer.Serialize(payload),
            Encoding.UTF8, "application/json");

        using HttpResponseMessage response = await SendAsync(request, ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            string errorBody = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            throw BuildError(response.StatusCode, errorBody);
        }
        byte[] audio = await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
        if (audio.Length == 0)
            throw new AiApiException($"{ProviderName} TTS 返回了空音频");
        return audio;
    }

    private async Task<JsonDocument> PostJsonAsync(string key, string url, object payload,
        CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, url);
        ApplyAuth(request, key);
        request.Content = new StringContent(JsonSerializer.Serialize(payload),
            Encoding.UTF8, "application/json");

        using HttpResponseMessage response = await SendAsync(request, ct).ConfigureAwait(false);
        string body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
            throw BuildError(response.StatusCode, body);

        try
        {
            return JsonDocument.Parse(body);
        }
        catch (JsonException)
        {
            throw new AiApiException($"{ProviderName} 返回了无法解析的响应");
        }
    }

    private async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        try
        {
            return await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new AiApiException($"{ProviderName} 请求超时");
        }
        catch (HttpRequestException ex)
        {
            throw new AiApiException($"无法连接 {ProviderName}：" + ex.Message);
        }
    }

    private string ReadMessageContent(JsonElement root, string operation)
    {
        if (!root.TryGetProperty("choices", out var choices) ||
            choices.ValueKind != JsonValueKind.Array || choices.GetArrayLength() == 0)
            throw new AiApiException($"{ProviderName} {operation} 未返回结果");
        if (choices[0].ValueKind != JsonValueKind.Object ||
            !choices[0].TryGetProperty("message", out var message) ||
            message.ValueKind != JsonValueKind.Object)
            throw new AiApiException($"{ProviderName} {operation} 未返回结果");
        string? content = message.TryGetProperty("content", out var c) ? c.GetString() : null;
        if (string.IsNullOrWhiteSpace(content))
            throw new AiApiException($"{ProviderName} {operation} 返回了空结果");
        return content.Trim();
    }

    private AiApiException BuildError(HttpStatusCode status, string body)
    {
        string message = "";
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("error", out var error) &&
                error.TryGetProperty("message", out var m))
                message = m.GetString() ?? "";
        }
        catch { }

        string friendly = (int)status switch
        {
            401 => $"{ProviderName} API Key 无效",
            402 => $"{ProviderName} 账户余额不足，请充值后再试",
            403 => $"{ProviderName} 无权限",
            404 => $"{ProviderName} 模型名或接口地址不正确",
            429 => $"{ProviderName} 请求过于频繁",
            500 => $"{ProviderName} 服务端出错",
            503 => $"{ProviderName} 服务繁忙",
            _ => $"{ProviderName} 请求失败（HTTP " + (int)status + "）"
        };
        if (!string.IsNullOrWhiteSpace(message)) friendly += "：" + message;
        return new AiApiException(friendly, status);
    }

    private static void ApplyAuth(HttpRequestMessage request, string key)
    {
        request.Headers.TryAddWithoutValidation("api-key", key);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
    }

    private string BaseUrl
    {
        get
        {
            string value = (_config.Ai.BaseUrl ?? "").Trim().TrimEnd('/');
            if (value.Length == 0)
                throw new AiApiException($"未配置 {ProviderName} Base URL");
            return value;
        }
    }

    private string RequireModel(string? value, string field)
    {
        string model = (value ?? "").Trim();
        if (model.Length == 0)
            throw new AiApiException($"未配置 {ProviderName} {field}");
        return model;
    }

    private string RequireKey()
    {
        if (!HasKey) throw new AiApiException($"未配置 {ProviderName} API Key");
        return _config.Ai.ApiKey.Trim();
    }

    public void Dispose() => _http.Dispose();
}
