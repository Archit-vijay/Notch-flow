using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using NotchFlow.Native.Win32;

namespace NotchFlow.Native.Hooks;

public static class NonActivatingWindowHook
{
    private static bool _isTextInputActive;
    private static IntPtr _windowHandle = IntPtr.Zero;

    /// <summary>
    /// Configures the specified window HWND with WS_EX_NOACTIVATE, WS_EX_TOPMOST, and WS_EX_TOOLWINDOW
    /// and hooks WndProc to suppress WM_MOUSEACTIVATE, ensuring the window never steals input focus.
    /// </summary>
    public static void Apply(Window window)
    {
        var helper = new WindowInteropHelper(window);
        _windowHandle = helper.EnsureHandle();

        // 1. Apply Extended Styles
        var exStyle = NativeMethods.GetWindowLongPtr(_windowHandle, NativeConstants.GWL_EXSTYLE).ToInt64();
        exStyle |= NativeConstants.WS_EX_NOACTIVATE;
        exStyle |= NativeConstants.WS_EX_TOPMOST;
        exStyle |= NativeConstants.WS_EX_TOOLWINDOW;

        NativeMethods.SetWindowLongPtr(_windowHandle, NativeConstants.GWL_EXSTYLE, new IntPtr(exStyle));

        // 2. Enforce Topmost without activating
        NativeMethods.SetWindowPos(
            _windowHandle,
            NativeConstants.HWND_TOPMOST,
            0, 0, 0, 0,
            NativeConstants.SWP_NOMOVE | NativeConstants.SWP_NOSIZE | NativeConstants.SWP_NOACTIVATE | NativeConstants.SWP_SHOWWINDOW
        );

        // 3. Hook WndProc for WM_MOUSEACTIVATE
        var source = HwndSource.FromHwnd(_windowHandle);
        source?.AddHook(WndProc);
    }

    /// <summary>
    /// Temporarily toggles activation mode for interactive text boxes (search, AI prompts).
    /// When enabled, WS_EX_NOACTIVATE is removed and the window accepts keyboard input.
    /// When disabled, WS_EX_NOACTIVATE is restored and zero focus stealing resumes.
    /// </summary>
    public static void SetTextInputMode(Window window, bool enable)
    {
        if (_windowHandle == IntPtr.Zero) return;
        _isTextInputActive = enable;

        var exStyle = NativeMethods.GetWindowLongPtr(_windowHandle, NativeConstants.GWL_EXSTYLE).ToInt64();
        if (enable)
        {
            exStyle &= ~NativeConstants.WS_EX_NOACTIVATE;
        }
        else
        {
            exStyle |= NativeConstants.WS_EX_NOACTIVATE;
        }

        NativeMethods.SetWindowLongPtr(_windowHandle, NativeConstants.GWL_EXSTYLE, new IntPtr(exStyle));

        var flags = NativeConstants.SWP_NOMOVE | NativeConstants.SWP_NOSIZE | NativeConstants.SWP_NOZORDER | NativeConstants.SWP_FRAMECHANGED;
        if (!enable) flags |= NativeConstants.SWP_NOACTIVATE;

        NativeMethods.SetWindowPos(_windowHandle, IntPtr.Zero, 0, 0, 0, 0, flags);

        if (enable)
        {
            NativeMethods.SetForegroundWindow(_windowHandle);
            window.Activate();
        }
    }

    private static IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == NativeConstants.WM_MOUSEACTIVATE)
        {
            // If the user is currently typing or clicking directly onto a TextBox, allow activation
            if (_isTextInputActive || IsMouseOverTextBox())
            {
                handled = true;
                return new IntPtr(NativeConstants.MA_ACTIVATE);
            }

            // Otherwise (play/pause/skip, mic mute, tabs, sliders), suppress activation completely
            handled = true;
            return new IntPtr(NativeConstants.MA_NOACTIVATE);
        }

        return IntPtr.Zero;
    }

    private static bool IsMouseOverTextBox()
    {
        try
        {
            var element = Mouse.DirectlyOver as DependencyObject;
            while (element != null)
            {
                if (element is TextBox) return true;
                element = VisualTreeHelper.GetParent(element);
            }
        }
        catch { }
        return false;
    }
}
