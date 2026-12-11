using System.Text;
using System.Windows.Input;
using PsTerminal.App.Panes;
using PsTerminal.App.Profiles;
using PsTerminal.App.TerminalView;

namespace PsTerminal.App.Commands;

/// <summary>Комбінація клавіш (Ctrl+Shift+T тощо).</summary>
public readonly record struct KeyChord(Key Key, ModifierKeys Modifiers)
{
    public static KeyChord Ctrl(Key k) => new(k, ModifierKeys.Control);
    public static KeyChord CtrlShift(Key k) => new(k, ModifierKeys.Control | ModifierKeys.Shift);
    public static KeyChord CtrlAlt(Key k) => new(k, ModifierKeys.Control | ModifierKeys.Alt);
    public static KeyChord Alt(Key k) => new(k, ModifierKeys.Alt);
    public static KeyChord AltShift(Key k) => new(k, ModifierKeys.Alt | ModifierKeys.Shift);
    public static KeyChord Shift(Key k) => new(k, ModifierKeys.Shift);
    public static KeyChord None(Key k) => new(k, ModifierKeys.None);

    public override string ToString()
    {
        var sb = new StringBuilder();
        if ((Modifiers & ModifierKeys.Control) != 0) sb.Append("Ctrl+");
        if ((Modifiers & ModifierKeys.Alt) != 0) sb.Append("Alt+");
        if ((Modifiers & ModifierKeys.Shift) != 0) sb.Append("Shift+");
        sb.Append(Key switch
        {
            Key.OemPlus => "=",
            Key.OemMinus => "-",
            Key.OemComma => ",",
            Key.Add => "Num +",
            Key.Subtract => "Num -",
            >= Key.D0 and <= Key.D9 => ((char)('0' + (Key - Key.D0))).ToString(),
            Key.PageUp => "PgUp",
            Key.PageDown => "PgDn",
            Key.Return => "Enter",
            _ => Key.ToString(),
        });
        return sb.ToString();
    }
}

/// <summary>Контекст виконання команди: вікно, активна вкладка і панель.</summary>
public sealed class CommandContext(MainWindow window)
{
    public MainWindow Window { get; } = window;
    public TerminalTab? Tab => Window.ActiveTab;
    public TerminalPane? Pane => Tab?.ActivePane;
    public TerminalControl? Terminal => Pane?.Terminal;
}

/// <summary>
/// ПАТЕРН COMMAND. Кожна дія користувача — окремий об'єкт з назвою, гарячими клавішами,
/// умовою доступності та методом виконання. Ініціатори (клавіатура, меню, палітра команд)
/// не знають, що саме робить команда, — вони лише викликають Execute через реєстр.
/// </summary>
public interface ITerminalCommand
{
    string Id { get; }
    string Title { get; }
    IReadOnlyList<KeyChord> Gestures { get; }
    bool CanExecute(CommandContext context);
    void Execute(CommandContext context);
}

public abstract class TerminalCommand(string id, string title, params KeyChord[] gestures) : ITerminalCommand
{
    public string Id { get; } = id;
    public string Title { get; } = title;
    public IReadOnlyList<KeyChord> Gestures { get; } = gestures;
    public virtual bool CanExecute(CommandContext context) => true;
    public abstract void Execute(CommandContext context);
    public string GestureText => string.Join(", ", Gestures);
}

/// <summary>Команда, якій потрібна активна панель терміналу.</summary>
public abstract class PaneCommand(string id, string title, params KeyChord[] gestures) : TerminalCommand(id, title, gestures)
{
    public override bool CanExecute(CommandContext context) => context.Terminal != null;
    public sealed override void Execute(CommandContext context)
    {
        if (context.Terminal is { } t) Execute(context, t);
    }
    protected abstract void Execute(CommandContext context, TerminalControl terminal);
}

// ───────────── Вкладки і вікна ─────────────

