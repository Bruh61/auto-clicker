using AutoClicker.Core.Abstractions;
using static AutoClicker.WindowsIntegration.Native.NativeMethods;

namespace AutoClicker.WindowsIntegration.Windows;

/// <summary>Reads the color that is currently visible on the screen at a point (physical pixels in a DPI-aware process).</summary>
public static class ScreenPixel
{
    /// <summary>Returns the color as 0xRRGGBB, or null when it cannot be read (point off-screen, no desktop access).</summary>
    public static int? Read(PixelPoint screen)
    {
        var dc = GetDC(0);
        if (dc == 0) return null;
        try
        {
            var colorRef = GetPixel(dc, screen.X, screen.Y);
            if (colorRef == CLR_INVALID) return null;
            var r = (int)(colorRef & 0xFF);
            var g = (int)((colorRef >> 8) & 0xFF);
            var b = (int)((colorRef >> 16) & 0xFF);
            return (r << 16) | (g << 8) | b;
        }
        finally
        {
            ReleaseDC(0, dc);
        }
    }
}
