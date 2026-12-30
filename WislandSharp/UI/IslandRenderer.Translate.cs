using SkiaSharp;
using WislandSharp.Core;

namespace WislandSharp.UI;

public sealed partial class IslandRenderer
{
    private void DrawCompactSubtitle(SKCanvas canvas, SKRect r, float alpha)
    {
        string source = _subtitleState.Source;
        string translation = string.IsNullOrWhiteSpace(_subtitleState.Translation)
            ? "…"
            : _subtitleState.Translation;
        float maxW = Math.Max(20f, r.Width - 54f);
        string top = TextUtil.Tail(source, maxW, 11.5f, Fonts.Ui);
        string bottom = TextUtil.Ellipsize(translation, maxW, 14f, Fonts.UiSemi);

        TextUtil.Draw(canvas, "\uE720", r.Left + 24, r.MidY + 5, 14f,
            _theme.Text2(alpha * 0.8f), Fonts.Icon, SKTextAlign.Center);
        TextUtil.Draw(canvas, top, r.MidX + 12, r.Top + 20, 11.5f,
            _theme.Text2(alpha * 0.78f), Fonts.Ui, SKTextAlign.Center);
        TextUtil.Draw(canvas, bottom, r.MidX + 12, r.Top + 39, 14f,
            _theme.Text(alpha), Fonts.UiSemi, SKTextAlign.Center);
    }

