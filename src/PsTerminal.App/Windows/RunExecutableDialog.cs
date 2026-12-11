using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using PsTerminal.App.Profiles;

namespace PsTerminal.App.Windows;

public enum RunTarget { NewTab, SplitRight, SplitDown }

/// <summary>Діалог «Запустити файл»: виконуваний файл (.exe/.com/.bat/.cmd) або скрипт PowerShell (.ps1).</summary>
public sealed class RunExecutableDialog : ChromeDialog
{
    private readonly TextBox _file = new() { Padding = new Thickness(6, 4, 6, 4) };
    private readonly TextBox _args = new() { Padding = new Thickness(6, 4, 6, 4) };
    private readonly TextBox _dir = new() { Padding = new Thickness(6, 4, 6, 4) };
    private readonly RadioButton _newTab = new() { Content = "Нова вкладка", IsChecked = true, Margin = new Thickness(0, 0, 18, 0) };
    private readonly RadioButton _right = new() { Content = "Панель праворуч", Margin = new Thickness(0, 0, 18, 0) };
    private readonly RadioButton _down = new() { Content = "Панель знизу" };
    private readonly TextBlock _error;

    public RunExecutableDialog(string? workingDirectory)
    {
        Title = "Запустити файл";
        Width = 620;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        _dir.Text = workingDirectory ?? "";

        var root = new StackPanel { Margin = new Thickness(20, 16, 20, 16) };
        root.Children.Add(Label("Програма, скрипт або команда з PATH (наприклад, notepad, ping, D:\\tools\\app.exe, build.ps1)", 12.5, dim: true));
        root.Children.Add(Field("Файл", _file, Browse));
        root.Children.Add(Field("Аргументи", _args, null));
        root.Children.Add(Field("Робоча тека", _dir, BrowseFolder));

        var targets = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
        targets.Children.Add(_newTab);
        targets.Children.Add(_right);
        targets.Children.Add(_down);
        var where = Label("Де відкрити", 12.5, dim: true);
        where.Margin = new Thickness(0, 16, 0, 0);
        root.Children.Add(where);
        root.Children.Add(targets);

        _error = Label("", 12.5);
        _error.Foreground = System.Windows.Media.Brushes.IndianRed;
        _error.Margin = new Thickness(0, 10, 0, 0);
        _error.Visibility = Visibility.Collapsed;
        root.Children.Add(_error);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
        buttons.Children.Add(DialogButton("Запустити", (_, _) => Accept(), isDefault: true));
        buttons.Children.Add(DialogButton("Скасувати", (_, _) => Close(), isCancel: true));
        root.Children.Add(buttons);
        Content = root;
        Loaded += (_, _) => _file.Focus();
    }

    public LaunchSpec? Result { get; private set; }
    public RunTarget Target { get; private set; }

    private static FrameworkElement Field(string caption, TextBox box, Action? browse)
    {
        var panel = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
        var label = Label(caption);
        label.Width = 110;
        label.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(label, Dock.Left);
        panel.Children.Add(label);
        if (browse != null)
        {
            var button = new Button { Content = "Огляд…", Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(12, 4, 12, 4) };
            button.Click += (_, _) => browse();
            DockPanel.SetDock(button, Dock.Right);
            panel.Children.Add(button);
        }
        panel.Children.Add(box);
        return panel;
    }

    private void Browse()
    {
        var dialog = new OpenFileDialog
        {
            Title = "Виберіть програму або скрипт",
            Filter = "Програми і скрипти (*.exe;*.com;*.bat;*.cmd;*.ps1)|*.exe;*.com;*.bat;*.cmd;*.ps1|Усі файли (*.*)|*.*",
            CheckFileExists = true,
        };
        if (Directory.Exists(_dir.Text)) dialog.InitialDirectory = _dir.Text;
        if (dialog.ShowDialog(this) == true)
        {
            _file.Text = dialog.FileName;
            if (string.IsNullOrWhiteSpace(_dir.Text)) _dir.Text = Path.GetDirectoryName(dialog.FileName) ?? "";
        }
    }

    private void BrowseFolder()
    {
        var dialog = new OpenFolderDialog { Title = "Робоча тека" };
        if (Directory.Exists(_dir.Text)) dialog.InitialDirectory = _dir.Text;
        if (dialog.ShowDialog(this) == true) _dir.Text = dialog.FolderName;
    }

    private void Accept()
    {
        var input = _file.Text.Trim().Trim('"');
        if (input.Length == 0)
        {
            ShowError("Вкажіть файл для запуску.");
            return;
        }
        var path = Resolve(input, _dir.Text);
        if (path is null)
        {
            ShowError($"Файл «{input}» не знайдено ні за вказаним шляхом, ні в PATH.");
            return;
        }
        var dir = _dir.Text.Trim();
        if (dir.Length > 0 && !Directory.Exists(dir))
        {
            ShowError($"Теки «{dir}» не існує.");
            return;
        }
        var powerShell = ProfileCatalog.All.FirstOrDefault(p => p.Id == "pwsh") ?? ProfileCatalog.WindowsPowerShell;
        Result = LaunchSpec.ForFile(path, string.IsNullOrWhiteSpace(_args.Text) ? null : _args.Text.Trim(), dir.Length > 0 ? dir : null, powerShell);
        Target = _right.IsChecked == true ? RunTarget.SplitRight : _down.IsChecked == true ? RunTarget.SplitDown : RunTarget.NewTab;
        DialogResult = true;
    }

    private void ShowError(string text)
    {
        _error.Text = text;
        _error.Visibility = Visibility.Visible;
    }

    /// <summary>Шлях до файлу: абсолютний, відносно робочої теки або пошук у PATH з розширеннями PATHEXT.</summary>
    internal static string? Resolve(string input, string? workingDirectory)
    {
        var extensions = (Environment.GetEnvironmentVariable("PATHEXT") ?? ".COM;.EXE;.BAT;.CMD")
            .Split(';', StringSplitOptions.RemoveEmptyEntries).Append(".PS1").ToArray();

        IEnumerable<string> Candidates(string basePath)
        {
            yield return basePath;
            if (!Path.HasExtension(basePath))
                foreach (var ext in extensions) yield return basePath + ext.ToLowerInvariant();
        }

        try
        {
            if (Path.IsPathRooted(input))
                return Candidates(input).FirstOrDefault(File.Exists);
            if (!string.IsNullOrWhiteSpace(workingDirectory) && Directory.Exists(workingDirectory))
            {
                var local = Candidates(Path.Combine(workingDirectory, input)).FirstOrDefault(File.Exists);
                if (local != null) return Path.GetFullPath(local);
            }
            if (input.Contains('\\') || input.Contains('/')) return null;
            foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                string full;
                try { full = Path.Combine(dir.Trim(), input); } catch { continue; }
                var hit = Candidates(full).FirstOrDefault(File.Exists);
                if (hit != null) return hit;
            }
        }
        catch
        {
            // некоректний шлях
        }
        return null;
    }
}
