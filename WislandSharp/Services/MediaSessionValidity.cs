using System.Diagnostics;
using System.Text;
using WislandSharp.Native;

namespace WislandSharp.Services;

internal static class MediaSessionValidity
{
    private static readonly string[] TrackedAppIds = ["bilibili"];
    private static readonly string[] ClientProcessNames = ["哔哩哔哩", "bilibili"];
    private const int StaleConfirmTicks = 2;
    private const double ClientPidCacheSec = 3;

    private static readonly object Gate = new();
    private static readonly Dictionary<string, int> Streak = new(StringComparer.OrdinalIgnoreCase);
    private static uint[] _clientPids = [];
    private static DateTime _clientPidsAt = DateTime.MinValue;

    public static bool IsTrackedApp(string? appId)
    {
        if (string.IsNullOrEmpty(appId)) return false;
        foreach (string key in TrackedAppIds)
            if (appId.Contains(key, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    public static bool IsStale(string appId, string mediaTitle)
    {
        if (!IsTrackedApp(appId) || mediaTitle.Length == 0) return false;

        string key = appId.ToLowerInvariant();
        if (HasVisibleWindowWithTitle(mediaTitle))
        {
            lock (Gate) Streak.Remove(key);
            return false;
        }

        lock (Gate)
        {
            int count = Streak.TryGetValue(key, out int value) ? value + 1 : 1;
            Streak[key] = count;
            return count >= StaleConfirmTicks;
        }
    }

    public static void NoteAlive(string appId)
    {
        if (appId.Length == 0) return;
        lock (Gate) Streak.Remove(appId.ToLowerInvariant());
    }

    public static bool HasVisibleWindowWithTitle(string appId, string title)
    {
        if (!IsTrackedApp(appId) || title.Length == 0) return false;
        return HasVisibleWindowWithTitle(title);
    }

    public static bool HasVisibleWindow(string appId)
    {
        if (!IsTrackedApp(appId)) return false;

        uint[] pids = ClientPids();
        if (pids.Length == 0) return false;

        bool hit = false;
        Win32.EnumWindows((hwnd, _) =>
        {
            if (hit) return false;
            if (!Win32.IsWindowVisible(hwnd)) return true;
            if (Win32.GetWindowThreadProcessId(hwnd, out uint owner) == 0) return true;
            if (Array.IndexOf(pids, owner) < 0) return true;
            hit = true;
            return false;
        }, IntPtr.Zero);
        return hit;
    }

    public static bool InspectLiveWindows(string? appId, string smtcTitle,
        out bool corroborated, out string contentTitle)
    {
        corroborated = false;
        contentTitle = "";
        if (!IsTrackedApp(appId)) return false;

        uint[] pids = ClientPids();
        if (pids.Length == 0) return true;

        string want = Normalize(smtcTitle);
        bool seen = false;
        int contentCount = 0;
        string single = "";

        Win32.EnumWindows((hwnd, _) =>
        {
            if (!Win32.IsWindowVisible(hwnd)) return true;
            if (Win32.GetWindowThreadProcessId(hwnd, out uint owner) == 0) return true;
            if (Array.IndexOf(pids, owner) < 0) return true;

            string title = WindowTitle(hwnd);
            if (title.Length == 0) return true;
            string normalized = Normalize(title);
            if (normalized.Length == 0) return true;

            if (want.Length > 0 && normalized.Contains(want)) seen = true;
            if (!IsClientMainWindow(title))
            {
                contentCount++;
                single = title;
            }
            return true;
        }, IntPtr.Zero);

        corroborated = seen;
        if (contentCount == 1) contentTitle = single;
        return true;
    }

    public static void Reset()
    {
        lock (Gate) Streak.Clear();
    }

    private static bool IsClientMainWindow(string title)
    {
        foreach (string name in ClientProcessNames)
            if (title.Contains(name, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    private static bool HasVisibleWindowWithTitle(string mediaTitle)
    {
        string want = Normalize(mediaTitle);
        if (want.Length < 2) return true;

        uint[] pids = ClientPids();
        if (pids.Length == 0) return false;

        bool hit = false;
        Win32.EnumWindows((hwnd, _) =>
        {
            if (hit) return false;
            if (!Win32.IsWindowVisible(hwnd)) return true;
            if (Win32.GetWindowThreadProcessId(hwnd, out uint owner) == 0) return true;
            if (Array.IndexOf(pids, owner) < 0) return true;

            string title = WindowTitle(hwnd);
            if (title.Length == 0) return true;
            if (Normalize(title).Contains(want)) hit = true;
            return !hit;
        }, IntPtr.Zero);
        return hit;
    }

    private static uint[] ClientPids()
    {
        DateTime now = DateTime.UtcNow;
        if ((now - _clientPidsAt).TotalSeconds < ClientPidCacheSec) return _clientPids;

        var list = new List<uint>(4);
        foreach (string name in ClientProcessNames)
        {
            try
            {
                foreach (var process in Process.GetProcessesByName(name))
                {
                    list.Add((uint)process.Id);
                    process.Dispose();
                }
            }
            catch
            {
            }
        }

        _clientPids = list.Count == 0 ? Array.Empty<uint>() : list.ToArray();
        _clientPidsAt = now;
        return _clientPids;
    }

    private static string WindowTitle(IntPtr hwnd)
    {
        int length = Win32.GetWindowTextLength(hwnd);
        if (length <= 0) return "";
        var builder = new StringBuilder(length + 1);
        Win32.GetWindowText(hwnd, builder, builder.Capacity);
        return builder.ToString();
    }

    private static string Normalize(string value)
    {
        var builder = new StringBuilder(value.Length);
        foreach (char c in value)
        {
            if (char.IsWhiteSpace(c) || char.IsPunctuation(c) || char.IsSymbol(c)) continue;
            builder.Append(char.ToLowerInvariant(c));
        }
        return builder.ToString();
    }
}