    private void DrawTranslationPage(SKCanvas canvas, float contentL, float contentR,
        float y, float alpha)
    {
        TextUtil.Draw(canvas, "翻译", contentL + 2, y + 16, 14f,
            _theme.Text(alpha), Fonts.UiSemi);
        string status = _translationState.Busy ? "翻译中…" :
            !string.IsNullOrWhiteSpace(_translationState.Error) ? _translationState.Error :
            !string.IsNullOrWhiteSpace(_translationState.Result)
                ? (_translationState.Provider.Length > 0 ? _translationState.Provider : "翻译完成")
                : "Index-Translate · 自动识别 → " +
                  TranslationLanguages.Label(_config.IndexTranslate.TargetLanguage);
        long now = Environment.TickCount64;
        if (now < _translateFeedbackUntil)
            status = _translateFeedback;
        SKColor statusColor = !string.IsNullOrWhiteSpace(_translationState.Error)
            ? new SKColor(255, 100, 100, (byte)(255 * alpha))
            : _theme.Text3(alpha);
        if (now < _translateFeedbackUntil)
            statusColor = _translateFeedbackError
                ? new SKColor(255, 100, 100, (byte)(255 * alpha))
                : new SKColor(92, 220, 155, (byte)(255 * alpha));
        TextUtil.Draw(canvas, TextUtil.Ellipsize(status, 330f, 10.5f, Fonts.Ui),
            contentR, y + 16, 10.5f, statusColor, Fonts.Ui, SKTextAlign.Right);

        var inputCard = new SKRect(contentL, y + 28, contentR, y + 140);
        using (var inputBg = new SKPaint
               {
                   Color = InputSurfaceColor().WithAlpha((byte)(255 * alpha)),
                   IsAntialias = true
               })
            canvas.DrawRoundRect(inputCard, 16f, 16f, inputBg);
        using (var inputRim = new SKPaint
               {
                   Color = _theme.Outline(alpha * 0.75f),
                   Style = SKPaintStyle.Stroke,
                   StrokeWidth = 1f,
                   IsAntialias = true
               })
            canvas.DrawRoundRect(inputCard, 16f, 16f, inputRim);
        TextUtil.Draw(canvas, "输入原文", inputCard.Left + 16, inputCard.Top + 20, 10.5f,
            _theme.Text3(alpha), Fonts.UiSemi);
        TextUtil.Draw(canvas, "Ctrl+Enter 翻译", inputCard.Right - 16, inputCard.Top + 20,
            10.5f, _theme.Text3(alpha), Fonts.Ui, SKTextAlign.Right);
        _translateInputRect = new SKRect(inputCard.Left + 14, inputCard.Top + 32,
            inputCard.Right - 14, inputCard.Bottom - 12);
        _pageHits.Add((IslandHit.TranslateInput, inputCard, 0));

        const float buttonTop = 150f;
        float bx = contentL;
        DrawPill(canvas, new SKRect(bx, y + buttonTop, bx + 86, y + buttonTop + 28),
            "翻译", alpha, IslandHit.TranslateSubmit, !_translationState.Busy, primary: true);
        bx += 96;
        DrawPill(canvas, new SKRect(bx, y + buttonTop, bx + 76, y + buttonTop + 28),
            "粘贴", alpha, IslandHit.TranslatePaste);
        bx += 86;
        DrawPill(canvas, new SKRect(bx, y + buttonTop, bx + 76, y + buttonTop + 28),
            "清空", alpha, IslandHit.TranslateClear);
        bx += 86;
        DrawPill(canvas, new SKRect(bx, y + buttonTop, bx + 106, y + buttonTop + 28),
            "翻译剪贴板", alpha, IslandHit.TranslateClipboard);
        var targetRect = new SKRect(contentR - 154, y + buttonTop, contentR,
            y + buttonTop + 28);
        DrawTranslateTargetButton(canvas, targetRect, alpha);

        string result = _translationState.Result;
        var outCard = new SKRect(contentL, y + 188, contentR, y + 306);
        DrawCard(canvas, outCard, 16f, alpha * 0.86f);
        TranslationLanguage targetLanguage = TranslationLanguages.Resolve(
            _config.IndexTranslate.TargetLanguage);
        float resultLabelX = outCard.Left + 16;
        TextUtil.Draw(canvas, "译文", resultLabelX, outCard.Top + 21, 10.5f,
            _theme.Text3(alpha), Fonts.UiSemi);
        resultLabelX += TextUtil.Measure("译文", 10.5f, Fonts.UiSemi);
        TextUtil.Draw(canvas, " · ", resultLabelX, outCard.Top + 21, 10.5f,
            _theme.Text3(alpha), Fonts.UiSemi);
        resultLabelX += TextUtil.Measure(" · ", 10.5f, Fonts.UiSemi);
        TextUtil.Draw(canvas, targetLanguage.Label, resultLabelX, outCard.Top + 21, 10.5f,
            _theme.Text3(alpha), LanguageLabelTypeface(targetLanguage.Code));
        if (!string.IsNullOrWhiteSpace(_translationState.Error))
        {
            TextUtil.Draw(canvas, TextUtil.Ellipsize(_translationState.Error, outCard.Width - 32,
                    12f, Fonts.Ui),
                outCard.Left + 16, outCard.Top + 53, 12f,
                new SKColor(255, 105, 105, (byte)(255 * alpha)), Fonts.Ui);
        }
        else if (_translationState.Busy)
        {
            TextUtil.Draw(canvas, "翻译中…", outCard.Left + 16, outCard.Top + 53, 12f,
                _theme.Text2(alpha), Fonts.Ui);
        }
        else if (string.IsNullOrWhiteSpace(result))
        {
            TextUtil.Draw(canvas, "在输入框里输入或粘贴文字，然后按 Ctrl+Enter 翻译",
                outCard.Left + 16, outCard.Top + 53, 12f,
                _theme.Text3(alpha), Fonts.Ui);
        }
        else
        {
            string targetCode = TranslationLanguages.Resolve(
                _config.IndexTranslate.TargetLanguage).Code;
            var style = TranslationTextStyle(targetCode);
            DrawWrappedText(canvas, result,
                new SKRect(outCard.Left + 16, outCard.Top + 31,
                    outCard.Right - 16, outCard.Bottom - 8),
                style.Size, _theme.Text(alpha), style.Typeface, 4, style.LineHeight);
        }

        bool hasResult = !string.IsNullOrWhiteSpace(result);
        DrawPill(canvas, new SKRect(contentL, y + 314, contentL + 104, y + 342),
            "复制译文", alpha, IslandHit.TranslateCopy, hasResult);
        DrawPill(canvas, new SKRect(contentL + 114, y + 314, contentL + 218, y + 342),
            "朗读译文", alpha, IslandHit.TranslateSpeak, hasResult);
        if (now < _translateFeedbackUntil)
        {
            float fade = Math.Clamp((_translateFeedbackUntil - now) / 320f, 0f, 1f);
            string feedback = (_translateFeedbackError ? "! " : "") + _translateFeedback;
            feedback = TextUtil.Ellipsize(feedback, contentR - contentL - 230f, 10.5f, Fonts.UiSemi);
            SKColor color = _translateFeedbackError
                ? new SKColor(255, 105, 105)
                : new SKColor(92, 220, 155);
            TextUtil.Draw(canvas, feedback, contentR, y + 332, 10.5f,
                color.WithAlpha((byte)(255 * alpha * fade)), Fonts.UiSemi, SKTextAlign.Right);
        }
        if (_translateTargetMenuOpen)
            DrawTranslateTargetMenu(canvas, targetRect, alpha);
    }