public sealed class NewTabCommand(ShellProfile? profile, string id, string title, params KeyChord[] gestures)
    : TerminalCommand(id, title, gestures)
{
    public override void Execute(CommandContext context) =>
        context.Window.NewTab(profile ?? ProfileCatalog.GetDefault(App.Services.Settings.Current.DefaultProfile));
}

public sealed class DuplicateTabCommand() : TerminalCommand("duplicateTab", "Дублювати вкладку", KeyChord.CtrlShift(Key.D))
{
    public override bool CanExecute(CommandContext context) => context.Terminal != null;
    public override void Execute(CommandContext context) => context.Window.DuplicateActive();
}

public sealed class CloseTabCommand() : TerminalCommand("closeTab", "Закрити вкладку", KeyChord.Ctrl(Key.F4))
{
    public override bool CanExecute(CommandContext context) => context.Tab != null;
    public override void Execute(CommandContext context) => context.Window.CloseTab(context.Tab!);
}

public sealed class ClosePaneCommand() : TerminalCommand("closePane", "Закрити панель", KeyChord.CtrlShift(Key.W))
{
    public override bool CanExecute(CommandContext context) => context.Pane != null;
    public override void Execute(CommandContext context) => context.Window.ClosePane(context.Tab!, context.Pane!);
}

public sealed class NextTabCommand(int step, string id, string title, params KeyChord[] gestures) : TerminalCommand(id, title, gestures)
{
    public override bool CanExecute(CommandContext context) => context.Window.Tabs.Count > 1;
    public override void Execute(CommandContext context) => context.Window.CycleTab(step);
}

public sealed class SwitchToTabCommand(int index) : TerminalCommand($"switchToTab{index + 1}", $"Перейти до вкладки {index + 1}",
    KeyChord.CtrlAlt(Key.D1 + index))
{
    public override bool CanExecute(CommandContext context) => index < context.Window.Tabs.Count;
    public override void Execute(CommandContext context) => context.Window.ActivateTab(context.Window.Tabs[index]);
}

public sealed class NewWindowCommand() : TerminalCommand("newWindow", "Нове вікно", KeyChord.CtrlShift(Key.N))
{
    public override void Execute(CommandContext context) => App.OpenWindow(null);
}

public sealed class RunExecutableCommand() : TerminalCommand("runExecutable", "Запустити виконуваний файл…", KeyChord.CtrlShift(Key.O))
{
    public override void Execute(CommandContext context) => context.Window.ShowRunExecutableDialog();
}

// ───────────── Панелі ─────────────

public sealed class SplitPaneCommand(SplitDirection direction, string id, string title, params KeyChord[] gestures)
    : TerminalCommand(id, title, gestures)
{
    public override bool CanExecute(CommandContext context) => context.Pane != null;
    public override void Execute(CommandContext context) => context.Window.SplitActive(direction);
}

public sealed class MoveFocusCommand(FocusDirection direction, string title, Key key)
    : TerminalCommand($"moveFocus{direction}", title, KeyChord.Alt(key))
{
    public override bool CanExecute(CommandContext context) => context.Tab is { PaneCount: > 1 };
    public override void Execute(CommandContext context) => context.Window.MoveFocus(direction);
}

// ───────────── Текст і буфер ─────────────

public sealed class CopyCommand() : PaneCommand("copy", "Копіювати виділене",
    KeyChord.CtrlShift(Key.C), KeyChord.Ctrl(Key.Insert), KeyChord.Ctrl(Key.C))
{
    // Ctrl+C копіює лише коли є виділення; інакше клавіша йде в термінал як переривання (^C).
    public override bool CanExecute(CommandContext context) => context.Terminal is { HasSelection: true };

    protected override void Execute(CommandContext context, TerminalControl terminal)
    {
        terminal.Copy();
        terminal.ClearSelection();
    }
}

public sealed class PasteCommand() : PaneCommand("paste", "Вставити",
    KeyChord.CtrlShift(Key.V), KeyChord.Shift(Key.Insert), KeyChord.Ctrl(Key.V))
{
    protected override void Execute(CommandContext context, TerminalControl terminal) => terminal.Paste();
}

