using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using PsTerminal.App.Commands;

namespace PsTerminal.App.Windows;

/// <summary>
/// Палітра команд (Ctrl+Shift+P): ще один ініціатор патерну Command. Показує всі доступні команди
/// з реєстру, фільтрує їх за введеним текстом і повертає вибрану — виконує її вже головне вікно.
/// </summary>
public sealed class CommandPaletteWindow : ChromeDialog
{
    private readonly CommandRegistry _registry;
    private readonly CommandContext _context;
    private readonly TextBox _filter;
    private readonly ListBox _list;
    private bool _closing;

    public CommandPaletteWindow(CommandRegistry registry, CommandContext context)
    {
        _registry = registry;
        _context = context;
        Title = "Палітра команд";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Width = 600;
        SizeToContent = SizeToContent.Height;

        _filter = new TextBox { FontSize = 14, Padding = new Thickness(8, 6, 8, 6), Margin = new Thickness(10, 10, 10, 6) };
        _filter.TextChanged += (_, _) => Refresh();
        _filter.PreviewKeyDown += OnFilterKeyDown;

        _list = new ListBox
        {
            MaxHeight = 380,
            Margin = new Thickness(6, 0, 6, 8),
            BorderThickness = new Thickness(0),
            Background = Brushes.Transparent,
            Focusable = false,
        };
        ScrollViewer.SetHorizontalScrollBarVisibility(_list, ScrollBarVisibility.Disabled);
        _list.PreviewMouseLeftButtonUp += (_, e) =>
        {
            if (ItemsControl.ContainerFromElement(_list, (DependencyObject)e.OriginalSource) is ListBoxItem) Accept();
        };

        var hint = Label("↑↓ — вибір, Enter — виконати, Esc — закрити", 11.5, dim: true);
        hint.Margin = new Thickness(12, 0, 12, 10);

        var stack = new StackPanel();
        stack.Children.Add(_filter);
        stack.Children.Add(_list);
        stack.Children.Add(hint);
        var border = new Border { Child = stack, BorderThickness = new Thickness(1) };
        border.SetResourceReference(Border.BorderBrushProperty, "Chrome.Accent");
        border.SetResourceReference(Border.BackgroundProperty, "Chrome.Popup");
        Content = border;

        Loaded += (_, _) =>
        {
            if (Owner is { } owner)
            {
                Left = owner.Left + Math.Max(0, (owner.ActualWidth - Width) / 2);
                Top = owner.Top + 70;
            }
            _filter.Focus();
        };
        Deactivated += (_, _) =>
        {
            if (!_closing) Close();
        };
        Closing += (_, _) => _closing = true;
        Refresh();
    }

    public ITerminalCommand? SelectedCommand { get; private set; }

    private void Refresh()
    {
        var words = _filter.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var items = new List<ListBoxItem>();
        foreach (var command in _registry.All)
        {
            if (command.Id == "commandPalette" || !command.CanExecute(_context)) continue;
            var haystack = command.Title + " " + command.Id;
            if (!words.All(w => haystack.Contains(w, StringComparison.CurrentCultureIgnoreCase))) continue;
            items.Add(CreateItem(command));
        }
        _list.ItemsSource = items;
        if (items.Count > 0) _list.SelectedIndex = 0;
    }

    private static ListBoxItem CreateItem(ITerminalCommand command)
    {
        var grid = new DockPanel { LastChildFill = true };
        var gestures = Label(string.Join("   ", command.Gestures), 12, dim: true);
        gestures.Margin = new Thickness(16, 0, 0, 0);
        gestures.TextWrapping = TextWrapping.NoWrap;
        DockPanel.SetDock(gestures, Dock.Right);
        grid.Children.Add(gestures);
        var title = Label(command.Title, 13.5);
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        title.TextWrapping = TextWrapping.NoWrap;
        grid.Children.Add(title);
        return new ListBoxItem { Content = grid, Tag = command, Padding = new Thickness(8, 6, 8, 6), HorizontalContentAlignment = HorizontalAlignment.Stretch };
    }

    private void OnFilterKeyDown(object sender, KeyEventArgs e)
    {
        int count = _list.Items.Count;
        switch (e.Key)
        {
            case Key.Down when count > 0:
                _list.SelectedIndex = (_list.SelectedIndex + 1) % count;
                _list.ScrollIntoView(_list.SelectedItem);
                e.Handled = true;
                break;
            case Key.Up when count > 0:
                _list.SelectedIndex = (_list.SelectedIndex - 1 + count) % count;
                _list.ScrollIntoView(_list.SelectedItem);
                e.Handled = true;
                break;
            case Key.Enter:
                Accept();
                e.Handled = true;
                break;
        }
    }

    private void Accept()
    {
        if (SelectedCommand != null || _list.SelectedItem is not ListBoxItem { Tag: ITerminalCommand command }) return;
        SelectedCommand = command;
        _closing = true;
        DialogResult = true;
    }
}