    private SKColor InputSurfaceColor() => _theme.ResolvedName switch
    {
        "light" => new SKColor(248, 250, 255),
        "sky" => new SKColor(245, 250, 254),
        "rouge" => new SKColor(35, 22, 32),
        _ => new SKColor(28, 30, 40)
    };

    private static (SKTypeface Typeface, float Size, float LineHeight) TranslationTextStyle(
        string languageCode) => languageCode switch
    {
        "ja" => (Fonts.Japanese, 14.5f, 23f),
        "ko" => (Fonts.Korean, 14.5f, 23f),
        "zh" => (Fonts.UiSemi, 14f, 22f),
        _ => (Fonts.Latin, 15f, 23f)
    };

    private static SKTypeface LanguageLabelTypeface(string languageCode) =>
        TranslationLanguages.Resolve(languageCode).Code switch
        {
            "zh" => Fonts.UiSemi,
            "ja" => Fonts.Japanese,
            _ => Fonts.Latin
        };

    private void DrawSubtitlesPage(SKCanvas canvas, float contentL, float contentR,
        float y, float alpha)
    {
        TextUtil.Draw(canvas, "实时字幕", contentL + 2, y + 16, 14f,
            _theme.Text(alpha), Fonts.UiSemi);
        string status = _subtitleState.Starting ? "准备中…" :
            !string.IsNullOrWhiteSpace(_subtitleState.Error) ? _subtitleState.Error :
            _subtitleState.Status;
        if (string.IsNullOrWhiteSpace(status))
            status = _subtitles.HasKey
                ? "STT 已就绪 · 自动翻译"
                : $"未配置 {_subtitles.ProviderName} API Key";
        SKColor statusColor = !string.IsNullOrWhiteSpace(_subtitleState.Error)
            ? new SKColor(255, 100, 100, (byte)(255 * alpha))
            : _theme.Text3(alpha);
        TextUtil.Draw(canvas, TextUtil.Ellipsize(status, 360f, 10.5f, Fonts.Ui),
            contentR, y + 16, 10.5f, statusColor, Fonts.Ui, SKTextAlign.Right);

        string action = _subtitleState.Starting ? "准备中…" :
            _subtitleState.Running ? "停止聆听" : "开始聆听";
        DrawPill(canvas, new SKRect(contentL, y + 28, contentL + 118, y + 58),
            action, alpha, IslandHit.SubtitleToggle, !_subtitleState.Starting);
        DrawPill(canvas, new SKRect(contentL + 128, y + 28, contentL + 200, y + 58),
            "清空", alpha, IslandHit.SubtitleClear,
            _subtitleState.History.Count > 0 || _subtitleState.Source.Length > 0);

        var current = new SKRect(contentL, y + 66, contentR, y + 174);
        DrawCard(canvas, current, 16f, alpha * 0.80f);
        TextUtil.Draw(canvas, "最近一句", current.Left + 16, current.Top + 21, 10.5f,
            _theme.Text3(alpha), Fonts.UiSemi);
        if (string.IsNullOrWhiteSpace(_subtitleState.Source))
        {
            TextUtil.Draw(canvas, _subtitles.HasKey
                    ? "播放视频或音频后点「开始聆听」"
                    : _subtitles.MissingKeyHint,
                current.Left + 16, current.Top + 58, 12f,
                _theme.Text2(alpha), Fonts.Ui);
        }
        else
        {
            string source = TextUtil.Ellipsize(_subtitleState.Source, current.Width - 32, 12f, Fonts.Ui);
            string translation = string.IsNullOrWhiteSpace(_subtitleState.Translation)
                ? "…"
                : TextUtil.Ellipsize(_subtitleState.Translation, current.Width - 32, 15f, Fonts.UiSemi);
            TextUtil.Draw(canvas, source, current.Left + 16, current.Top + 48, 12f,
                _theme.Text2(alpha), Fonts.Ui);
            TextUtil.Draw(canvas, translation, current.Left + 16, current.Top + 79, 15f,
                _theme.Text(alpha), Fonts.UiSemi);
        }

        var history = new SKRect(contentL, y + 182, contentR, y + 320);
        DrawCard(canvas, history, 16f, alpha * 0.68f);
        TextUtil.Draw(canvas, "历史", history.Left + 16, history.Top + 21, 10.5f,
            _theme.Text3(alpha), Fonts.UiSemi);
        var lines = _subtitleState.History.TakeLast(4).ToArray();
        if (lines.Length == 0)
        {
            TextUtil.Draw(canvas, "还没有字幕", history.MidX, history.MidY, 12f,
                _theme.Text3(alpha), Fonts.Ui, SKTextAlign.Center);
            return;
        }
        float rowY = history.Top + 32;
        for (int i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            string src = TextUtil.Ellipsize(line.Source, history.Width - 32, 10.5f, Fonts.Ui);
            string zh = string.IsNullOrWhiteSpace(line.Translation)
                ? "…"
                : TextUtil.Ellipsize(line.Translation, history.Width - 32, 11.5f, Fonts.UiSemi);
            TextUtil.Draw(canvas, src, history.Left + 16, rowY + 11, 10.5f,
                _theme.Text3(alpha), Fonts.Ui);
            TextUtil.Draw(canvas, zh, history.Left + 16, rowY + 27, 11.5f,
                _theme.Text(alpha), Fonts.UiSemi);
            rowY += 34;
        }
    }

