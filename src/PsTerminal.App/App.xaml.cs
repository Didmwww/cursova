using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using PsTerminal.App.Commands;
using PsTerminal.App.Profiles;
using PsTerminal.App.Rendering;
using PsTerminal.App.Settings;
using PsTerminal.App.Windows;

namespace PsTerminal.App;

/// <summary>Спільні сервіси застосунку.</summary>
public sealed record AppServices(SettingsService Settings, CommandRegistry Commands);

/// <summary>
/// Параметри командного рядка:
///   PsTerminal.exe [--profile pwsh|powershell|cmd] [--dir ТЕКА] [--run ФАЙЛ [--args "АРГУМЕНТИ"]]
/// Діагностика (для автоматичної перевірки):
///   --script "cmd:splitRight;type:dir\r;wait:1500" --snapshot out.png --offscreen
/// </summary>
public sealed class AppOptions
{
    public string? Profile { get; private set; }
    public string? Directory { get; private set; }
    public string? Run { get; private set; }
    public string? RunArgs { get; private set; }
    public string? Script { get; private set; }
    public string? SnapshotPath { get; private set; }
    public bool Offscreen { get; private set; }

    public static AppOptions Parse(string[] args)
    {
        var o = new AppOptions();
        for (int i = 0; i < args.Length; i++)
        {
            string? Next() => i + 1 < args.Length ? args[++i] : null;
            switch (args[i].ToLowerInvariant())
            {
                case "--profile" or "-p": o.Profile = Next(); break;
                case "--dir" or "-d": o.Directory = Next(); break;
                case "--run": o.Run = Next(); break;
                case "--args": o.RunArgs = Next(); break;
                case "--script": o.Script = Next(); break;
                case "--snapshot": o.SnapshotPath = Next(); break;
                case "--offscreen": o.Offscreen = true; break;
                default:
                    if (o.Run is null && File.Exists(args[i])) o.Run = args[i];
                    break;
            }
        }
        return o;
    }

    public LaunchSpec? CreateStartSpec(TerminalSettings settings)
    {
        if (Run != null && File.Exists(Run))
            return LaunchSpec.ForFile(Path.GetFullPath(Run), RunArgs, Directory, ProfileCatalog.GetDefault("powershell"));
        if (Profile != null || Directory != null)
            return LaunchSpec.FromProfile(ProfileCatalog.GetDefault(Profile ?? settings.DefaultProfile), Directory);
        return null;
    }
}

public partial class App : Application
{
    public static AppServices Services { get; private set; } = null!;
    public static AppOptions Options { get; private set; } = new();

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnUnhandledException;

        Options = AppOptions.Parse(e.Args);
        var settings = new SettingsService();
        settings.Load();
        Services = new AppServices(settings, CommandRegistry.CreateDefault());

        WpfColors.ApplyChrome(Resources, settings.Theme.Chrome);
        settings.Changed += (_, _) => WpfColors.ApplyChrome(Resources, settings.Theme.Chrome);

