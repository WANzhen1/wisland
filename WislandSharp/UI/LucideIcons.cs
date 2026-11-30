using SkiaSharp;

namespace WislandSharp.UI;

internal static class LucideIcons
{
    public const string Home =
        "M15 21v-8a1 1 0 0 0-1-1h-4a1 1 0 0 0-1 1v8" +
        "M3 10a2 2 0 0 1 .709-1.528l7-6a2 2 0 0 1 2.582 0l7 6A2 2 0 0 1 21 10v9a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2z";

    public const string MessageCircleMore =
        "M2.992 16.342a2 2 0 0 1 .094 1.167l-1.065 3.29a1 1 0 0 0 1.236 1.168l3.413-.998a2 2 0 0 1 1.099.092 10 10 0 1 0-4.777-4.719" +
        "M8 12h.01M12 12h.01M16 12h.01";

    public const string TrendingUp =
        "M16 7h6v6M22 7l-8.5 8.5-5-5L2 17";

    public const string Sun =
        "M16 12a4 4 0 1 1-8 0 4 4 0 1 1 8 0" +
        "M12 2v2M12 20v2M4.93 4.93l1.41 1.41M17.66 17.66l1.41 1.41" +
        "M2 12h2M20 12h2M6.34 17.66l-1.41 1.41M19.07 4.93l-1.41 1.41";

    public const string SlidersHorizontal =
        "M10 5H3M12 19H3M14 3v4M16 17v4M21 12h-9M21 19h-5M21 5h-7M8 10v4M8 12H3";

    public const string Clipboard =
        "M9 2h6a1 1 0 0 1 1 1v2a1 1 0 0 1-1 1H9a1 1 0 0 1-1-1V3a1 1 0 0 1 1-1z" +
        "M16 4h2a2 2 0 0 1 2 2v14a2 2 0 0 1-2 2H6a2 2 0 0 1-2-2V6a2 2 0 0 1 2-2h2";

    public const string Languages =
        "M5 8l6 6M4 14l6-6 2-3M2 5h12M7 2h1M22 22l-5-10-5 10M14 18h6";

    public const string Mic =
        "M12 19v3M19 10v2a7 7 0 0 1-14 0v-2" +
        "M12 2a3 3 0 0 0-3 3v7a3 3 0 0 0 6 0V5a3 3 0 0 0-3-3z";

    public const string Settings =
        "M9.671 4.136a2.34 2.34 0 0 1 4.659 0 2.34 2.34 0 0 0 3.319 1.915 2.34 2.34 0 0 1 2.33 4.033 2.34 2.34 0 0 0 0 3.831 2.34 2.34 0 0 1-2.33 4.033 2.34 2.34 0 0 0-3.319 1.915 2.34 2.34 0 0 1-4.659 0 2.34 2.34 0 0 0-3.32-1.915 2.34 2.34 0 0 1-2.33-4.033 2.34 2.34 0 0 0 0-3.831A2.34 2.34 0 0 1 6.35 6.051a2.34 2.34 0 0 0 3.319-1.915" +
        "M15 12a3 3 0 1 1-6 0 3 3 0 1 1 6 0";

    public const string ChevronDown = "m6 9 6 6 6-6";

    public const string Check = "M20 6 9 17l-5-5";

    public const string Play =
        "M5 5a2 2 0 0 1 3.008-1.728l11.997 6.998a2 2 0 0 1 .003 3.458l-12 7A2 2 0 0 1 5 19z";

    public const string Pause =
        "M14 3h5a1 1 0 0 1 1 1v16a1 1 0 0 1-1 1h-5a1 1 0 0 1-1-1V4a1 1 0 0 1 1-1z" +
        "M5 3h5a1 1 0 0 1 1 1v16a1 1 0 0 1-1 1H5a1 1 0 0 1-1-1V4a1 1 0 0 1 1-1z";

    public const string SkipBack =
        "M17.971 4.285A2 2 0 0 1 21 6v12a2 2 0 0 1-3.029 1.715l-9.997-5.998a2 2 0 0 1-.003-3.432z" +
        "M3 20V4";

    public const string SkipForward =
        "M21 4v16" +
        "M6.029 4.285A2 2 0 0 0 3 6v12a2 2 0 0 0 3.029 1.715l9.997-5.998a2 2 0 0 0 .003-3.432z";

    public static void Draw(SKCanvas canvas, string pathData, SKRect rect, SKColor color,
        float strokeWidth = 2f)
    {
        using SKPath? path = SKPath.ParseSvgPathData(pathData);
        if (path == null) return;

        canvas.Save();
        canvas.Translate(rect.Left, rect.Top);
        canvas.Scale(rect.Width / 24f, rect.Height / 24f);
        using var paint = new SKPaint
        {
            Color = color,
            IsAntialias = true,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = strokeWidth,
            StrokeCap = SKStrokeCap.Round,
            StrokeJoin = SKStrokeJoin.Round
        };
        canvas.DrawPath(path, paint);
        canvas.Restore();
    }

    public static void DrawCentered(SKCanvas canvas, string pathData, float centerX, float centerY,
        float size, SKColor color, float strokeWidth = 2f)
    {
        var rect = new SKRect(centerX - size / 2f, centerY - size / 2f,
            centerX + size / 2f, centerY + size / 2f);
        Draw(canvas, pathData, rect, color, strokeWidth);
    }
}