    private void DrawPill(SKCanvas canvas, SKRect rect, string text, float alpha,
        IslandHit hit, bool enabled = true, bool primary = false)
    {
        bool hover = enabled && rect.Contains(_mouseX, _mouseY);
        using var bg = new SKPaint
        {
            Color = primary
                ? (enabled ? _theme.Pill(alpha * (hover ? 1f : 0.88f)) : _theme.Card(alpha * 0.55f))
                : hover ? _theme.Hover(alpha) : _theme.Card(alpha * (enabled ? 1.25f : 0.55f)),
            IsAntialias = true
        };
        canvas.DrawRoundRect(rect, rect.Height / 2f, rect.Height / 2f, bg);
        TextUtil.Draw(canvas, text, rect.MidX, rect.MidY + 4.2f, 11.5f,
            primary && enabled ? _theme.PillText(alpha) :
            enabled ? _theme.Text(alpha) : _theme.Text3(alpha), Fonts.Ui, SKTextAlign.Center);
        if (enabled) _pageHits.Add((hit, rect, 0));
        DrawPillPulse(canvas, rect, alpha, hit);
    }

    private void DrawPillPulse(SKCanvas canvas, SKRect rect, float alpha, IslandHit hit)
    {
        long now = Environment.TickCount64;
        if (_translatePulseUntil > now && _translatePulseHit == hit)
        {
            float duration = Math.Max(1f, _translatePulseUntil - _translatePulseAt);
            float progress = Math.Clamp((now - _translatePulseAt) / duration, 0f, 1f);
            float inflate = 2f + progress * 4f;
            var ring = new SKRect(rect.Left - inflate, rect.Top - inflate,
                rect.Right + inflate, rect.Bottom + inflate);
            using var pulse = new SKPaint
            {
                Color = _translatePulseError
                    ? new SKColor(255, 100, 100, (byte)(150 * alpha * (1f - progress)))
                    : _theme.Accent(alpha * (1f - progress)),
                Style = SKPaintStyle.Stroke,
                StrokeWidth = 1.8f,
                IsAntialias = true
            };
            canvas.DrawRoundRect(ring, ring.Height / 2f, ring.Height / 2f, pulse);
        }
    }

    private void DrawTranslateTargetButton(SKCanvas canvas, SKRect rect, float alpha)
    {
        bool hover = rect.Contains(_mouseX, _mouseY) || _translateTargetMenuOpen;
        using var bg = new SKPaint
        {
            Color = hover ? _theme.Hover(alpha) : _theme.Card(alpha * 1.25f),
            IsAntialias = true
        };
        canvas.DrawRoundRect(rect, rect.Height / 2f, rect.Height / 2f, bg);

        SKColor color = hover ? _theme.Text(alpha) : _theme.Text(alpha * 0.88f);
        TranslationLanguage language = TranslationLanguages.Resolve(
            _config.IndexTranslate.TargetLanguage);
        const string prefix = "译至 ";
        float prefixWidth = TextUtil.Measure(prefix, 11.5f, Fonts.Ui);
        SKTypeface labelTypeface = LanguageLabelTypeface(language.Code);
        string label = TextUtil.Ellipsize(language.Label,
            Math.Max(20f, rect.Width - prefixWidth - 44f), 11.5f, labelTypeface);
        TextUtil.Draw(canvas, prefix, rect.Left + 14, rect.MidY + 4.2f, 11.5f,
            color, Fonts.Ui);
        TextUtil.Draw(canvas, label, rect.Left + 14 + prefixWidth, rect.MidY + 4.2f,
            11.5f, color, labelTypeface);
        LucideIcons.DrawCentered(canvas, LucideIcons.ChevronDown, rect.Right - 14,
            rect.MidY, 12f, color, 1.8f);
        _pageHits.Add((IslandHit.TranslateTarget, rect, 0));
        DrawPillPulse(canvas, rect, alpha, IslandHit.TranslateTarget);
    }

