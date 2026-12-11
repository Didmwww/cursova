using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using PsTerminal.App.Commands;
using PsTerminal.App.Native;
using PsTerminal.App.Panes;
using PsTerminal.App.Profiles;
using PsTerminal.App.TerminalView;
using PsTerminal.App.Windows;

namespace PsTerminal.App;

/// <summary>
/// Головне вікно: смуга вкладок і область терміналів. Кожна вкладка — дерево панелей
/// (розділення праворуч/вниз). Усі дії користувача проходять через <see cref="CommandRegistry"/>.
/// </summary>
public partial class MainWindow : Window
{
    private const int WM_SYSCHAR = 0x0106;
    private const double TabStripHeight = 38;

    private readonly AppServices _services;
    private TerminalTab? _activeTab;
    private bool _fullScreen;
    private WindowState _restoreState;
    private WindowStyle _restoreStyle;
    private ResizeMode _restoreResizeMode;
    private bool _closingConfirmed;

    public MainWindow(AppServices services, LaunchSpec? initial)
    {
        _services = services;
        InitializeComponent();
        TabList.ItemsSource = Tabs;
        AllowDrop = true;

        var settings = services.Settings.Current;
        NewTab(initial ?? LaunchSpec.FromProfile(ProfileCatalog.GetDefault(settings.DefaultProfile), null));
        SizeInitially();

        services.Settings.Changed += OnSettingsChanged;
        SourceInitialized += OnSourceInitialized;
        Loaded += OnLoaded;
        Closing += OnClosing;
        Closed += OnClosed;
        PreviewKeyDown += OnPreviewKeyDown;
        Activated += (_, _) => FocusActiveTerminal();
        DragOver += OnDragOver;
        Drop += OnDrop;
    }

    public ObservableCollection<TerminalTab> Tabs { get; } = new();
    public TerminalTab? ActiveTab => _activeTab;
    private CommandContext Context => new(this);

    // ───────────── Розмір вікна ─────────────

    /// <summary>
    /// Початковий розмір рахуємо із сітки «стовпці × рядки» з налаштувань: тимчасово фіксуємо розмір
    /// області терміналів і даємо WPF підігнати вікно (разом із рамкою і заголовком) під вміст.
    /// </summary>
    private void SizeInitially()
    {
        var settings = _services.Settings.Current;
        var terminal = Tabs[0].ActivePane.Terminal;
        var grid = terminal.MeasureGrid(settings.InitialColumns, settings.InitialRows);
        var work = SystemParameters.WorkArea;
        double w = Math.Min(grid.Width + 2, work.Width - 40);
        double h = Math.Min(grid.Height + 2, work.Height - TabStripHeight - 60);

        if (settings.StartMaximized)
        {
            Width = w + 16;
            Height = h + TabStripHeight + 39;
            WindowState = WindowState.Maximized;
            return;
        }
        TabHost.Width = w;
        TabHost.Height = h;
        SizeToContent = SizeToContent.WidthAndHeight;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (SizeToContent != SizeToContent.Manual)
        {
            // Після першого компонування фіксуємо отриманий розмір і відпускаємо область терміналів.
            double w = ActualWidth, h = ActualHeight;
            SizeToContent = SizeToContent.Manual;
            Width = w;
            Height = h;
            TabHost.Width = double.NaN;
            TabHost.Height = double.NaN;
        }
        FocusActiveTerminal();
    }

    /// <summary>Змінити розмір вікна так, щоб активна область вміщала задану кількість стовпців і рядків.</summary>
    public void ResizeToGrid(int columns, int rows)
    {
        if (_activeTab is null) return;
        if (_fullScreen) ToggleFullScreen();
        if (WindowState != WindowState.Normal) WindowState = WindowState.Normal;
        var grid = _activeTab.ActivePane.Terminal.MeasureGrid(columns, rows);
        double chromeW = ActualWidth - TabHost.ActualWidth;
        double chromeH = ActualHeight - TabHost.ActualHeight;
        var work = SystemParameters.WorkArea;
        Width = Math.Min(grid.Width + 2 + chromeW, work.Width);
        Height = Math.Min(grid.Height + 2 + chromeH, work.Height);
        if (Left + Width > work.Right) Left = Math.Max(work.Left, work.Right - Width);
        if (Top + Height > work.Bottom) Top = Math.Max(work.Top, work.Bottom - Height);
    }

