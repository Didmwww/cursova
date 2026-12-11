using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using PsTerminal.App.Native;

namespace PsTerminal.App.Windows;

/// <summary>Базове діалогове вікно в кольорах поточної теми (стандартні елементи — у стилі Fluent).</summary>
public class ChromeDialog : Window
{
    public ChromeDialog()
    {
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 13;
        var chrome = App.Services.Settings.Theme.Chrome;
        ThemeMode = chrome.IsDark ? ThemeMode.Dark : ThemeMode.Light;
        SetResourceReference(BackgroundProperty, "Chrome.Background");
        SetResourceReference(ForegroundProperty, "Chrome.Text");
        SourceInitialized += (_, _) => WindowEffects.ApplyChrome(this, App.Services.Settings.Theme.Chrome);
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && !e.Handled)
            {
                e.Handled = true;
                Close();
            }
        };
    }

    protected static TextBlock Label(string text, double size = 13, bool dim = false, FontWeight? weight = null)
    {
        var tb = new TextBlock { Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap, FontWeight = weight ?? FontWeights.Normal };
        tb.SetResourceReference(TextBlock.ForegroundProperty, dim ? "Chrome.TextDim" : "Chrome.Text");
        return tb;
    }

    protected static Button DialogButton(string text, RoutedEventHandler click, bool isDefault = false, bool isCancel = false)
    {
        var button = new Button
        {
            Content = text,
            MinWidth = 96,
            Padding = new Thickness(14, 5, 14, 5),
            Margin = new Thickness(8, 0, 0, 0),
            IsDefault = isDefault,
            IsCancel = isCancel,
        };
        if (isDefault && Application.Current.TryFindResource("AccentButtonStyle") is Style accent) button.Style = accent;
        button.Click += click;
        return button;
    }
}
