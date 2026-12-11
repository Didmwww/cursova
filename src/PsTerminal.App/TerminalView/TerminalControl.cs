using System.IO;
using System.Media;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using PsTerminal.App.Connection;
using PsTerminal.App.Profiles;
using PsTerminal.App.Rendering;
using PsTerminal.App.Settings;
using PsTerminal.App.Strategies;
using PsTerminal.Core.Terminal;
using PsTerminal.Protocol;

namespace PsTerminal.App.TerminalView;

/// <summary>
/// Панель терміналу: емулятор + рендерер + смуга прокрутки + пошук; обробляє клавіатуру й мишу,
/// а з процесом спілкується через <see cref="TerminalConnection"/> (клієнт сервера терміналу).
/// </summary>
public sealed class TerminalControl : UserControl
{
    private enum SelectionUnit { Character, Word, Line }

    private const string WordDelimiters = " \t\"'`()[]{}<>|;,";

    private readonly SettingsService _settingsService;
    private readonly TerminalEmulator _emulator;
    private readonly TerminalCanvas _canvas;
    private readonly ScrollBar _scrollBar;
    private readonly Border _backgroundLayer;
    private readonly Border _searchPanel;
    private readonly TextBox _searchBox;
    private readonly TextBlock _searchStatus;
    private readonly DispatcherTimer _blinkTimer;
    private readonly DispatcherTimer _resizeTimer;
    private readonly List<string> _pendingInput = new();
    private readonly Action _renderAction;

    private TerminalConnection? _connection;
    private TerminalSettings _settings;
    private ICursorStyleStrategy _settingsCursor = new BarCursorStrategy();
    private ICursorStyleStrategy? _applicationCursor;
    private TerminalFont? _font;
    private double _zoom;
    private bool _started;
    private bool _closed;
    private bool _exited;
    private bool _followOutput = true;
    private long _viewTop;
    private int _renderQueued;
    private DateTime _lastBell;
    private string _appTitle = "";

    private BufferPoint? _selAnchor;
    private BufferPoint _selActive;
    private SelectionUnit _selUnit;
    private bool _selBlock;
    private bool _selecting;
    private bool _mouseReporting;
    private (int Col, int Row) _lastMouseCell = (-1, -1);
    private (BufferPoint Start, BufferPoint End)? _searchHit;