public sealed class SelectAllCommand() : PaneCommand("selectAll", "Виділити все", KeyChord.CtrlShift(Key.A))
{
    protected override void Execute(CommandContext context, TerminalControl terminal) => terminal.SelectAll();
}

public sealed class FindCommand() : PaneCommand("find", "Пошук у виводі", KeyChord.CtrlShift(Key.F))
{
    protected override void Execute(CommandContext context, TerminalControl terminal) => terminal.ShowSearch();
}

public sealed class ClearScrollbackCommand() : PaneCommand("clearScrollback", "Очистити історію прокрутки", KeyChord.CtrlShift(Key.K))
{
    protected override void Execute(CommandContext context, TerminalControl terminal) => terminal.ClearScrollback();
}

public sealed class ScrollCommand(int lines, bool pages, string id, string title, params KeyChord[] gestures)
    : PaneCommand(id, title, gestures)
{
    protected override void Execute(CommandContext context, TerminalControl terminal)
    {
        if (pages) terminal.ScrollPages(lines);
        else terminal.ScrollLines(lines);
    }
}

public sealed class ScrollToEdgeCommand(bool top, string id, string title, params KeyChord[] gestures) : PaneCommand(id, title, gestures)
{
    protected override void Execute(CommandContext context, TerminalControl terminal)
    {
        if (top) terminal.ScrollToTop();
        else terminal.ScrollToBottom();
    }
}

public sealed class ZoomCommand(double delta, string id, string title, params KeyChord[] gestures) : PaneCommand(id, title, gestures)
{
    protected override void Execute(CommandContext context, TerminalControl terminal) => terminal.Zoom(delta);
}

// ───────────── Вікно і налаштування ─────────────

public sealed class OpenSettingsCommand() : TerminalCommand("settings", "Налаштування", KeyChord.Ctrl(Key.OemComma))
{
    public override void Execute(CommandContext context) => context.Window.OpenSettings();
}

public sealed class CommandPaletteCommand() : TerminalCommand("commandPalette", "Палітра команд", KeyChord.CtrlShift(Key.P))
{
    public override void Execute(CommandContext context) => context.Window.ShowCommandPalette();
}

public sealed class ToggleFullScreenCommand() : TerminalCommand("fullscreen", "Повноекранний режим",
    KeyChord.None(Key.F11), KeyChord.Alt(Key.Enter))
{
    public override void Execute(CommandContext context) => context.Window.ToggleFullScreen();
}

public sealed class AboutCommand() : TerminalCommand("about", "Про програму")
{
    public override void Execute(CommandContext context) => context.Window.ShowAbout();
}

/// <summary>
/// Реєстр команд (ініціатор): зіставляє натискання клавіш з командами і виконує їх.
/// Той самий реєстр використовують меню і палітра команд.
/// </summary>
public sealed class CommandRegistry
{
    private readonly List<ITerminalCommand> _commands = new();

    public IReadOnlyList<ITerminalCommand> All => _commands;

    public void Register(ITerminalCommand command) => _commands.Add(command);

    public ITerminalCommand? Find(string id) => _commands.FirstOrDefault(c => c.Id == id);

    public bool TryExecute(KeyChord chord, CommandContext context, Func<ITerminalCommand, bool>? filter = null)
    {
        foreach (var command in _commands)
        {
            if (!command.Gestures.Contains(chord)) continue;
            if (filter != null && !filter(command)) continue;
            if (!command.CanExecute(context)) continue;
            command.Execute(context);
            return true;
        }
        return false;
    }

    public bool Execute(string id, CommandContext context)
    {
        var command = Find(id);
        if (command is null || !command.CanExecute(context)) return false;
        command.Execute(context);
        return true;
    }