        var window = OpenWindow(Options.CreateStartSpec(settings.Current), Options.Offscreen);
        if (Options.Script != null || Options.SnapshotPath != null)
        {
            if (window.IsLoaded) _ = RunScriptAsync(window);
            else window.Loaded += (_, _) => _ = RunScriptAsync(window);
        }
    }

    public static MainWindow OpenWindow(LaunchSpec? spec, bool offscreen = false)
    {
        var window = new MainWindow(Services, spec);
        if (offscreen)
        {
            window.WindowStartupLocation = WindowStartupLocation.Manual;
            window.Left = SystemParameters.VirtualScreenLeft - 4000;
            window.Top = 0;
            window.ShowActivated = false;
        }
        window.Show();
        return window;
    }

    /// <summary>Діагностичний сценарій: виконати команди/ввести текст, зберегти знімок вікна.</summary>
    private static Window? _snapshotTarget;

    private static async Task RunScriptAsync(MainWindow window)
    {
        try
        {
            await RunScriptCoreAsync(window);
        }
        catch (Exception ex)
        {
            LogError(ex);
            Environment.ExitCode = 1;
        }
        foreach (var w in Current.Windows.OfType<MainWindow>()) w.SuppressCloseConfirmation();
        if (Options.SnapshotPath != null) Current.Shutdown();
    }

    private static async Task RunScriptCoreAsync(MainWindow window)
    {
        await Task.Delay(2500);
        foreach (var step in (Options.Script ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            int colon = step.IndexOf(':');
            var kind = colon < 0 ? step : step[..colon];
            var arg = colon < 0 ? "" : step[(colon + 1)..];
            switch (kind)
            {
                case "cmd":
                    Services.Commands.Execute(arg, new CommandContext(window));
                    await Task.Delay(1500);
                    break;
                case "type":
                    window.ActiveTab?.ActivePane.Terminal.SendUserInput(arg.Replace("\\r", "\r").Replace("\\e", "\x1b"));
                    await Task.Delay(400);
                    break;
                case "wait":
                    await Task.Delay(int.TryParse(arg, out var ms) ? ms : 1000);
                    break;
                case "tab":
                    window.ActivateTab(window.Tabs[int.Parse(arg)]);
                    await Task.Delay(300);
                    break;
                case "dialog":
                    // Діалог відкривається немодально за межами екрана, щоб його можна було зняти.
                    var dargs = arg.Split(':');
                    Window dialog = dargs[0] switch
                    {
                        "palette" => new CommandPaletteWindow(Services.Commands, new CommandContext(window)),
                        "run" => new RunExecutableDialog(window.ActiveTab?.ActivePane.Terminal.WorkingDirectory),
                        _ => new SettingsWindow(Services.Settings, window,
                            dargs.Length > 1 ? Enum.Parse<SettingsPage>(dargs[1]) : SettingsPage.Appearance),
                    };
                    dialog.Owner = window;
                    dialog.WindowStartupLocation = WindowStartupLocation.Manual;
                    dialog.ShowActivated = false;
                    dialog.Show();
                    dialog.Left = window.Left;
                    dialog.Top = 0;
                    _snapshotTarget = dialog;
                    await Task.Delay(800);
                    break;
                case "text":
                {
                    // Синтетичне введення тим самим шляхом, що й справжня клавіатура (TextInput).
                    var element = window.ActiveTab!.ActivePane.Terminal.InputElement;
                    element.RaiseEvent(new TextCompositionEventArgs(Keyboard.PrimaryDevice, new TextComposition(InputManager.Current, element, arg))
                        { RoutedEvent = TextCompositionManager.TextInputEvent });
                    await Task.Delay(300);
                    break;
                }
                case "key":
                {
                    // PreviewKeyDown проходить від вікна (гарячі клавіші) до полотна терміналу (KeyEncoder).
                    var element = window.ActiveTab!.ActivePane.Terminal.InputElement;
                    var source = PresentationSource.FromVisual(window)!;
                    var args = new KeyEventArgs(Keyboard.PrimaryDevice, source, Environment.TickCount, Enum.Parse<Key>(arg))
                        { RoutedEvent = Keyboard.PreviewKeyDownEvent };
                    element.RaiseEvent(args);
                    await Task.Delay(500);
                    break;
                }
                case "theme":
                    var updated = Services.Settings.Current.Clone();
                    updated.Theme = arg;
                    Services.Settings.Update(updated);
                    await Task.Delay(500);
                    break;
                case "resize":
                    var parts = arg.Split('x');
                    window.ResizeToGrid(int.Parse(parts[0]), int.Parse(parts[1]));
                    await Task.Delay(800);
                    break;
            }
        }
        await Task.Delay(1500);
        if (Options.SnapshotPath is { } path)
        {
            var target = _snapshotTarget ?? window;
            var root = (FrameworkElement)target.Content;
            var dpi = VisualTreeHelper.GetDpi(target);
            var bitmap = new RenderTargetBitmap(
                (int)Math.Ceiling(root.ActualWidth * dpi.DpiScaleX), (int)Math.Ceiling(root.ActualHeight * dpi.DpiScaleY),
                dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                dc.DrawRectangle(target.Background, null, new Rect(0, 0, root.ActualWidth, root.ActualHeight));
                dc.DrawRectangle(new VisualBrush(root), null, new Rect(0, 0, root.ActualWidth, root.ActualHeight));
            }
            bitmap.Render(visual);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            await using var stream = File.Create(path);
            encoder.Save(stream);
        }
    }

    public static void LogError(Exception exception)
    {
        try
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PsTerminal");
            System.IO.Directory.CreateDirectory(dir);
            File.AppendAllText(Path.Combine(dir, "client-errors.log"), $"{DateTime.Now:O} {exception}{Environment.NewLine}");
        }
        catch
        {
        }
    }

    private static void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        LogError(e.Exception);
        MessageBox.Show(e.Exception.Message, "PS Terminal — помилка", MessageBoxButton.OK, MessageBoxImage.Warning);
        e.Handled = true;
    }
}