    public TerminalControl(SettingsService settingsService, LaunchSpec spec)
    {
        _settingsService = settingsService;
        _settings = settingsService.Current;
        Spec = spec;
        Title = spec.Title;
        _renderAction = Render;

        _emulator = new TerminalEmulator(_settings.InitialColumns, _settings.InitialRows, _settings.ScrollbackLines);
        _emulator.TitleChanged += t => Dispatcher.BeginInvoke(() => OnAppTitleChanged(t));
        _emulator.WorkingDirectoryChanged += _ => Dispatcher.BeginInvoke(UpdateTitle);
        _emulator.ResponseRequested += r => _connection?.SendText(r);
        _emulator.BellRang += () => Dispatcher.BeginInvoke(OnBell);
        _emulator.CursorShapeChanged += s => Dispatcher.BeginInvoke(() =>
        {
            _applicationCursor = CursorStrategies.FromDecscusr(s);
            UpdateCursorStrategy();
        });
        _emulator.BufferSwitched += () => Dispatcher.BeginInvoke(ClearSelection);

        _backgroundLayer = new Border { IsHitTestVisible = false, ClipToBounds = true };
        _canvas = new TerminalCanvas
        {
            Emulator = _emulator,
            InitialColumns = _settings.InitialColumns,
            InitialRows = _settings.InitialRows,
            Cursor = Cursors.IBeam,
        };
        _scrollBar = new ScrollBar
        {
            Orientation = Orientation.Vertical,
            Width = 10,
            Minimum = 0,
            SmallChange = 1,
            Cursor = Cursors.Arrow,
        };
        if (Application.Current.TryFindResource("TerminalScrollBar") is Style sbStyle) _scrollBar.Style = sbStyle;
        _scrollBar.Scroll += OnScrollBarScroll;

        _searchBox = new TextBox { Width = 220, VerticalContentAlignment = VerticalAlignment.Center, Padding = new Thickness(4, 2, 4, 2) };
        _searchStatus = new TextBlock { Margin = new Thickness(8, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center, MinWidth = 40 };
        _searchStatus.SetResourceReference(TextBlock.ForegroundProperty, "Chrome.TextDim");
        _searchPanel = BuildSearchPanel();

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumnSpan(_backgroundLayer, 2);
        grid.Children.Add(_backgroundLayer);
        grid.Children.Add(_canvas);
        Grid.SetColumn(_scrollBar, 1);
        grid.Children.Add(_scrollBar);
        grid.Children.Add(_searchPanel);
        Content = grid;
        Focusable = false;

        _canvas.PreviewKeyDown += OnCanvasKeyDown;
        _canvas.TextInput += OnCanvasTextInput;
        _canvas.MouseDown += OnCanvasMouseDown;
        _canvas.MouseMove += OnCanvasMouseMove;
        _canvas.MouseUp += OnCanvasMouseUp;
        _canvas.MouseWheel += OnCanvasMouseWheel;
        _canvas.GotKeyboardFocus += (_, _) => OnFocusChanged(true);
        _canvas.LostKeyboardFocus += (_, _) => OnFocusChanged(false);
        _canvas.SizeChanged += (_, _) => RecalculateGrid();
        IsVisibleChanged += (_, _) => RecalculateGrid();

        _blinkTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(530) };
        _blinkTimer.Tick += (_, _) => BlinkTick();
        _resizeTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(60) };
        _resizeTimer.Tick += (_, _) =>
        {
            _resizeTimer.Stop();
            _connection?.Resize(_emulator.Columns, _emulator.Rows);
        };