    // ───────────── Вкладки ─────────────

    public TerminalTab NewTab(ShellProfile profile) => NewTab(LaunchSpec.FromProfile(profile, null));

    public TerminalTab NewTab(LaunchSpec spec)
    {
        var pane = CreatePane(spec);
        var tab = new TerminalTab(pane);
        AttachPane(tab, pane);
        tab.Host.Visibility = Visibility.Hidden;
        TabHost.Children.Add(tab.Host);
        int index = _activeTab is null ? Tabs.Count : Tabs.IndexOf(_activeTab) + 1;
        Tabs.Insert(index, tab);
        ActivateTab(tab);
        return tab;
    }

    public void DuplicateActive()
    {
        if (_activeTab is null) return;
        NewTab(CloneSpec(_activeTab.ActivePane.Terminal));
    }

    public void ActivateTab(TerminalTab tab)
    {
        if (!Tabs.Contains(tab)) return;
        _activeTab = tab;
        foreach (var t in Tabs)
        {
            t.IsActive = t == tab;
            // Hidden (а не Collapsed) — неактивні вкладки зберігають розмір, тож програми в них не отримують зайвих resize.
            t.Host.Visibility = t == tab ? Visibility.Visible : Visibility.Hidden;
        }
        UpdateWindowTitle();
        FocusActiveTerminal();
    }

    public void CycleTab(int step)
    {
        if (Tabs.Count == 0 || _activeTab is null) return;
        int index = (Tabs.IndexOf(_activeTab) + step + Tabs.Count) % Tabs.Count;
        ActivateTab(Tabs[index]);
    }

    public void CloseTab(TerminalTab tab)
    {
        foreach (var pane in tab.Panes.ToList()) pane.Terminal.Close();
        RemoveTab(tab);
    }

    private void RemoveTab(TerminalTab tab)
    {
        int index = Tabs.IndexOf(tab);
        if (index < 0) return;
        Tabs.RemoveAt(index);
        TabHost.Children.Remove(tab.Host);
        if (Tabs.Count == 0)
        {
            _activeTab = null;
            _closingConfirmed = true;
            Close();
            return;
        }
        if (_activeTab == tab || _activeTab is null)
            ActivateTab(Tabs[Math.Min(index, Tabs.Count - 1)]);
    }

    // ───────────── Панелі ─────────────

    private TerminalPane CreatePane(LaunchSpec spec)
    {
        var terminal = new TerminalControl(_services.Settings, spec);
        return new TerminalPane(terminal);
    }

    private void AttachPane(TerminalTab tab, TerminalPane pane)
    {
        var terminal = pane.Terminal;
        terminal.TitleChanged += (_, _) =>
        {
            if (tab.ActivePane == pane) tab.NotifyTitleChanged();
            if (tab == _activeTab) UpdateWindowTitle();
        };
        terminal.Activated += (_, _) =>
        {
            if (tab.ActivePane != pane) tab.SetActivePane(pane);
            if (tab == _activeTab) UpdateWindowTitle();
        };
        terminal.CloseRequested += (_, _) => ClosePane(tab, pane);
    }

    public void SplitActive(SplitDirection direction) => SplitActive(direction, null);

    public void SplitActive(SplitDirection direction, LaunchSpec? spec)
    {
        if (_activeTab is not { } tab) return;
        var target = tab.ActivePane;
        var orientation = direction switch
        {
            SplitDirection.Right => Orientation.Horizontal,
            SplitDirection.Down => Orientation.Vertical,
            _ => target.Frame.ActualWidth >= target.Frame.ActualHeight * 1.6 ? Orientation.Horizontal : Orientation.Vertical,
        };
        var pane = CreatePane(spec ?? CloneSpec(target.Terminal));
        AttachPane(tab, pane);
        tab.Split(target, orientation, pane);
        UpdateWindowTitle();
        FocusActiveTerminal();
    }

