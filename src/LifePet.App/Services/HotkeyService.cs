using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace LifePet.App.Services;

/// <summary>
/// Global hotkey Ctrl+Alt+P = whistle, via RegisterHotKey P/Invoke.
/// Registered against the pet window handle; unregistered on dispose.
/// </summary>
public sealed class HotkeyService : IDisposable
{
    private const int HotkeyId = 0x4C50; // "LP"
    private const uint ModAlt = 0x0001;
    private const uint ModControl = 0x0002;
    private const uint VkP = 0x50;
    private const int WmHotkey = 0x0312;

    private HwndSource? _source;
    private IntPtr _handle;

    public event EventHandler? WhistlePressed;

    [DllImport("user32.dll")]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint modifiers, uint vk);

    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    public void Attach(Window window)
    {
        _handle = new WindowInteropHelper(window).EnsureHandle();
        _source = HwndSource.FromHwnd(_handle);
        _source?.AddHook(WndProc);
        // If another app already owns the combination this simply fails;
        // the whistle button/menu still works.
        RegisterHotKey(_handle, HotkeyId, ModControl | ModAlt, VkP);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmHotkey && wParam.ToInt32() == HotkeyId)
        {
            handled = true;
            WhistlePressed?.Invoke(this, EventArgs.Empty);
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        if (_handle != IntPtr.Zero) UnregisterHotKey(_handle, HotkeyId);
        _source?.RemoveHook(WndProc);
    }
}
