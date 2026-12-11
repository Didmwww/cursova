using System.Windows;
using System.Windows.Media;
using PsTerminal.Core.Theming;

namespace PsTerminal.App.Rendering;

public static class WpfColors
{
    public static Color ToWpf(this RgbColor c) => Color.FromRgb(c.R, c.G, c.B);

    public static RgbColor ToRgb(this Color c) => new(c.R, c.G, c.B);

    public static SolidColorBrush Brush(RgbColor c, double opacity = 1)
    {
        var b = new SolidColorBrush(c.ToWpf()) { Opacity = opacity };
        b.Freeze();
        return b;
    }

    /// <summary>Застосувати кольори «рамки» вікна (вкладки, кнопки) як динамічні ресурси застосунку.</summary>
    public static void ApplyChrome(ResourceDictionary resources, ChromeStyle chrome)
    {
        resources["Chrome.Background"] = Brush(chrome.WindowBackground);
        resources["Chrome.TabActive"] = Brush(chrome.TabActive);
        resources["Chrome.TabInactive"] = Brush(chrome.TabInactive);
        resources["Chrome.TabHover"] = Brush(chrome.TabHover);
        resources["Chrome.Text"] = Brush(chrome.Text);
        resources["Chrome.TextDim"] = Brush(chrome.TextDim);
        resources["Chrome.Accent"] = Brush(chrome.Accent);
        resources["Chrome.Border"] = Brush(chrome.Border);
        resources["Chrome.Popup"] = Brush(chrome.IsDark ? chrome.WindowBackground.Blend(new RgbColor(255, 255, 255), 0.06) : new RgbColor(255, 255, 255));
        resources["Chrome.ScrollThumb"] = Brush(chrome.TextDim, 0.45);
    }
}