    public void ClosePane(TerminalTab tab, TerminalPane pane)
    {
        pane.Terminal.Close();
        if (tab.Remove(pane))
        {
            RemoveTab(tab);
            return;
        }
        if (tab == _activeTab)
        {
            UpdateWindowTitle();
            FocusActiveTerminal();
        }
    }

    public void MoveFocus(FocusDirection direction)
    {
        if (_activeTab is not { } tab) return;
        var neighbor = tab.FindNeighbor(tab.ActivePane, direction);
        if (neighbor is null) return;
        tab.SetActivePane(neighbor);
        neighbor.Terminal.FocusTerminal();
        UpdateWindowTitle();
    }

    /// <summary>Нова сесія з тим самим профілем у поточній теці панелі.</summary>
    private static LaunchSpec CloneSpec(TerminalControl terminal)
    {
        var s = terminal.Spec;
        string? dir = terminal.WorkingDirectory;
        if (dir != null && !Directory.Exists(dir)) dir = s.WorkingDirectory;
        if (s.Profile is { } profile && s.StartupCommand is null)
            return LaunchSpec.FromProfile(profile, dir);
        return new LaunchSpec
        {
            Title = s.Title,
            Kind = s.Kind,
            Executable = s.Executable,
            Arguments = s.Arguments,
            StartupCommand = s.StartupCommand,
            WorkingDirectory = dir,
            Profile = s.Profile,
            CloseOnExit = s.CloseOnExit,
        };
    }

