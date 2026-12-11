using System.Windows.Input;
using PsTerminal.Core.Terminal;

namespace PsTerminal.App.TerminalView;

/// <summary>
/// Перетворення клавіш на VT-послідовності, які очікує псевдоконсоль (xterm-сумісні коди).
/// Звичайний текст надходить окремо через TextInput (підтримує розкладки, IME, мертві клавіші).
/// </summary>
public static class KeyEncoder
{
    public static string? Encode(Key key, ModifierKeys modifiers, TerminalModes modes)
    {
        bool shift = (modifiers & ModifierKeys.Shift) != 0;
        bool ctrl = (modifiers & ModifierKeys.Control) != 0;
        bool alt = (modifiers & ModifierKeys.Alt) != 0;
        int m = 1 + (shift ? 1 : 0) + (alt ? 2 : 0) + (ctrl ? 4 : 0);

        string CursorKey(char c) => m == 1 ? (modes.ApplicationCursorKeys ? "\x1bO" : "\x1b[") + c : $"\x1b[1;{m}{c}";
        string Tilde(int n) => m == 1 ? $"\x1b[{n}~" : $"\x1b[{n};{m}~";
        string Ss3(char c) => m == 1 ? "\x1bO" + c : $"\x1b[1;{m}{c}";

        switch (key)
        {
            case Key.Up: return CursorKey('A');
            case Key.Down: return CursorKey('B');
            case Key.Right: return CursorKey('C');
            case Key.Left: return CursorKey('D');
            case Key.Home: return CursorKey('H');
            case Key.End: return CursorKey('F');
            case Key.Insert: return Tilde(2);
            case Key.Delete: return Tilde(3);
            case Key.PageUp: return Tilde(5);
            case Key.PageDown: return Tilde(6);
            case Key.F1: return Ss3('P');
            case Key.F2: return Ss3('Q');
            case Key.F3: return Ss3('R');
            case Key.F4: return Ss3('S');
            case Key.F5: return Tilde(15);
            case Key.F6: return Tilde(17);
            case Key.F7: return Tilde(18);
            case Key.F8: return Tilde(19);
            case Key.F9: return Tilde(20);
            case Key.F10: return Tilde(21);
            case Key.F11: return Tilde(23);
            case Key.F12: return Tilde(24);
            case Key.Enter: return alt ? "\x1b\r" : "\r";
            case Key.Back: return ctrl ? "\x08" : alt ? "\x1b\x7f" : "\x7f";
            case Key.Tab: return shift ? "\x1b[Z" : alt ? "\x1b\t" : "\t";
            case Key.Escape: return "\x1b";
            case Key.Space when ctrl: return "\0";
            case Key.Space when alt: return "\x1b ";
        }

        if (ctrl && !alt)
        {
            if (key >= Key.A && key <= Key.Z) return ((char)(key - Key.A + 1)).ToString();
            switch (key)
            {
                case Key.OemOpenBrackets: return "\x1b";
                case Key.Oem5:
                case Key.OemBackslash: return "\x1c";
                case Key.OemCloseBrackets: return "\x1d";
                case Key.D6 when shift: return "\x1e";
                case Key.OemMinus when shift: return "\x1f";
                case Key.OemQuestion: return "\x1f";
                case Key.D2: return "\0";
            }
        }

        if (alt && !ctrl)
        {
            if (key >= Key.A && key <= Key.Z)
            {
                char c = (char)('a' + (key - Key.A));
                return "\x1b" + (shift ? char.ToUpperInvariant(c) : c);
            }
            if (key >= Key.D0 && key <= Key.D9 && !shift) return "\x1b" + (char)('0' + (key - Key.D0));
        }

        return null;
    }
}
