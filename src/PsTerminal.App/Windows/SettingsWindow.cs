using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using PsTerminal.App.Profiles;
using PsTerminal.App.Rendering;
using PsTerminal.App.Settings;
using PsTerminal.App.Strategies;
using PsTerminal.Core.Theming;

namespace PsTerminal.App.Windows;

public enum SettingsPage { Appearance, Background, Syntax, Window, Shell, Keys, About }

/// <summary>
/// Налаштування терміналу: тема, шрифт, курсор, фон, кольори синтаксису PowerShell, розмір вікна, оболонка.
/// Працює з копією налаштувань; «Застосувати»/«OK» передають її в <see cref="SettingsService"/>,
/// який розсилає зміни всім відкритим вікнам і сесіям PowerShell.
/// </summary>
public sealed class SettingsWindow : ChromeDialog
{
    private static readonly (SettingsPage Page, string Glyph, string Title)[] PageList =
    [
        (SettingsPage.Appearance, "\uE790", "Вигляд"),
        (SettingsPage.Background, "\uE91B", "Фон"),
        (SettingsPage.Syntax, "\uE943", "Синтаксис"),
        (SettingsPage.Window, "\uE737", "Вікно"),
        (SettingsPage.Shell, "\uE756", "Оболонка"),
        (SettingsPage.Keys, "\uE765", "Клавіші"),
        (SettingsPage.About, "\uE946", "Про програму"),
    ];

    private readonly SettingsService _service;
    private readonly MainWindow? _mainWindow;
    private readonly ListBox _nav;
    private readonly ScrollViewer _content;
    private readonly Button _applyButton;
    private readonly List<Action> _previewUpdaters = new();
    private TerminalSettings _draft;
    private ThemeBundle _theme;
    private SettingsPage _page;

    public SettingsWindow(SettingsService service, MainWindow? mainWindow, SettingsPage page = SettingsPage.Appearance)
    {
        _service = service;
        _mainWindow = mainWindow;
        _draft = service.Current.Clone();
        _theme = SettingsService.BuildTheme(_draft);
        _page = page;

        Title = "Налаштування — PS Terminal";
        Width = 900;
        Height = 660;
        MinWidth = 680;
        MinHeight = 440;
        ResizeMode = ResizeMode.CanResizeWithGrip;

        _nav = new ListBox { BorderThickness = new Thickness(0), Background = Brushes.Transparent, Margin = new Thickness(8, 12, 0, 12) };
        foreach (var (p, glyph, title) in PageList)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            var icon = new TextBlock { Text = glyph, FontSize = 15, Width = 28, VerticalAlignment = VerticalAlignment.Center };
            icon.SetResourceReference(TextBlock.FontFamilyProperty, "IconFont");
            row.Children.Add(icon);
            row.Children.Add(new TextBlock { Text = title, FontSize = 13.5, VerticalAlignment = VerticalAlignment.Center });
            _nav.Items.Add(new ListBoxItem { Content = row, Tag = p, Padding = new Thickness(10, 8, 10, 8) });
        }
        _nav.SelectionChanged += (_, _) =>
        {
            if (_nav.SelectedItem is ListBoxItem { Tag: SettingsPage selected }) ShowPage(selected);
        };