    public static CommandRegistry CreateDefault()
    {
        var r = new CommandRegistry();
        r.Register(new NewTabCommand(null, "newTab", "Нова вкладка (профіль за замовчуванням)", KeyChord.CtrlShift(Key.T)));
        var profiles = ProfileCatalog.All;
        for (int i = 0; i < profiles.Count && i < 9; i++)
            r.Register(new NewTabCommand(profiles[i], $"newTab.{profiles[i].Id}", $"Нова вкладка: {profiles[i].Name}", KeyChord.CtrlShift(Key.D1 + i)));
        r.Register(new DuplicateTabCommand());
        r.Register(new RunExecutableCommand());
        r.Register(new NewWindowCommand());
        r.Register(new ClosePaneCommand());
        r.Register(new CloseTabCommand());
        r.Register(new NextTabCommand(1, "nextTab", "Наступна вкладка", KeyChord.Ctrl(Key.Tab)));
        r.Register(new NextTabCommand(-1, "prevTab", "Попередня вкладка", KeyChord.CtrlShift(Key.Tab)));
        for (int i = 0; i < 9; i++) r.Register(new SwitchToTabCommand(i));

        r.Register(new SplitPaneCommand(SplitDirection.Right, "splitRight", "Розділити праворуч", KeyChord.AltShift(Key.OemPlus), KeyChord.AltShift(Key.Add)));
        r.Register(new SplitPaneCommand(SplitDirection.Down, "splitDown", "Розділити вниз", KeyChord.AltShift(Key.OemMinus), KeyChord.AltShift(Key.Subtract)));
        r.Register(new SplitPaneCommand(SplitDirection.Auto, "splitAuto", "Розділити (автоматично)", KeyChord.AltShift(Key.D)));
        r.Register(new MoveFocusCommand(FocusDirection.Left, "Фокус на панель ліворуч", Key.Left));
        r.Register(new MoveFocusCommand(FocusDirection.Right, "Фокус на панель праворуч", Key.Right));
        r.Register(new MoveFocusCommand(FocusDirection.Up, "Фокус на панель вище", Key.Up));
        r.Register(new MoveFocusCommand(FocusDirection.Down, "Фокус на панель нижче", Key.Down));

        r.Register(new CopyCommand());
        r.Register(new PasteCommand());
        r.Register(new SelectAllCommand());
        r.Register(new FindCommand());
        r.Register(new ClearScrollbackCommand());
        r.Register(new ScrollCommand(-1, false, "scrollUp", "Прокрутити на рядок вгору", KeyChord.CtrlShift(Key.Up)));
        r.Register(new ScrollCommand(1, false, "scrollDown", "Прокрутити на рядок вниз", KeyChord.CtrlShift(Key.Down)));
        r.Register(new ScrollCommand(-1, true, "scrollPageUp", "Прокрутити на сторінку вгору", KeyChord.Shift(Key.PageUp)));
        r.Register(new ScrollCommand(1, true, "scrollPageDown", "Прокрутити на сторінку вниз", KeyChord.Shift(Key.PageDown)));
        r.Register(new ScrollToEdgeCommand(true, "scrollTop", "На початок історії", KeyChord.CtrlShift(Key.Home)));
        r.Register(new ScrollToEdgeCommand(false, "scrollBottom", "У кінець історії", KeyChord.CtrlShift(Key.End)));
        r.Register(new ZoomCommand(1, "zoomIn", "Збільшити шрифт", KeyChord.Ctrl(Key.OemPlus), KeyChord.Ctrl(Key.Add)));
        r.Register(new ZoomCommand(-1, "zoomOut", "Зменшити шрифт", KeyChord.Ctrl(Key.OemMinus), KeyChord.Ctrl(Key.Subtract)));
        r.Register(new ZoomCommand(0, "zoomReset", "Скинути розмір шрифту", KeyChord.Ctrl(Key.D0), KeyChord.Ctrl(Key.NumPad0)));

        r.Register(new OpenSettingsCommand());
        r.Register(new CommandPaletteCommand());
        r.Register(new ToggleFullScreenCommand());
        r.Register(new AboutCommand());
        return r;
    }
}