    private void DrawTranslateTargetMenu(SKCanvas canvas, SKRect anchor, float alpha)
    {
        const float width = 184f;
        const float rowHeight = 26f;
        const float padding = 6f;
        float height = padding * 2f + rowHeight * TranslationLanguages.All.Count;
        var menu = new SKRect(anchor.Right - width, anchor.Bottom + 6f,
            anchor.Right, anchor.Bottom + 6f + height);
        using (var bg = new SKPaint
               {
                   Color = InputSurfaceColor().WithAlpha(
                       (byte)Math.Clamp((int)(250 * alpha), 0, 255)),
                   IsAntialias = true
               })
            canvas.DrawRoundRect(menu, 14f, 14f, bg);
        using (var rim = new SKPaint
               {
                   Color = _theme.Outline(alpha * 0.72f),
                   Style = SKPaintStyle.Stroke,
                   StrokeWidth = 1f,
                   IsAntialias = true
               })
            canvas.DrawRoundRect(menu, 14f, 14f, rim);

        string selectedCode = TranslationLanguages.Resolve(
            _config.IndexTranslate.TargetLanguage).Code;
        float top = menu.Top + padding;
        for (int i = 0; i < TranslationLanguages.All.Count; i++)
        {
            TranslationLanguage language = TranslationLanguages.All[i];
            var row = new SKRect(menu.Left + 5f, top, menu.Right - 5f, top + rowHeight);
            bool selected = string.Equals(language.Code, selectedCode,
                StringComparison.OrdinalIgnoreCase);
            bool hover = row.Contains(_mouseX, _mouseY);
            if (selected || hover)
            {
                using var bg = new SKPaint
                {
                    Color = selected ? _theme.Accent(alpha * 0.16f) : _theme.Hover(alpha * 0.9f),
                    IsAntialias = true
                };
                canvas.DrawRoundRect(row, 9f, 9f, bg);
            }
            TextUtil.Draw(canvas, language.Label, row.Left + 12, row.MidY + 4.2f, 11.5f,
                selected ? _theme.Text(alpha) : _theme.Text2(alpha),
                LanguageLabelTypeface(language.Code));
            if (selected)
                LucideIcons.DrawCentered(canvas, LucideIcons.Check, row.Right - 14f,
                    row.MidY, 12f, _theme.Accent(alpha), 1.9f);
            _pageHits.Add((IslandHit.TranslateTargetOption, row, i));
            top += rowHeight;
        }
    }

    private static void DrawWrappedText(SKCanvas canvas, string text, SKRect rect,
        float size, SKColor color, SKTypeface typeface, int maxLines, float lineHeight)
    {
        if (string.IsNullOrWhiteSpace(text) || rect.Width < 4) return;
        string normalized = text.Replace("\r", "");
        var lines = new List<string>();
        foreach (string paragraph in normalized.Split('\n'))
        {
            string remaining = paragraph.Trim();
            while (remaining.Length > 0 && lines.Count < maxLines)
            {
                if (TextUtil.Measure(remaining, size, typeface) <= rect.Width)
                {
                    lines.Add(remaining);
                    remaining = "";
                    break;
                }
                int lo = 1, hi = remaining.Length;
                while (lo < hi)
                {
                    int mid = (lo + hi + 1) / 2;
                    if (TextUtil.Measure(remaining[..mid], size, typeface) <= rect.Width)
                        lo = mid;
                    else
                        hi = mid - 1;
                }
                lines.Add(remaining[..Math.Max(1, lo)]);
                remaining = remaining[Math.Max(1, lo)..].TrimStart();
                if (lines.Count == maxLines && remaining.Length > 0)
                {
                    string last = lines[^1];
                    while (last.Length > 1 &&
                           TextUtil.Measure(last + "…", size, typeface) > rect.Width)
                        last = last[..^1];
                    lines[^1] = last.TrimEnd() + "…";
                }
            }
            if (lines.Count >= maxLines) break;
        }

        for (int i = 0; i < lines.Count; i++)
        {
            TextUtil.Draw(canvas, lines[i], rect.Left, rect.Top + (i + 1) * lineHeight,
                size, color, typeface);
        }
    }
}
