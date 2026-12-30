using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using LifePet.Core;

namespace LifePet.App.Services;

public sealed record ActiveWindowInfo(
    IntPtr Handle, string ProcessName, string Title, Rect Bounds);

/// <summary>
/// Reads the foreground window (handle, process, title, rect) via P/Invoke.
/// Read-only: it never closes, moves, or writes into other applications.
/// </summary>
public interface IActiveWindowProbe
{
    ActiveWindowInfo? GetForeground();
    bool IsProtectedSystemProcess(string processName);
    /// <summary>Time since last keyboard/mouse input (no keylogging: only
    /// the timestamp of the last input, never what was typed).</summary>
    TimeSpan GetIdleTime();
}

public sealed class ActiveWindowProbe : IActiveWindowProbe
{
    public bool IsProtectedSystemProcess(string processName) =>
        LockPolicy.IsBuiltInEssential(processName);

    [StructLayout(LayoutKind.Sequential)]
    private struct LastInputInfo
    {
        public uint Size;
        public uint Time;
    }

    [DllImport("user32.dll")]
    private static extern bool GetLastInputInfo(ref LastInputInfo info);

    [DllImport("kernel32.dll")]
    private static extern uint GetTickCount();

    public TimeSpan GetIdleTime()
    {
        try
        {
            var info = new LastInputInfo
            {
                Size = (uint)Marshal.SizeOf<LastInputInfo>(),
            };
            if (!GetLastInputInfo(ref info)) return TimeSpan.Zero;
            var idleMs = unchecked(GetTickCount() - info.Time);
            return TimeSpan.FromMilliseconds(idleMs);
        }
        catch
        {
            return TimeSpan.Zero;
        }
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr hWnd, StringBuilder text, int count);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out NativeRect rect);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left, Top, Right, Bottom;
    }

    public ActiveWindowInfo? GetForeground()
    {
        try
        {
            var handle = GetForegroundWindow();
            if (handle == IntPtr.Zero) return null;
            GetWindowThreadProcessId(handle, out var pid);
            string processName;
            try { processName = Process.GetProcessById((int)pid).ProcessName; }
            catch { return null; }
            var title = new StringBuilder(512);
            GetWindowText(handle, title, title.Capacity);
            if (!GetWindowRect(handle, out var rect)) return null;
            return new ActiveWindowInfo(handle, processName, title.ToString(),
                new Rect(rect.Left, rect.Top,
                    Math.Max(0, rect.Right - rect.Left),
                    Math.Max(0, rect.Bottom - rect.Top)));
        }
        catch
        {
            return null;
        }
    }
}