        _content = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Padding = new Thickness(28, 18, 28, 18),
        };
        var contentBorder = new Border { Child = _content, CornerRadius = new CornerRadius(8, 0, 0, 0), Margin = new Thickness(8, 0, 0, 0) };
        contentBorder.SetResourceReference(Border.BackgroundProperty, "Chrome.Popup");

        _applyButton = DialogButton("Застосувати", (_, _) => Apply());
        _applyButton.IsEnabled = false;
        var resetButton = DialogButton("Скинути все", (_, _) => ResetAll());
        resetButton.Margin = new Thickness(0);
        resetButton.ToolTip = "Повернути всі налаштування до стандартних";

        var buttons = new DockPanel { Margin = new Thickness(16, 12, 16, 12), LastChildFill = false };
        DockPanel.SetDock(resetButton, Dock.Left);
        buttons.Children.Add(resetButton);
        var right = new StackPanel { Orientation = Orientation.Horizontal };
        right.Children.Add(DialogButton("OK", (_, _) => { Apply(); Close(); }, isDefault: true));
        right.Children.Add(DialogButton("Скасувати", (_, _) => Close(), isCancel: true));
        right.Children.Add(_applyButton);
        DockPanel.SetDock(right, Dock.Right);
        buttons.Children.Add(right);

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(200) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.Children.Add(_nav);
        Grid.SetColumn(contentBorder, 1);
        grid.Children.Add(contentBorder);
        Grid.SetRow(buttons, 1);
        Grid.SetColumnSpan(buttons, 2);
        grid.Children.Add(buttons);
        Content = grid;

        _nav.SelectedIndex = Array.FindIndex(PageList, x => x.Page == page);
    }

    // ───────────── Керування ─────────────

    private void ShowPage(SettingsPage page)
    {
        _page = page;
        _previewUpdaters.Clear();
        _content.Content = page switch
        {
            SettingsPage.Appearance => BuildAppearancePage(),
            SettingsPage.Background => BuildBackgroundPage(),
            SettingsPage.Syntax => BuildSyntaxPage(),
            SettingsPage.Window => BuildWindowPage(),
            SettingsPage.Shell => BuildShellPage(),
            SettingsPage.Keys => BuildKeysPage(),
            _ => BuildAboutPage(),
        };
        _content.ScrollToTop();
    }

    /// <summary>Перебудувати поточну сторінку (після зміни теми чи скидання) — не посеред обробника події.</summary>
    private void RebuildPage() => Dispatcher.BeginInvoke(DispatcherPriority.Background, () => ShowPage(_page));

    private void Changed()
    {
        _theme = SettingsService.BuildTheme(_draft);
        _applyButton.IsEnabled = true;
        foreach (var update in _previewUpdaters) update();
    }

    private void Apply()
    {
        if (!_applyButton.IsEnabled) return;
        _service.Update(_draft.Clone());
        _applyButton.IsEnabled = false;
        // Діалог сам змінює кольори разом із темою.
        ThemeMode = _service.Theme.Chrome.IsDark ? ThemeMode.Dark : ThemeMode.Light;
        Native.WindowEffects.ApplyChrome(this, _service.Theme.Chrome);
    }

    private void ResetAll()
    {
        var answer = MessageBox.Show(this, "Повернути всі налаштування до стандартних?", "PS Terminal",
            MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
        if (answer != MessageBoxResult.Yes) return;
        _draft = new TerminalSettings();
        Changed();
        RebuildPage();
    }

    // ───────────── Сторінки ─────────────

    private StackPanel BuildAppearancePage()
    {
        var page = NewPage("Вигляд", "Тема (абстрактна фабрика створює узгоджені палітру, кольори синтаксису і стиль вікна), шрифт і курсор.");

        Section(page, "Тема");
        Row(page, "Колірна тема", Combo(ThemeRegistry.All.Select(f => (f.Id, f.DisplayName)), ThemeRegistry.Get(_draft.Theme).Id, v =>
        {
            _draft.Theme = v;
            Changed();
            RebuildPage();
        }));
        page.Children.Add(BuildPaletteStrip());
        page.Children.Add(BuildPreview());

        Section(page, "Текст");
        var fonts = TerminalFont.MonospaceFamilies().ToList();
        if (!fonts.Contains(_draft.FontFamily, StringComparer.OrdinalIgnoreCase)) fonts.Insert(0, _draft.FontFamily);
        Row(page, "Шрифт", Combo(fonts.Select(f => (f, f)), _draft.FontFamily, v => { _draft.FontFamily = v; Changed(); }),
            TerminalFont.IsInstalled(_draft.FontFamily) ? null : $"Шрифт «{_draft.FontFamily}» не встановлено — використовується {TerminalFont.FallbackFamily}.");
        Row(page, "Розмір шрифту (пт)", NumberBox(_draft.FontSize, 6, 48, v => { _draft.FontSize = v; Changed(); }),
            "Ctrl+= / Ctrl+- / Ctrl+колесо миші змінюють масштаб окремої панелі.");
        Row(page, "Колір тексту", ColorField(_draft.ForegroundColor, () => _theme.Palette.Foreground, v => { _draft.ForegroundColor = v; Changed(); }));
        Row(page, "Відступ від країв (px)", NumberBox(_draft.Padding, 0, 40, v => { _draft.Padding = v; Changed(); }));

        Section(page, "Курсор");
        Row(page, "Форма курсора", Combo(new[]
        {
            (CursorStyleKind.Bar, "Вертикальна риска"),
            (CursorStyleKind.Block, "Заповнений блок"),
            (CursorStyleKind.Underline, "Підкреслення"),
            (CursorStyleKind.HollowBox, "Порожній прямокутник"),
        }, _draft.CursorStyle, v => { _draft.CursorStyle = v; Changed(); }),
            "Програми (vim, less) можуть тимчасово змінювати форму курсора послідовністю DECSCUSR.");
        Row(page, "Колір курсора", ColorField(_draft.CursorColor, () => _theme.Palette.Cursor, v => { _draft.CursorColor = v; Changed(); }));
        Row(page, "", Check("Блимання курсора", _draft.CursorBlink, v => { _draft.CursorBlink = v; Changed(); }));
        return page;
    }

    private StackPanel BuildBackgroundPage()
    {
        var page = NewPage("Фон вікна", "Суцільний колір, градієнт або зображення під текстом (стратегії фону).");
        var bg = _draft.Background;

        Section(page, "Тип фону");
        Row(page, "Фон", Combo(new[]
        {
            (BackgroundKind.Solid, "Суцільний колір"),
            (BackgroundKind.Gradient, "Градієнт"),
            (BackgroundKind.Image, "Зображення"),
        }, bg.Kind, v =>
        {
            bg.Kind = v;
            Changed();
            RebuildPage();
        }));
        Row(page, "Колір фону", ColorField(bg.Color, ThemeBackground, v => { bg.Color = v; Changed(); }),
            "Без власного кольору використовується фон теми.");

        if (bg.Kind == BackgroundKind.Gradient)
        {
            Section(page, "Градієнт");
            Row(page, "Другий колір", ColorField(bg.GradientColor, () => RgbColor.Parse("#1B2A4A"), v => { bg.GradientColor = v ?? "#1B2A4A"; Changed(); }, allowReset: false));
            Row(page, "Кут (градуси)", NumberBox(bg.GradientAngle, 0, 360, v => { bg.GradientAngle = v; Changed(); }), "0 — зліва направо, 90 — згори донизу.");
        }
        else if (bg.Kind == BackgroundKind.Image)
        {
            Section(page, "Зображення");
            Row(page, "Файл зображення", PathField(bg.ImagePath, v => { bg.ImagePath = v; Changed(); }, () =>
            {
                var dialog = new OpenFileDialog { Filter = "Зображення|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff|Усі файли|*.*" };
                return dialog.ShowDialog(this) == true ? dialog.FileName : null;
            }));
            Row(page, "Видимість зображення", SliderField(bg.ImageOpacity, 0, 1, v => { bg.ImageOpacity = v; Changed(); }, v => $"{v:P0}"),
                "Поверх зображення лежить колір фону — так текст лишається читабельним.");
            Row(page, "Масштабування", Combo(new[]
            {
                ("UniformToFill", "Заповнити (з обрізанням)"),
                ("Uniform", "Вписати"),
                ("Fill", "Розтягнути"),
                ("None", "Без масштабування"),
            }, bg.ImageStretch, v => { bg.ImageStretch = v; Changed(); }));
        }

        Section(page, "Зразок");
        page.Children.Add(BuildPreview());
        return page;
    }

    private StackPanel BuildSyntaxPage()
    {
        var page = NewPage("Кольори синтаксису PowerShell",
            "Кольори підсвітки рядка вводу (PSReadLine). Відкриті сесії PowerShell підхоплюють зміни перед наступним запрошенням — просто натисніть Enter.");
        page.Children.Add(BuildPreview());

        Section(page, "Синтаксичні конструкції");
        var defaults = _theme.Factory.CreateSyntaxScheme();
        foreach (var token in Enum.GetValues<SyntaxToken>())
        {
            var key = token.ToString();
            _draft.SyntaxColors.TryGetValue(key, out var current);
            Row(page, SyntaxColorScheme.DisplayName(token), ColorField(current, () => defaults[token].Resolve(_theme.Palette), v =>
            {
                if (v is null) _draft.SyntaxColors.Remove(key);
                else _draft.SyntaxColors[key] = v;
                Changed();
            }));
        }

        var reset = new Button { Content = "Скинути всі кольори синтаксису до теми", HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 16, 0, 0), Padding = new Thickness(12, 5, 12, 5) };
        reset.Click += (_, _) =>
        {
            _draft.SyntaxColors.Clear();
            Changed();
            RebuildPage();
        };
        page.Children.Add(reset);
        return page;
    }

    private StackPanel BuildWindowPage()
    {
        var page = NewPage("Вікно", "Розмір вікна в символах (як у справжньому терміналі) та поведінка вікна.");

        Section(page, "Розмір під час запуску");
        Row(page, "Стовпців", NumberBox(_draft.InitialColumns, 20, 500, v => { _draft.InitialColumns = (int)v; Changed(); }, integer: true));
        Row(page, "Рядків", NumberBox(_draft.InitialRows, 5, 200, v => { _draft.InitialRows = (int)v; Changed(); }, integer: true));
        if (_mainWindow != null)
        {
            var resize = new Button { Content = "Змінити розмір поточного вікна", HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(12, 5, 12, 5) };
            resize.Click += (_, _) => _mainWindow.ResizeToGrid(_draft.InitialColumns, _draft.InitialRows);
            Row(page, "", resize, "Вікно підлаштується під указану кількість стовпців і рядків поточного шрифту.");
        }
        Row(page, "", Check("Запускати розгорнутим на весь екран", _draft.StartMaximized, v => { _draft.StartMaximized = v; Changed(); }));

        Section(page, "Вкладки");
        Row(page, "", Check("Питати перед закриттям вікна з кількома вкладками", _draft.ConfirmCloseMultipleTabs, v => { _draft.ConfirmCloseMultipleTabs = v; Changed(); }));
        Row(page, "", Check("Копіювати текст одразу після виділення", _draft.CopyOnSelect, v => { _draft.CopyOnSelect = v; Changed(); }));
        Row(page, "", Check("Звуковий сигнал (BEL)", _draft.BellSound, v => { _draft.BellSound = v; Changed(); }));
        return page;
    }

    private StackPanel BuildShellPage()
    {
        var page = NewPage("Оболонка", "Що запускається в нових вкладках і як поводиться панель після завершення процесу.");

        Section(page, "Запуск");
        var profiles = new List<(string, string)> { ("", "Автоматично (PowerShell 7, якщо встановлено)") };
        profiles.AddRange(ProfileCatalog.All.Select(p => (p.Id, $"{p.Name} — {p.Executable}")));
        Row(page, "Профіль за замовчуванням", Combo(profiles, _draft.DefaultProfile ?? "", v => { _draft.DefaultProfile = v; Changed(); }));
        Row(page, "Початкова тека", PathField(_draft.StartingDirectory, v => { _draft.StartingDirectory = string.IsNullOrWhiteSpace(v) ? null : v; Changed(); }, () =>
        {
            var dialog = new OpenFolderDialog();
            return dialog.ShowDialog(this) == true ? dialog.FolderName : null;
        }), "Порожньо — тека профілю користувача.");

        Section(page, "Сесія");
        Row(page, "Рядків історії прокрутки", NumberBox(_draft.ScrollbackLines, 0, 100_000, v => { _draft.ScrollbackLines = (int)v; Changed(); }, integer: true));
        Row(page, "Після завершення процесу", Combo(new[]
        {
            (CloseOnExitMode.Graceful, "Закрити панель, якщо код виходу 0"),
            (CloseOnExitMode.Always, "Завжди закривати панель"),
            (CloseOnExitMode.Never, "Не закривати (показати код виходу)"),
        }, _draft.CloseOnExit, v => { _draft.CloseOnExit = v; Changed(); }));

        Section(page, "Файли");
        Row(page, "Налаштування", FileLink(_service.SettingsPath));
        Row(page, "Кольори для PSReadLine", FileLink(_service.SyntaxFilePath));
        return page;
    }

    private StackPanel BuildKeysPage()
    {
        var page = NewPage("Гарячі клавіші", "Кожна дія — окрема команда (патерн Command). Їх також можна виконати з палітри команд: Ctrl+Shift+P.");
        var grid = new Grid { Margin = new Thickness(0, 8, 0, 0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        int row = 0;
        foreach (var command in App.Services.Commands.All)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var title = Label(command.Title);
            title.Margin = new Thickness(0, 5, 16, 5);
            Grid.SetRow(title, row);
            grid.Children.Add(title);
            var keys = Label(command.Gestures.Count == 0 ? "—" : string.Join(",  ", command.Gestures), 12.5, dim: true);
            keys.FontFamily = new FontFamily("Cascadia Mono, Consolas");
            keys.Margin = new Thickness(0, 5, 0, 5);
            keys.TextWrapping = TextWrapping.NoWrap;
            Grid.SetRow(keys, row);
            Grid.SetColumn(keys, 1);
            grid.Children.Add(keys);
            row++;
        }
        page.Children.Add(grid);

        Section(page, "У терміналі");
        foreach (var line in new[]
        {
            "Виділення мишею — символи; подвійний клік — слово; потрійний — рядок; Alt+перетягування — прямокутний блок.",
            "Права кнопка миші: копіювати виділене або вставити, якщо виділення немає.",
            "Ctrl+колесо миші — масштаб шрифту; Shift+колесо — швидка прокрутка.",
            "Перетягніть файл у вікно, щоб вставити його шлях.",
            "Ctrl+C без виділення надсилає програмі сигнал переривання.",
        })
        {
            var tb = Label("•  " + line);
            tb.Margin = new Thickness(0, 3, 0, 3);
            page.Children.Add(tb);
        }
        return page;
    }

    private StackPanel BuildAboutPage()
    {
        var version = Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "1.0.0";
        var page = NewPage("PS Terminal " + version, "Термінал для PowerShell і консольних програм Windows: вкладки, розділення вікна, теми, підсвітка синтаксису.");

        Section(page, "Архітектура і патерни");
        foreach (var (name, text) in new[]
        {
            ("Client-Server", "PsTerminal.exe (клієнт, WPF) спілкується з PsTerminal.Server.exe через іменований канал за власним протоколом кадрів. Сервер створює псевдоконсолі (ConPTY) і запускає процеси; кожна панель — окреме з'єднання."),
            ("Bridge", "Абстракція сесії (PowerShellSession, ExecutableSession) відокремлена від реалізації консолі (ConPtyBackend, RedirectedProcessBackend); їх можна поєднувати незалежно."),
            ("Command", "Кожна дія користувача — об'єкт ITerminalCommand у реєстрі; його викликають клавіатура, меню і палітра. На сервері вхідні повідомлення теж перетворюються на команди сесії."),
            ("Interpreter", "Вивід програм — мова керуючих послідовностей VT/ANSI: парсер виділяє речення, граматика будує вирази (SGR, CSI, OSC…), а вирази інтерпретуються в контексті емулятора екрана."),
            ("Abstract Factory", "Фабрика теми створює узгоджене сімейство: палітру терміналу, схему кольорів синтаксису і стиль вікна."),
            ("Strategy", "Взаємозамінні стратегії малювання курсора (риска, блок, підкреслення, рамка) і фону (колір, градієнт, зображення)."),
        })
        {
            var tb = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 5, 0, 5) };
            var head = new Run(name + ". ") { FontWeight = FontWeights.SemiBold };
            head.SetResourceReference(TextElement.ForegroundProperty, "Chrome.Accent");
            tb.Inlines.Add(head);
            var body = new Run(text);
            body.SetResourceReference(TextElement.ForegroundProperty, "Chrome.Text");
            tb.Inlines.Add(body);
            page.Children.Add(tb);
        }

        Section(page, "Середовище");
        Row(page, "Профілі", Label(string.Join(", ", ProfileCatalog.All.Select(p => p.Name))));
        Row(page, ".NET", Label(Environment.Version.ToString()));
        Row(page, "Windows", Label(Environment.OSVersion.Version.ToString()));
        Row(page, "Журнал сервера", FileLink(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PsTerminal", "server.log")));
        return page;
    }

    // ───────────── Зразок і палітра ─────────────

    private RgbColor ThemeBackground() => _theme.Factory.CreatePalette().Background;

    private FrameworkElement BuildPaletteStrip()
    {
        var panel = new WrapPanel { Margin = new Thickness(0, 4, 0, 8) };
        void Update()
        {
            panel.Children.Clear();
            var ansi = _theme.Palette.Ansi;
            for (int i = 0; i < ansi.Count; i++)
            {
                panel.Children.Add(new Border
                {
                    Width = 26,
                    Height = 18,
                    Margin = new Thickness(0, 0, 4, 4),
                    CornerRadius = new CornerRadius(3),
                    Background = WpfColors.Brush(ansi[i]),
                    ToolTip = $"{i}: {ansi[i].ToHex()}",
                });
            }
        }
        Update();
        _previewUpdaters.Add(Update);
        return panel;
    }

    /// <summary>Живий зразок: фон, шрифт і кольори синтаксису так, як їх покаже термінал.</summary>
    private FrameworkElement BuildPreview()
    {
        var background = new Border { CornerRadius = new CornerRadius(6), ClipToBounds = true };
        var text = new TextBlock { Margin = new Thickness(14, 12, 14, 12), TextWrapping = TextWrapping.NoWrap };
        var host = new Grid { Margin = new Thickness(0, 6, 0, 10), MinHeight = 120 };
        host.Children.Add(background);
        host.Children.Add(text);
        var frame = new Border { Child = host, CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1), Margin = new Thickness(0, 4, 0, 8) };
        frame.SetResourceReference(Border.BorderBrushProperty, "Chrome.Border");
        host.Margin = new Thickness(0);

        void Update()
        {
            var palette = _theme.Palette;
            var syntax = _theme.Syntax;
            BackgroundStrategies.For(_draft.Background.Kind).Apply(background, _draft.Background, palette.Background);
            text.FontFamily = new FontFamily($"{_draft.FontFamily}, {TerminalFont.FallbackFamily}");
            text.FontSize = _draft.FontSize * 96.0 / 72.0;
            text.Inlines.Clear();

            void Add(string s, RgbColor color) => text.Inlines.Add(new Run(s) { Foreground = WpfColors.Brush(color) });
            void Tok(string s, SyntaxToken token) => Add(s, syntax[token].Resolve(palette));
            void Plain(string s) => Add(s, palette.Foreground);

            Plain("PS C:\\> ");
            Tok("Get-ChildItem", SyntaxToken.Command); Plain(" ");
            Tok("-Path", SyntaxToken.Parameter); Plain(" ");
            Tok("$HOME", SyntaxToken.Variable); Plain(" ");
            Tok("-Filter", SyntaxToken.Parameter); Plain(" ");
            Tok("'*.ps1'", SyntaxToken.String); Plain(" ");
            Tok("|", SyntaxToken.Operator);
            text.Inlines.Add(new LineBreak());
            Tok(">> ", SyntaxToken.ContinuationPrompt);
            Tok("Where-Object", SyntaxToken.Command); Plain(" { ");
            Tok("$_", SyntaxToken.Variable); Plain(".");
            Tok("Length", SyntaxToken.Member); Plain(" ");
            Tok("-gt", SyntaxToken.Operator); Plain(" ");
            Tok("1KB", SyntaxToken.Number); Plain(" }  ");
            Tok("# коментар", SyntaxToken.Comment);
            text.Inlines.Add(new LineBreak());
            Plain("PS C:\\> ");
            Tok("foreach", SyntaxToken.Keyword); Plain(" (");
            Tok("$i", SyntaxToken.Variable); Plain(" ");
            Tok("in", SyntaxToken.Keyword); Plain(" ");
            Tok("1", SyntaxToken.Number); Tok("..", SyntaxToken.Operator); Tok("3", SyntaxToken.Number); Plain(") { ");
            Tok("[int]", SyntaxToken.Type); Tok("$i", SyntaxToken.Variable); Plain(" ");
            Tok("*", SyntaxToken.Operator); Plain(" ");
            Tok("2", SyntaxToken.Number); Plain(" }");
            text.Inlines.Add(new LineBreak());
            Plain("PS C:\\> ");
            Tok("Write-Host", SyntaxToken.Command); Plain(" ");
            Tok("\"Привіт!\"", SyntaxToken.String); Plain(" ");
            Tok("\"незакритий", SyntaxToken.Error);
            text.Inlines.Add(new LineBreak());
            var sel = syntax[SyntaxToken.Selection].Resolve(palette);
            text.Inlines.Add(new Run("виділений текст") { Background = WpfColors.Brush(sel), Foreground = WpfColors.Brush(sel.Luminance > 0.5 ? new RgbColor(0, 0, 0) : new RgbColor(255, 255, 255)) });
            Plain("  ");
            var cursor = _theme.Palette.Cursor;
            text.Inlines.Add(new Run(_draft.CursorStyle == CursorStyleKind.Block ? "█" : _draft.CursorStyle == CursorStyleKind.Underline ? "_" : _draft.CursorStyle == CursorStyleKind.HollowBox ? "▯" : "▏")
                { Foreground = WpfColors.Brush(cursor) });
        }
        Update();
        _previewUpdaters.Add(Update);
        return frame;
    }

    // ───────────── Елементи форми ─────────────

    private static StackPanel NewPage(string title, string subtitle)
    {
        var page = new StackPanel { MaxWidth = 720, HorizontalAlignment = HorizontalAlignment.Left };
        page.Children.Add(Label(title, 22, weight: FontWeights.SemiBold));
        var sub = Label(subtitle, 12.5, dim: true);
        sub.Margin = new Thickness(0, 4, 0, 8);
        page.Children.Add(sub);
        return page;
    }

    private static void Section(StackPanel page, string title)
    {
        var tb = Label(title, 15, weight: FontWeights.SemiBold);
        tb.Margin = new Thickness(0, 18, 0, 6);
        page.Children.Add(tb);
    }

    private static void Row(StackPanel page, string label, FrameworkElement control, string? hint = null)
    {
        var grid = new Grid { Margin = new Thickness(0, 5, 0, 5) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(250) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var caption = Label(label);
        caption.VerticalAlignment = VerticalAlignment.Center;
        caption.Margin = new Thickness(0, 0, 12, 0);
        grid.Children.Add(caption);

        var right = new StackPanel();
        right.Children.Add(control);
        if (hint != null)
        {
            var h = Label(hint, 11.5, dim: true);
            h.Margin = new Thickness(0, 3, 0, 0);
            right.Children.Add(h);
        }
        Grid.SetColumn(right, 1);
        grid.Children.Add(right);
        if (label.Length == 0)
        {
            Grid.SetColumn(right, 0);
            Grid.SetColumnSpan(right, 2);
        }
        page.Children.Add(grid);
    }

    private static ComboBox Combo<T>(IEnumerable<(T Value, string Text)> items, T current, Action<T> onChange)
    {
        var combo = new ComboBox { MinWidth = 260, HorizontalAlignment = HorizontalAlignment.Left };
        foreach (var (value, text) in items)
        {
            var item = new ComboBoxItem { Content = text, Tag = value };
            combo.Items.Add(item);
            if (EqualityComparer<T>.Default.Equals(value, current)) combo.SelectedItem = item;
        }
        combo.SelectionChanged += (_, _) =>
        {
            if (combo.SelectedItem is ComboBoxItem { Tag: T value }) onChange(value);
        };
        return combo;
    }

    private static TextBox NumberBox(double value, double min, double max, Action<double> onChange, bool integer = false)
    {
        string Format(double v) => integer ? ((int)v).ToString(CultureInfo.CurrentCulture) : v.ToString("0.##", CultureInfo.CurrentCulture);
        var box = new TextBox { Text = Format(value), Width = 120, HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(6, 4, 6, 4) };
        bool TryRead(out double v)
        {
            var s = box.Text.Trim().Replace(',', '.');
            if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v))
            {
                v = Math.Clamp(integer ? Math.Round(v) : v, min, max);
                return true;
            }
            return false;
        }
        // Значення фіксується одразу під час введення (щоб Enter → «OK» не загубив його).
        box.TextChanged += (_, _) =>
        {
            if (TryRead(out var v)) onChange(v);
        };
        box.LostFocus += (_, _) =>
        {
            if (TryRead(out var v)) box.Text = Format(v);
        };
        box.PreviewKeyDown += (_, e) =>
        {
            if (e.Key is not (Key.Up or Key.Down) || !TryRead(out var v)) return;
            double step = integer || max - min > 50 ? 1 : 0.5;
            v = Math.Clamp(v + (e.Key == Key.Up ? step : -step), min, max);
            box.Text = Format(v);
            box.CaretIndex = box.Text.Length;
            e.Handled = true;
        };
        box.ToolTip = $"{Format(min)} … {Format(max)} (стрілки ↑↓ змінюють значення)";
        return box;
    }

    private static CheckBox Check(string text, bool value, Action<bool> onChange)
    {
        var check = new CheckBox { Content = text, IsChecked = value };
        check.Checked += (_, _) => onChange(true);
        check.Unchecked += (_, _) => onChange(false);
        return check;
    }

    private static FrameworkElement SliderField(double value, double min, double max, Action<double> onChange, Func<double, string> format)
    {
        var panel = new DockPanel { MaxWidth = 380, HorizontalAlignment = HorizontalAlignment.Left };
        var label = Label(format(value));
        label.Width = 52;
        label.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(label, Dock.Right);
        var slider = new Slider { Minimum = min, Maximum = max, Value = value, Width = 300, VerticalAlignment = VerticalAlignment.Center, SmallChange = 0.05, LargeChange = 0.1 };
        slider.ValueChanged += (_, e) =>
        {
            label.Text = format(e.NewValue);
            onChange(e.NewValue);
        };
        panel.Children.Add(label);
        panel.Children.Add(slider);
        return panel;
    }

    private FrameworkElement PathField(string? value, Action<string?> onChange, Func<string?> browse)
    {
        var panel = new DockPanel { MaxWidth = 460, HorizontalAlignment = HorizontalAlignment.Stretch };
        var box = new TextBox { Text = value ?? "", Padding = new Thickness(6, 4, 6, 4) };
        box.TextChanged += (_, _) => onChange(string.IsNullOrWhiteSpace(box.Text) ? null : box.Text.Trim());
        var button = new Button { Content = "Огляд…", Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(12, 4, 12, 4) };
        button.Click += (_, _) =>
        {
            if (browse() is { } path) box.Text = path;
        };
        DockPanel.SetDock(button, Dock.Right);
        panel.Children.Add(button);
        panel.Children.Add(box);
        return panel;
    }

    /// <summary>
    /// Вибір кольору: зразок + hex + стандартний діалог Windows. null означає «як у темі»
    /// (тоді показується колір теми, а кнопка «↺» прибирає власне значення).
    /// </summary>
    private FrameworkElement ColorField(string? value, Func<RgbColor> themeColor, Action<string?> onChange, bool allowReset = true)
    {
        string? current = value;
        var swatch = new Border { Width = 34, Height = 24, CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1), Cursor = Cursors.Hand };
        swatch.SetResourceReference(Border.BorderBrushProperty, "Chrome.Border");
        var hex = new TextBox { Width = 96, Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(6, 3, 6, 3), FontFamily = new FontFamily("Cascadia Mono, Consolas") };
        var origin = Label("", 12, dim: true);
        origin.VerticalAlignment = VerticalAlignment.Center;
        origin.Margin = new Thickness(10, 0, 0, 0);
        var reset = new Button { Content = "\uE72C", ToolTip = "Як у темі", Margin = new Thickness(6, 0, 0, 0), Padding = new Thickness(8, 4, 8, 4) };
        reset.SetResourceReference(Control.FontFamilyProperty, "IconFont");
        bool updating = false;

        void Show()
        {
            updating = true;
            var color = RgbColor.TryParse(current, out var c) ? c : themeColor();
            swatch.Background = WpfColors.Brush(color);
            hex.Text = color.ToHex();
            origin.Text = current is null ? "з теми" : "власний";
            reset.Visibility = allowReset && current != null ? Visibility.Visible : Visibility.Collapsed;
            updating = false;
        }

        void Set(string? v)
        {
            current = v;
            onChange(v);
            Show();
        }

        swatch.MouseLeftButtonUp += (_, _) =>
        {
            var start = RgbColor.TryParse(current, out var c) ? c : themeColor();
            using var dialog = new System.Windows.Forms.ColorDialog
            {
                FullOpen = true,
                AnyColor = true,
                Color = System.Drawing.Color.FromArgb(start.R, start.G, start.B),
                CustomColors = _theme.Palette.Ansi.Select(a => a.R | (a.G << 8) | (a.B << 16)).ToArray(),
            };
            if (dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK)
                Set(new RgbColor(dialog.Color.R, dialog.Color.G, dialog.Color.B).ToHex());
        };
        hex.TextChanged += (_, _) =>
        {
            if (updating) return;
            if (RgbColor.TryParse(hex.Text.Trim(), out var c))
            {
                current = c.ToHex();
                onChange(current);
                swatch.Background = WpfColors.Brush(c);
                origin.Text = "власний";
                reset.Visibility = allowReset ? Visibility.Visible : Visibility.Collapsed;
            }
        };
        hex.LostFocus += (_, _) => Show();
        reset.Click += (_, _) => Set(null);
        _previewUpdaters.Add(() =>
        {
            if (current is null && !hex.IsKeyboardFocused) Show();
        });
        Show();

        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        panel.Children.Add(swatch);
        panel.Children.Add(hex);
        panel.Children.Add(reset);
        panel.Children.Add(origin);
        return panel;
    }

    private static FrameworkElement FileLink(string path)
    {
        var tb = new TextBlock { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        var link = new Hyperlink(new Run(path)) { ToolTip = "Показати у Провіднику" };
        link.SetResourceReference(TextElement.ForegroundProperty, "Chrome.Accent");
        link.Click += (_, _) =>
        {
            try
            {
                if (File.Exists(path)) Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });
                else if (Path.GetDirectoryName(path) is { } dir && Directory.Exists(dir)) Process.Start(new ProcessStartInfo("explorer.exe", $"\"{dir}\"") { UseShellExecute = true });
            }
            catch
            {
            }
        };
        tb.Inlines.Add(link);
        return tb;
    }
}