        Loaded += OnLoaded;
        ApplySettings(_settings, _settingsService.Theme);
    }

    public LaunchSpec Spec { get; }
    public string Title { get; private set; }
    public string? WorkingDirectory => _emulator.WorkingDirectory ?? Spec.WorkingDirectory;
    public bool HasSelection => CurrentSelection() is not null;
    public bool IsExited => _exited;
    public TerminalEmulator Emulator => _emulator;

    public event EventHandler? TitleChanged;
    public event EventHandler? CloseRequested;
    public event EventHandler? Activated;

    // ───────────── Життєвий цикл сесії ─────────────

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_started) return;
        _started = true;
        RebuildFont();
        _ = StartSessionAsync();
    }

    private async Task StartSessionAsync()
    {
        var request = new SessionRequest
        {
            Kind = Spec.Kind,
            Executable = Spec.Executable,
            Arguments = Spec.Arguments,
            StartupCommand = Spec.StartupCommand,
            WorkingDirectory = Spec.WorkingDirectory ?? _settings.StartingDirectory,
            Columns = _emulator.Columns,
            Rows = _emulator.Rows,
            Environment = { ["PSTERMINAL_SYNTAX_FILE"] = _settingsService.SyntaxFilePath },
        };

        try
        {
            var connection = await TerminalConnection.OpenAsync(request, CancellationToken.None);
            if (_closed)
            {
                connection.Dispose();
                return;
            }
            connection.OutputReceived += data =>
            {
                _emulator.Feed(data.Span);
                RequestRender();
            };
            connection.Exited += code => Dispatcher.BeginInvoke(() => OnProcessExited(code));
            connection.Disconnected += reason => Dispatcher.BeginInvoke(() => OnDisconnected(reason));
            _connection = connection;
            connection.Start();

            if (_emulator.Columns != request.Columns || _emulator.Rows != request.Rows)
                connection.Resize(_emulator.Columns, _emulator.Rows);
            foreach (var pending in _pendingInput) connection.SendText(pending);
            _pendingInput.Clear();
        }
        catch (Exception ex)
        {
            _exited = true;
            WriteLocal($"\x1b[91mНе вдалося запустити сесію: {ex.Message}\x1b[0m\r\n" +
                       "\x1b[90mНатисніть Enter, щоб закрити панель.\x1b[0m");
        }
    }

    private void OnProcessExited(int code)
    {
        if (_closed) return;
        _exited = true;
        _connection?.Dispose();
        _connection = null;
        var mode = Spec.CloseOnExit ?? _settings.CloseOnExit;
        if (mode == CloseOnExitMode.Always || (mode == CloseOnExitMode.Graceful && code == 0))
        {
            CloseRequested?.Invoke(this, EventArgs.Empty);
            return;
        }
        WriteLocal($"\r\n\x1b[0m\x1b[90m[Процес завершився з кодом {code}. Натисніть Enter, щоб закрити панель.]\x1b[0m");
    }

    private void OnDisconnected(string reason)
    {
        if (_closed || _exited) return;
        _exited = true;
        _connection = null;
        WriteLocal($"\r\n\x1b[0m\x1b[91m[З'єднання з сервером терміналу втрачено: {reason}]\x1b[0m\r\n" +
                   "\x1b[90mНатисніть Enter, щоб закрити панель.\x1b[0m");
    }

    /// <summary>Закрити панель: завершити сесію на сервері.</summary>
    public void Close()
    {
        if (_closed) return;
        _closed = true;
        _blinkTimer.Stop();
        _resizeTimer.Stop();
        _connection?.Dispose();
        _connection = null;
    }

    private void WriteLocal(string text)
    {
        _emulator.FeedText(text);
        _followOutput = true;
        RequestRender();
    }

    // ───────────── Налаштування ─────────────

    public void ApplySettings(TerminalSettings settings, ThemeBundle theme)
    {
        _settings = settings;
        _canvas.Palette = theme.Palette;
        _canvas.ContentPadding = settings.Padding;
        _settingsCursor = CursorStrategies.FromSettings(settings.CursorStyle);
        UpdateCursorStrategy();
        BackgroundStrategies.For(settings.Background.Kind).Apply(_backgroundLayer, settings.Background, theme.Palette.Background);
        if (_emulator.ScrollbackCapacity != settings.ScrollbackLines) _emulator.SetScrollbackCapacity(settings.ScrollbackLines);
        RebuildFont();
        _blinkTimer.Stop();
        if (settings.CursorBlink) _blinkTimer.Start();
        _canvas.CursorBlinkOn = true;
        RequestRender();
    }

    private void UpdateCursorStrategy()
    {
        _canvas.CursorStrategy = _applicationCursor ?? _settingsCursor;
        RequestRender();
    }

    private void RebuildFont()
    {
        double ppd = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        double size = Math.Clamp(_settings.FontSize + _zoom, 5, 72);
        try
        {
            _font = new TerminalFont(_settings.FontFamily, size, ppd);
        }
        catch
        {
            _font = new TerminalFont(TerminalFont.FallbackFamily, size, ppd);
        }
        _canvas.Font = _font;
        RecalculateGrid();
    }

    /// <summary>Масштаб шрифту панелі: +1/-1 пункт, 0 — скинути.</summary>
    public void Zoom(double deltaPoints)
    {
        _zoom = deltaPoints == 0 ? 0 : Math.Clamp(_zoom + deltaPoints, -8, 36);
        RebuildFont();
        RequestRender();
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        RebuildFont();
    }

    // ───────────── Розмір і відображення ─────────────

    /// <summary>Розмір сітки в пікселях для заданої кількості стовпців і рядків (для зміни розміру вікна).</summary>
    public Size MeasureGrid(int columns, int rows)
    {
        var font = _font ?? new TerminalFont(_settings.FontFamily, _settings.FontSize, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        return new Size(columns * font.CellWidth + 2 * _settings.Padding + _scrollBar.Width, rows * font.CellHeight + 2 * _settings.Padding);
    }

    private void RecalculateGrid()
    {
        if (_font is null || !IsVisible) return;
        double w = _canvas.ActualWidth, h = _canvas.ActualHeight;
        if (w < 1 || h < 1) return;
        double pad = _settings.Padding;
        int cols = Math.Max(2, (int)Math.Floor((w - 2 * pad) / _font.CellWidth));
        int rows = Math.Max(1, (int)Math.Floor((h - 2 * pad) / _font.CellHeight));
        if (cols == _emulator.Columns && rows == _emulator.Rows) return;
        _emulator.Resize(cols, rows);
        if (_connection != null)
        {
            _resizeTimer.Stop();
            _resizeTimer.Start();
        }
        RequestRender();
    }

    /// <summary>Безпечно з будь-якого потоку: об'єднує часті запити в одне перемальовування.</summary>
    public void RequestRender()
    {
        if (Interlocked.Exchange(ref _renderQueued, 1) == 0)
            Dispatcher.BeginInvoke(DispatcherPriority.Render, _renderAction);
    }

    private void Render()
    {
        Interlocked.Exchange(ref _renderQueued, 0);
        long historyStart, screenTop;
        int historyCount, rows;
        bool alt;
        lock (_emulator.SyncRoot)
        {
            historyStart = _emulator.HistoryStart;
            historyCount = _emulator.HistoryCount;
            screenTop = _emulator.ScreenTop;
            rows = _emulator.Rows;
            alt = _emulator.IsAlternateScreen;
        }
        if (alt || _followOutput) _viewTop = screenTop;
        _viewTop = Math.Clamp(_viewTop, historyStart, screenTop);
        if (_viewTop >= screenTop) _followOutput = true;

        _scrollBar.Maximum = historyCount;
        _scrollBar.ViewportSize = rows;
        _scrollBar.LargeChange = Math.Max(1, rows - 1);
        _scrollBar.Value = _viewTop - historyStart;
        _scrollBar.IsEnabled = !alt && historyCount > 0;

        _canvas.ViewTop = _viewTop;
        _canvas.Selection = CurrentSelection();
        _canvas.Highlight = _searchHit is { } hit ? new SelectionSpan(hit.Start, hit.End, false) : null;
        _canvas.InvalidateVisual();
    }

    private void ScrollViewBy(long lines)
    {
        long historyStart, screenTop;
        lock (_emulator.SyncRoot)
        {
            historyStart = _emulator.HistoryStart;
            screenTop = _emulator.ScreenTop;
        }
        long current = _followOutput ? screenTop : _viewTop;
        _viewTop = Math.Clamp(current + lines, historyStart, screenTop);
        _followOutput = _viewTop >= screenTop;
        RequestRender();
    }

    public void ScrollLines(int lines) => ScrollViewBy(lines);
    public void ScrollPages(int pages) => ScrollViewBy((long)pages * Math.Max(1, _emulator.Rows - 1));

    public void ScrollToTop()
    {
        lock (_emulator.SyncRoot) _viewTop = _emulator.HistoryStart;
        _followOutput = false;
        RequestRender();
    }

    public void ScrollToBottom()
    {
        _followOutput = true;
        RequestRender();
    }

    private void OnScrollBarScroll(object sender, ScrollEventArgs e)
    {
        long historyStart = _emulator.HistoryStart;
        _viewTop = historyStart + (long)Math.Round(_scrollBar.Value);
        _followOutput = _scrollBar.Value >= _scrollBar.Maximum - 0.5;
        RequestRender();
    }

    public void ClearScrollback()
    {
        _emulator.ClearScrollback();
        ClearSelection();
        _followOutput = true;
        RequestRender();
    }

    // ───────────── Клавіатура ─────────────

    public void FocusTerminal()
    {
        _canvas.Focus();
        Keyboard.Focus(_canvas);
    }

    public bool IsTerminalFocused => _canvas.IsKeyboardFocused;

    /// <summary>Елемент, що приймає клавіатурне введення (для діагностичних сценаріїв).</summary>
    internal UIElement InputElement => _canvas;

    private void OnCanvasKeyDown(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key is Key.ImeProcessed or Key.DeadCharProcessed or Key.None) return;
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin)
            return;
        // Alt+F4 (закрити вікно) і Alt+Space (системне меню) лишаємо Windows, як у справжньому терміналі.
        if (Keyboard.Modifiers == ModifierKeys.Alt && key is Key.F4 or Key.Space)
            return;

        if (_exited)
        {
            if (key == Key.Enter) CloseRequested?.Invoke(this, EventArgs.Empty);
            e.Handled = true;
            return;
        }

        var sequence = KeyEncoder.Encode(key, Keyboard.Modifiers, _emulator.Modes);
        if (sequence != null)
        {
            SendUserInput(sequence);
            e.Handled = true;
        }
    }

    private void OnCanvasTextInput(object sender, TextCompositionEventArgs e)
    {
        if (_exited) return;
        var text = string.IsNullOrEmpty(e.Text) ? e.SystemText : e.Text;
        if (string.IsNullOrEmpty(text)) return;
        var sb = new StringBuilder(text.Length);
        foreach (char c in text)
            if (c >= ' ' && c != '\x7f') sb.Append(c);
        if (sb.Length > 0) SendUserInput(sb.ToString());
        e.Handled = true;
    }

    /// <summary>Надіслати текст у сесію як введення користувача.</summary>
    public void SendUserInput(string text)
    {
        if (_selAnchor != null) ClearSelection();
        _followOutput = true;
        _canvas.CursorBlinkOn = true;
        Send(text);
        RequestRender();
    }

    private void Send(string text)
    {
        if (_connection != null) _connection.SendText(text);
        else if (!_exited) _pendingInput.Add(text);
    }

    private void OnFocusChanged(bool focused)
    {
        _canvas.IsActive = focused;
        _canvas.CursorBlinkOn = true;
        if (focused) Activated?.Invoke(this, EventArgs.Empty);
        if (_emulator.Modes.FocusEvents && _connection != null) _connection.SendText(focused ? "\x1b[I" : "\x1b[O");
        RequestRender();
    }

    private void BlinkTick()
    {
        bool blink = _settings.CursorBlink && _emulator.Modes.CursorBlink && _canvas.IsActive;
        bool next = !blink || !_canvas.CursorBlinkOn;
        if (next != _canvas.CursorBlinkOn)
        {
            _canvas.CursorBlinkOn = next;
            _canvas.InvalidateVisual();
        }
    }

    private void OnBell()
    {
        if (!_settings.BellSound || (DateTime.UtcNow - _lastBell).TotalMilliseconds < 300) return;
        _lastBell = DateTime.UtcNow;
        SystemSounds.Beep.Play();
    }

    private void OnAppTitleChanged(string title)
    {
        _appTitle = title;
        UpdateTitle();
    }

    private void UpdateTitle()
    {
        string title = _appTitle;
        // ConPTY спочатку ставить заголовком повний шлях до exe — показуємо назву профілю.
        if (string.IsNullOrWhiteSpace(title) || title.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || (title.Contains(":\\") && File.Exists(title)))
            title = Spec.Title;
        ToolTip = WorkingDirectory;
        if (title == Title) return;
        Title = title;
        TitleChanged?.Invoke(this, EventArgs.Empty);
    }

    // ───────────── Буфер обміну ─────────────

    public bool Copy()
    {
        var span = CurrentSelection();
        if (span is null) return false;
        var text = _emulator.GetText(span.Value.Start, span.Value.End, span.Value.Block);
        for (int attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                Clipboard.SetDataObject(text, true);
                return true;
            }
            catch
            {
                Thread.Sleep(30);
            }
        }
        return false;
    }

    public void Paste()
    {
        string? text = null;
        for (int attempt = 0; attempt < 5 && text is null; attempt++)
        {
            try
            {
                text = Clipboard.ContainsText() ? Clipboard.GetText() : "";
            }
            catch
            {
                Thread.Sleep(30);
            }
        }
        if (string.IsNullOrEmpty(text)) return;
        text = text.Replace("\r\n", "\r").Replace('\n', '\r');
        if (_emulator.Modes.BracketedPaste)
            text = "\x1b[200~" + text.Replace("\x1b", "") + "\x1b[201~";
        SendUserInput(text);
    }

    public void SelectAll()
    {
        lock (_emulator.SyncRoot)
        {
            _selAnchor = new BufferPoint(_emulator.HistoryStart, 0);
            _selActive = new BufferPoint(_emulator.ScreenTop + _emulator.Rows - 1, _emulator.Columns - 1);
        }
        _selUnit = SelectionUnit.Character;
        _selBlock = false;
        RequestRender();
    }

    public void ClearSelection()
    {
        _selAnchor = null;
        _selecting = false;
        RequestRender();
    }

    private SelectionSpan? CurrentSelection()
    {
        if (_selAnchor is not { } anchor) return null;
        var active = _selActive;
        if (_selUnit == SelectionUnit.Character && anchor == active) return null;
        var start = anchor < active ? anchor : active;
        var end = anchor < active ? active : anchor;
        if (_selBlock) return new SelectionSpan(start, end, true);
        switch (_selUnit)
        {
            case SelectionUnit.Word:
                start = new BufferPoint(start.Line, WordBoundary(start, -1));
                end = new BufferPoint(end.Line, WordBoundary(end, +1));
                break;
            case SelectionUnit.Line:
                start = new BufferPoint(start.Line, 0);
                end = new BufferPoint(end.Line, _emulator.Columns - 1);
                break;
        }
        return new SelectionSpan(start, end, false);
    }

    private int WordBoundary(BufferPoint p, int direction)
    {
        lock (_emulator.SyncRoot)
        {
            var line = _emulator.GetLine(p.Line);
            if (line is null) return p.Column;
            var cells = line.Cells;
            int x = Math.Clamp(p.Column, 0, cells.Length - 1);
            bool IsWord(int i) => cells[i].Rune > ' ' && WordDelimiters.IndexOf((char)Math.Min(cells[i].Rune, 0xFFFF)) < 0;
            bool kind = IsWord(x);
            while (x + direction >= 0 && x + direction < cells.Length && IsWord(x + direction) == kind) x += direction;
            return x;
        }
    }

    // ───────────── Миша ─────────────

    private (BufferPoint Point, int Col, int Row) PointAt(Point p)
    {
        int cols = _emulator.Columns, rows = _emulator.Rows;
        var (col, row) = _canvas.HitTestCell(p, cols, rows);
        return (new BufferPoint(_viewTop + row, col), col, row);
    }

    private bool MouseReportingActive =>
        _emulator.Modes.MouseTracking != MouseTrackingMode.None && (Keyboard.Modifiers & ModifierKeys.Shift) == 0 && _connection != null;

    private void OnCanvasMouseDown(object sender, MouseButtonEventArgs e)
    {
        FocusTerminal();
        var pos = e.GetPosition(_canvas);
        var (point, col, row) = PointAt(pos);

        if (MouseReportingActive)
        {
            int button = e.ChangedButton switch { MouseButton.Left => 0, MouseButton.Middle => 1, MouseButton.Right => 2, _ => -1 };
            if (button >= 0)
            {
                SendMouse(button, false, col, row, false);
                _mouseReporting = true;
                _canvas.CaptureMouse();
                e.Handled = true;
            }
            return;
        }

        if (e.ChangedButton != MouseButton.Left) return;
        _selBlock = (Keyboard.Modifiers & ModifierKeys.Alt) != 0;
        if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0 && _selAnchor != null && e.ClickCount == 1)
        {
            _selActive = point;
        }
        else
        {
            _selAnchor = point;
            _selActive = point;
            _selUnit = e.ClickCount switch { 2 => SelectionUnit.Word, >= 3 => SelectionUnit.Line, _ => SelectionUnit.Character };
        }
        _searchHit = null;
        _selecting = true;
        _canvas.CaptureMouse();
        RequestRender();
        e.Handled = true;
    }

    private void OnCanvasMouseMove(object sender, MouseEventArgs e)
    {
        var pos = e.GetPosition(_canvas);
        if (_mouseReporting || (MouseReportingActive && _emulator.Modes.MouseTracking == MouseTrackingMode.AnyEvent))
        {
            var (_, col, row) = PointAt(pos);
            if ((col, row) == _lastMouseCell) return;
            _lastMouseCell = (col, row);
            int button = e.LeftButton == MouseButtonState.Pressed ? 0
                : e.MiddleButton == MouseButtonState.Pressed ? 1
                : e.RightButton == MouseButtonState.Pressed ? 2 : 3;
            if (_emulator.Modes.MouseTracking is MouseTrackingMode.ButtonEvent or MouseTrackingMode.AnyEvent)
                SendMouse(button, false, col, row, true);
            return;
        }

        if (!_selecting || e.LeftButton != MouseButtonState.Pressed) return;
        if (pos.Y < 0) ScrollViewBy(-1);
        else if (pos.Y > _canvas.ActualHeight) ScrollViewBy(1);
        var (point, _, _) = PointAt(pos);
        if (pos.X > _canvas.ActualWidth - _settings.Padding) point = point with { Column = _emulator.Columns - 1 };
        if (point != _selActive)
        {
            _selActive = point;
            RequestRender();
        }
    }

    private void OnCanvasMouseUp(object sender, MouseButtonEventArgs e)
    {
        var pos = e.GetPosition(_canvas);
        if (_mouseReporting)
        {
            var (_, col, row) = PointAt(pos);
            int button = e.ChangedButton switch { MouseButton.Left => 0, MouseButton.Middle => 1, MouseButton.Right => 2, _ => 0 };
            SendMouse(button, true, col, row, false);
            _mouseReporting = false;
            _canvas.ReleaseMouseCapture();
            e.Handled = true;
            return;
        }

        if (e.ChangedButton == MouseButton.Left && _selecting)
        {
            _selecting = false;
            _canvas.ReleaseMouseCapture();
            if (CurrentSelection() is null) ClearSelection();
            else if (_settings.CopyOnSelect) Copy();
            e.Handled = true;
        }
        else if (e.ChangedButton == MouseButton.Right)
        {
            // Як у класичній консолі Windows: є виділення — копіювати, немає — вставити.
            if (HasSelection)
            {
                Copy();
                ClearSelection();
            }
            else
            {
                Paste();
            }
            e.Handled = true;
        }
    }

    private void OnCanvasMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if ((Keyboard.Modifiers & ModifierKeys.Control) != 0)
        {
            Zoom(e.Delta > 0 ? 1 : -1);
            e.Handled = true;
            return;
        }
        int notches = Math.Max(1, Math.Abs(e.Delta) / 120);
        bool up = e.Delta > 0;
        if (MouseReportingActive)
        {
            var (_, col, row) = PointAt(e.GetPosition(_canvas));
            for (int i = 0; i < notches; i++) SendMouse(up ? 64 : 65, false, col, row, false);
        }
        else if (_emulator.IsAlternateScreen)
        {
            // Повноекранні програми без підтримки миші: колесо = стрілки.
            var seq = _emulator.Modes.ApplicationCursorKeys ? (up ? "\x1bOA" : "\x1bOB") : (up ? "\x1b[A" : "\x1b[B");
            Send(string.Concat(Enumerable.Repeat(seq, notches * 3)));
        }
        else
        {
            // Shift+колесо — прокрутка сторінками.
            int step = (Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? Math.Max(1, _emulator.Rows - 1) : SystemParameters.WheelScrollLines;
            ScrollViewBy((up ? -1 : 1) * notches * step);
        }
        e.Handled = true;
    }

    private void SendMouse(int button, bool release, int col, int row, bool motion)
    {
        if (_connection is null) return;
        int cb = button;
        if (motion) cb += 32;
        var mods = Keyboard.Modifiers;
        if ((mods & ModifierKeys.Shift) != 0) cb += 4;
        if ((mods & ModifierKeys.Alt) != 0) cb += 8;
        if ((mods & ModifierKeys.Control) != 0) cb += 16;
        if (_emulator.Modes.SgrMouse)
        {
            _connection.SendText($"\x1b[<{cb};{col + 1};{row + 1}{(release ? 'm' : 'M')}");
        }
        else
        {
            if (release) cb = 3 | (cb & 0x1C);
            if (col + 33 > 255 || row + 33 > 255) return;
            _connection.SendText($"\x1b[M{(char)(32 + cb)}{(char)(33 + col)}{(char)(33 + row)}");
        }
    }

    // ───────────── Пошук ─────────────

    private Border BuildSearchPanel()
    {
        Button MakeButton(string text, string tip, RoutedEventHandler click)
        {
            var b = new Button { Content = text, ToolTip = tip, Width = 28, Height = 26, Margin = new Thickness(2, 0, 0, 0) };
            if (Application.Current.TryFindResource("ChromeButton") is Style s) b.Style = s;
            b.Click += click;
            return b;
        }

        _searchBox.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                FindNext((Keyboard.Modifiers & ModifierKeys.Shift) == 0);
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                HideSearch();
                e.Handled = true;
            }
        };
        _searchBox.TextChanged += (_, _) =>
        {
            _searchHit = null;
            _searchStatus.Text = "";
            RequestRender();
        };

        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        panel.Children.Add(_searchBox);
        panel.Children.Add(_searchStatus);
        panel.Children.Add(MakeButton("↑", "Шукати вище (Enter)", (_, _) => FindNext(true)));
        panel.Children.Add(MakeButton("↓", "Шукати нижче (Shift+Enter)", (_, _) => FindNext(false)));
        panel.Children.Add(MakeButton("✕", "Закрити (Esc)", (_, _) => HideSearch()));

        var border = new Border
        {
            Child = panel,
            Padding = new Thickness(6),
            Margin = new Thickness(0, 8, 24, 0),
            CornerRadius = new CornerRadius(6),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Visibility = Visibility.Collapsed,
            BorderThickness = new Thickness(1),
        };
        border.SetResourceReference(Border.BackgroundProperty, "Chrome.Popup");
        border.SetResourceReference(Border.BorderBrushProperty, "Chrome.Border");
        Grid.SetColumnSpan(border, 2);
        return border;
    }

    public void ShowSearch()
    {
        _searchPanel.Visibility = Visibility.Visible;
        if (CurrentSelection() is { } s && s.Start.Line == s.End.Line)
            _searchBox.Text = _emulator.GetText(s.Start, s.End);
        _searchBox.Focus();
        _searchBox.SelectAll();
    }

    public void HideSearch()
    {
        _searchPanel.Visibility = Visibility.Collapsed;
        _searchHit = null;
        RequestRender();
        FocusTerminal();
    }

    private void FindNext(bool backwards)
    {
        var query = _searchBox.Text;
        if (string.IsNullOrEmpty(query)) return;
        BufferPoint from;
        if (_searchHit is { } prev) from = backwards ? prev.Start : prev.End;
        else
        {
            lock (_emulator.SyncRoot)
                from = backwards
                    ? new BufferPoint(_emulator.ScreenTop + _emulator.Rows - 1, _emulator.Columns)
                    : new BufferPoint(_emulator.HistoryStart, -1);
        }
        var hit = _emulator.Find(query, from, backwards);
        if (hit is null)
        {
            _searchStatus.Text = "немає";
            _searchHit = null;
            RequestRender();
            return;
        }
        _searchHit = hit;
        _searchStatus.Text = "";
        long screenTop, historyStart;
        int rows;
        lock (_emulator.SyncRoot)
        {
            screenTop = _emulator.ScreenTop;
            historyStart = _emulator.HistoryStart;
            rows = _emulator.Rows;
        }
        long viewTop = _followOutput ? screenTop : _viewTop;
        if (hit.Value.Start.Line < viewTop || hit.Value.Start.Line >= viewTop + rows)
        {
            _viewTop = Math.Clamp(hit.Value.Start.Line - rows / 2, historyStart, screenTop);
            _followOutput = _viewTop >= screenTop;
        }
        RequestRender();
    }
}
