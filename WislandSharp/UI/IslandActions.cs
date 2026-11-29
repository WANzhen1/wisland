namespace WislandSharp.UI;

public sealed class IslandActions
{
    public Action<bool>? SetPassthrough { get; init; }
    public Action<bool>? SetPinned { get; init; }
    public Action? ShowMenu { get; init; }
    public Action? EditConfig { get; init; }
    public Action? ReloadConfig { get; init; }
    public Action? Exit { get; init; }
    public Action<int>? SetTheme { get; init; }
    public Action? RequestRender { get; init; }
    public Action<string>? FillTranslationInput { get; init; }
    public Action? FocusTranslationInput { get; init; }
    public Action? SubmitTranslationInput { get; init; }
    public Action? PasteTranslationClipboard { get; init; }
    public Action? ClearTranslationInput { get; init; }
}
