namespace WislandSharp.Core;

public sealed record TranslationLanguage(string Code, string Label, string PromptName);

public static class TranslationLanguages
{
    public static IReadOnlyList<TranslationLanguage> All { get; } = new[]
    {
        new TranslationLanguage("zh", "简体中文", "简体中文"),
        new TranslationLanguage("en", "English", "英语"),
        new TranslationLanguage("ja", "日本語", "日语"),
        new TranslationLanguage("ko", "Korean", "韩语"),
        new TranslationLanguage("fr", "Français", "法语"),
        new TranslationLanguage("de", "Deutsch", "德语"),
        new TranslationLanguage("es", "Español", "西班牙语"),
        new TranslationLanguage("ru", "Русский", "俄语")
    };

    public static TranslationLanguage Resolve(string? code)
    {
        string key = (code ?? "zh").Trim().ToLowerInvariant();
        if (key is "zh-cn" or "zh-hans" or "zh_hans") key = "zh";
        return All.FirstOrDefault(x => x.Code == key) ?? All[0];
    }

    public static string Label(string? code) => Resolve(code).Label;

    public static string PromptName(string? code) => Resolve(code).PromptName;
}
