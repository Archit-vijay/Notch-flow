using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace NotchFlow.Native.Hotkeys;

/// <summary>
/// Registers a single system-wide Win32 hotkey against a WPF window's HWND.
/// Used for global Master Microphone Mute (Ctrl + Alt + M).
/// </summary>
public sealed class GlobalHotkeyHook : IDisposable
{
    private const int WM_HOTKEY = 0x0312;
    public const uint MOD_ALT     = 0x0001;
    public const uint MOD_CONTROL = 0x0002;
    public const uint MOD_SHIFT   = 0x0004;
    public const uint MOD_NOREPEAT = 0x4000;

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    private readonly IntPtr _hwnd;
    private readonly HwndSource? _source;
    private readonly Dictionary<int, Action> _handlers = new();
    private int _nextId = 9000;

    public GlobalHotkeyHook(Window window)
    {
        _hwnd = new WindowInteropHelper(window).EnsureHandle();
        _source = HwndSource.FromHwnd(_hwnd);
        _source?.AddHook(WndProc);
    }

    public bool Register(uint modifiers, uint virtualKey, Action callback)
    {
        var id = ++_nextId;
        if (!RegisterHotKey(_hwnd, id, modifiers | MOD_NOREPEAT, virtualKey))
            return false;

        _handlers[id] = callback;
        return true;
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_HOTKEY && _handlers.TryGetValue(wParam.ToInt32(), out var action))
        {
            action();
            handled = true;
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        foreach (var id in _handlers.Keys)
            UnregisterHotKey(_hwnd, id);

        _handlers.Clear();
        _source?.RemoveHook(WndProc);
    }
}
