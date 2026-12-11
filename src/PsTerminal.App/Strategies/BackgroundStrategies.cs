using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PsTerminal.App.Rendering;
using PsTerminal.App.Settings;
using PsTerminal.Core.Theming;

namespace PsTerminal.App.Strategies;

/// <summary>
/// ПАТЕРН STRATEGY — спосіб заповнення фону вікна терміналу: суцільний колір, градієнт або зображення.
/// Панель терміналу викликає Apply і не залежить від конкретного виду фону.
/// </summary>
public interface IBackgroundStrategy
{
    string DisplayName { get; }
    void Apply(Border layer, BackgroundSettings settings, RgbColor themeBackground);
}

public sealed class SolidBackgroundStrategy : IBackgroundStrategy
{
    public string DisplayName => "Суцільний колір";

    public void Apply(Border layer, BackgroundSettings settings, RgbColor themeBackground)
    {
        layer.Child = null;
        layer.Background = WpfColors.Brush(themeBackground);
    }
}

public sealed class GradientBackgroundStrategy : IBackgroundStrategy
{
    public string DisplayName => "Градієнт";

    public void Apply(Border layer, BackgroundSettings settings, RgbColor themeBackground)
    {
        var second = RgbColor.TryParse(settings.GradientColor, out var c) ? c : themeBackground;
        double a = settings.GradientAngle * Math.PI / 180;
        var dir = new Vector(Math.Cos(a), Math.Sin(a));
        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(0.5 - dir.X / 2, 0.5 - dir.Y / 2),
            EndPoint = new Point(0.5 + dir.X / 2, 0.5 + dir.Y / 2),
            GradientStops =
            {
                new GradientStop(themeBackground.ToWpf(), 0),
                new GradientStop(second.ToWpf(), 1),
            },
        };
        brush.Freeze();
        layer.Child = null;
        layer.Background = brush;
    }
}

public sealed class ImageBackgroundStrategy : IBackgroundStrategy
{
    public string DisplayName => "Зображення";

    public void Apply(Border layer, BackgroundSettings settings, RgbColor themeBackground)
    {
        layer.Background = WpfColors.Brush(themeBackground);
        layer.Child = null;
        if (string.IsNullOrWhiteSpace(settings.ImagePath) || !File.Exists(settings.ImagePath)) return;
        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.UriSource = new Uri(settings.ImagePath, UriKind.Absolute);
            bmp.EndInit();
            bmp.Freeze();
            layer.Child = new Image
            {
                Source = bmp,
                Opacity = settings.ImageOpacity,
                Stretch = Enum.TryParse<Stretch>(settings.ImageStretch, out var s) ? s : Stretch.UniformToFill,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false,
            };
        }
        catch
        {
            // Некоректний файл зображення — залишаємо суцільний фон.
        }
    }
}

public static class BackgroundStrategies
{
    public static IBackgroundStrategy For(BackgroundKind kind) => kind switch
    {
        BackgroundKind.Gradient => new GradientBackgroundStrategy(),
        BackgroundKind.Image => new ImageBackgroundStrategy(),
        _ => new SolidBackgroundStrategy(),
    };
}