    private void FocusActiveTerminal()
    {
        if (_activeTab is not { } tab) return;
        var terminal = tab.ActivePane.Terminal;
        // Після перебудови дерева панелей елемент ще не в дереві — фокусуємо після компонування.
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            if (_activeTab == tab && tab.ActivePane.Terminal == terminal && IsActive && !HasModalChild())
                terminal.FocusTerminal();
        });
    }

    private bool HasModalChild() => OwnedWindows.Cast<Window>().Any(w => w.IsVisible);

    private void UpdateWindowTitle()
    {
        var title = _activeTab?.Title;
        Title = string.IsNullOrWhiteSpace(title) ? "PS Terminal" : $"{title} — PS Terminal";
    }

    // ───────────── Клавіатура ─────────────

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin)
            return;

        var chord = new KeyChord(key, Keyboard.Modifiers);
        bool inTextBox = Keyboard.FocusedElement is TextBoxBase;
        // У полі пошуку стандартні клавіші редагування мають працювати як у звичайному полі вводу.
        Func<ITerminalCommand, bool>? filter = inTextBox
            ? c => c.Id is not ("copy" or "paste" or "selectAll" or "zoomIn" or "zoomOut" or "zoomReset") && chord.Modifiers != ModifierKeys.None
            : null;
        if (_services.Commands.TryExecute(chord, Context, filter))
            e.Handled = true;
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        WindowEffects.ApplyChrome(this, _services.Settings.Theme.Chrome);
        if (PresentationSource.FromVisual(this) is HwndSource source) source.AddHook(WndProc);
    }

    /// <summary>
    /// Alt+літера, яку не обробила жодна команда, Windows сприймає як мнемоніку меню і подає звуковий сигнал.
    /// Термінал уже надіслав її програмі (ESC-префікс), тож системне повідомлення поглинаємо.
    /// </summary>
    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_SYSCHAR && wParam.ToInt64() != ' ' && _activeTab?.ActivePane.Terminal.IsTerminalFocused == true)
            handled = true;
        return IntPtr.Zero;
    }

    // ───────────── Налаштування, діалоги ─────────────

    private void OnSettingsChanged(object? sender, EventArgs e)
    {
        var settings = _services.Settings.Current;
        var theme = _services.Settings.Theme;
        foreach (var tab in Tabs)
            foreach (var pane in tab.Panes)
                pane.Terminal.ApplySettings(settings, theme);
        WindowEffects.ApplyChrome(this, theme.Chrome);
    }

    public void OpenSettings()
    {
        var dialog = new SettingsWindow(_services.Settings, this) { Owner = this };
        dialog.ShowDialog();
        FocusActiveTerminal();
    }

    public void ShowCommandPalette()
    {
        var dialog = new CommandPaletteWindow(_services.Commands, Context) { Owner = this };
        var command = dialog.ShowDialog() == true ? dialog.SelectedCommand : null;
        FocusActiveTerminal();
        if (command != null && command.CanExecute(Context))
            Dispatcher.BeginInvoke(DispatcherPriority.Input, () => command.Execute(Context));
    }

    public void ShowRunExecutableDialog()
    {
        var dir = _activeTab?.ActivePane.Terminal.WorkingDirectory;
        var dialog = new RunExecutableDialog(dir) { Owner = this };
        if (dialog.ShowDialog() != true || dialog.Result is not { } spec)
        {
            FocusActiveTerminal();
            return;
        }
        switch (dialog.Target)
        {
            case RunTarget.SplitRight: SplitActive(SplitDirection.Right, spec); break;
            case RunTarget.SplitDown: SplitActive(SplitDirection.Down, spec); break;
            default: NewTab(spec); break;
        }
    }

    public void ShowAbout()
    {
        var dialog = new SettingsWindow(_services.Settings, this, SettingsPage.About) { Owner = this };
        dialog.ShowDialog();
        FocusActiveTerminal();
    }

    public void ToggleFullScreen()
    {
        if (!_fullScreen)
        {
            _restoreState = WindowState;
            _restoreStyle = WindowStyle;
            _restoreResizeMode = ResizeMode;
            _fullScreen = true;
            TabStrip.Visibility = Visibility.Collapsed;
            WindowState = WindowState.Normal;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            WindowState = WindowState.Maximized;
        }
        else
        {
            _fullScreen = false;
            TabStrip.Visibility = Visibility.Visible;
            WindowStyle = _restoreStyle;
            ResizeMode = _restoreResizeMode;
            WindowState = _restoreState;
        }
        FocusActiveTerminal();
    }

    // ───────────── Смуга вкладок ─────────────

    private void TabHeader_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is TerminalTab tab)
        {
            ActivateTab(tab);
            e.Handled = true;
        }
    }

    private void TabHeader_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not TerminalTab tab) return;
        if (e.ChangedButton == MouseButton.Middle)
        {
            CloseTab(tab);
            e.Handled = true;
        }
        else if (e.ChangedButton == MouseButton.Right)
        {
            ActivateTab(tab);
            var menu = CreateMenu();
            menu.Items.Add(CreateMenuItem("Дублювати вкладку", () => DuplicateActive(), "Ctrl+Shift+D"));
            menu.Items.Add(CreateMenuItem("Розділити праворуч", () => SplitActive(SplitDirection.Right), "Alt+Shift+="));
            menu.Items.Add(CreateMenuItem("Розділити вниз", () => SplitActive(SplitDirection.Down), "Alt+Shift+-"));
            menu.Items.Add(CreateSeparator());
            menu.Items.Add(CreateMenuItem("Закрити інші вкладки", () =>
            {
                foreach (var other in Tabs.Where(t => t != tab).ToList()) CloseTab(other);
            }, null, Tabs.Count > 1));
            menu.Items.Add(CreateMenuItem("Закрити вкладку", () => CloseTab(tab), "Ctrl+F4"));
            menu.PlacementTarget = (UIElement)sender;
            menu.Placement = PlacementMode.Bottom;
            menu.IsOpen = true;
            e.Handled = true;
        }
    }

    private void TabClose_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is TerminalTab tab) CloseTab(tab);
    }

    private void NewTabButton_Click(object sender, RoutedEventArgs e) =>
        _services.Commands.Execute("newTab", Context);

    private void SettingsButton_Click(object sender, RoutedEventArgs e) => OpenSettings();

    private void SplitRightButton_Click(object sender, RoutedEventArgs e) => SplitActive(SplitDirection.Auto);

    private void PaletteButton_Click(object sender, RoutedEventArgs e) => ShowCommandPalette();

    private void MenuButton_Click(object sender, RoutedEventArgs e)
    {
        var menu = CreateMenu();
        var profiles = ProfileCatalog.All;
        for (int i = 0; i < profiles.Count; i++)
        {
            var profile = profiles[i];
            menu.Items.Add(CreateMenuItem(profile.Name, () => NewTab(profile), i < 9 ? $"Ctrl+Shift+{i + 1}" : null));
        }
        menu.Items.Add(CreateMenuItem("Запустити файл…", ShowRunExecutableDialog, "Ctrl+Shift+O"));
        menu.Items.Add(CreateSeparator());
        menu.Items.Add(CreateMenuItem("Розділити праворуч", () => SplitActive(SplitDirection.Right), "Alt+Shift+="));
        menu.Items.Add(CreateMenuItem("Розділити вниз", () => SplitActive(SplitDirection.Down), "Alt+Shift+-"));
        menu.Items.Add(CreateMenuItem("Нове вікно", () => App.OpenWindow(null), "Ctrl+Shift+N"));
        menu.Items.Add(CreateSeparator());
        menu.Items.Add(CreateMenuItem("Палітра команд", ShowCommandPalette, "Ctrl+Shift+P"));
        menu.Items.Add(CreateMenuItem("Налаштування", OpenSettings, "Ctrl+,"));
        menu.Items.Add(CreateMenuItem("Про програму", ShowAbout, null));
        menu.PlacementTarget = MenuButton;
        menu.Placement = PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    private static ContextMenu CreateMenu()
    {
        var menu = new ContextMenu();
        if (Application.Current.TryFindResource("ChromeContextMenu") is Style style) menu.Style = style;
        return menu;
    }

    private static MenuItem CreateMenuItem(string header, Action action, string? gesture, bool enabled = true)
    {
        var item = new MenuItem { Header = header, InputGestureText = gesture ?? "", IsEnabled = enabled };
        if (Application.Current.TryFindResource("ChromeMenuItem") is Style style) item.Style = style;
        item.Click += (_, _) => action();
        return item;
    }

    private static Separator CreateSeparator()
    {
        var separator = new Separator();
        if (Application.Current.TryFindResource("ChromeSeparator") is Style style) separator.Style = style;
        return separator;
    }

    // ───────────── Перетягування файлів ─────────────

    private void OnDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    /// <summary>Як у справжньому терміналі: перетягнутий файл вставляється як шлях (у лапках, якщо є пробіли).</summary>
    private void OnDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] files || files.Length == 0) return;
        var terminal = _activeTab?.ActivePane.Terminal;
        if (terminal is null) return;
        var text = string.Join(" ", files.Select(f => f.Contains(' ') ? $"\"{f}\"" : f));
        terminal.SendUserInput(text);
        terminal.FocusTerminal();
    }

    // ───────────── Закриття ─────────────

    /// <summary>Закрити без запитання (завершення застосунку з діагностичного сценарію).</summary>
    public void SuppressCloseConfirmation() => _closingConfirmed = true;

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (_closingConfirmed || Tabs.Count <= 1 || !_services.Settings.Current.ConfirmCloseMultipleTabs) return;
        var answer = MessageBox.Show(this,
            $"Закрити всі вкладки ({Tabs.Count})? Запущені в них програми буде завершено.",
            "PS Terminal", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
        if (answer != MessageBoxResult.Yes) e.Cancel = true;
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        _services.Settings.Changed -= OnSettingsChanged;
        foreach (var tab in Tabs)
            foreach (var pane in tab.Panes)
                pane.Terminal.Close();
    }
}
