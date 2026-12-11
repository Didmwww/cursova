using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using PsTerminal.Core.Theming;

namespace PsTerminal.App.Native;

/// <summary>Темний заголовок вікна і колір рамки Windows 11 у тон теми (DWM).</summary>
internal static class WindowEffects
{
    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    private const int DWMWA_BORDER_COLOR = 34;
    private const int DWMWA_CAPTION_COLOR = 35;
    private const int DWMWA_TEXT_COLOR = 36;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    public static void ApplyChrome(Window window, ChromeStyle chrome)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero) return;
        try
        {
            int dark = chrome.IsDark ? 1 : 0;
            DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));
            int caption = ColorRef(chrome.WindowBackground);
            DwmSetWindowAttribute(hwnd, DWMWA_CAPTION_COLOR, ref caption, sizeof(int));
            int text = ColorRef(chrome.Text);
            DwmSetWindowAttribute(hwnd, DWMWA_TEXT_COLOR, ref text, sizeof(int));
            int border = ColorRef(chrome.Border);
            DwmSetWindowAttribute(hwnd, DWMWA_BORDER_COLOR, ref border, sizeof(int));
        }
        catch
        {
            // Старіші версії Windows не підтримують ці атрибути — нічого страшного.
        }
    }

    private static int ColorRef(RgbColor c) => c.R | (c.G << 8) | (c.B << 16);
}
