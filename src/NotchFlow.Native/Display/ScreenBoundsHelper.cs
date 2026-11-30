using System.Windows;

namespace NotchFlow.Native.Display;

public static class ScreenBoundsHelper
{
    /// <summary>
    /// Positions the window horizontally centered at the very top of the primary display.
    /// </summary>
    public static void AlignToTopCenter(Window window, double targetWidth)
    {
        var screenWidth = SystemParameters.PrimaryScreenWidth;
        window.Left = (screenWidth - targetWidth) / 2.0;
        window.Top = 0;
    }
}
