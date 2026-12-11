using System.Text;

namespace PsTerminal.Core.Interpreter;

/// <summary>
/// ПАТЕРН INTERPRETER — синтаксичний аналізатор «мови» керуючих послідовностей терміналу (ECMA-48 / VT100 / xterm).
/// Скінченний автомат за схемою Пола Вільямса (vt100.net/emu/dec_ansi_parser) перетворює потік символів
/// на «речення» — об'єкти-вирази <see cref="IVtExpression"/>, які потім інтерпретуються над контекстом
/// (<see cref="Terminal.TerminalEmulator"/>). Послідовність може бути розірвана між порціями даних —
/// стан автомата зберігається між викликами <see cref="Parse"/>.
/// </summary>
public sealed class VtParser
{
    private enum State
    {
        Ground,
        Escape,
        EscapeIntermediate,
        CsiEntry,
        CsiParam,
        CsiIntermediate,
        CsiIgnore,
        OscString,
        DcsString,
        IgnoreString,
    }

    private const int MaxOscLength = 16 * 1024;

    private readonly Action<IVtExpression> _emit;
    private readonly StringBuilder _print = new();
    private readonly StringBuilder _intermediates = new();
    private readonly StringBuilder _osc = new();
    private readonly List<int> _values = new();
    private readonly List<bool> _joined = new();
    private State _state = State.Ground;
    private int _current = -1;
    private bool _currentJoined;
    private bool _hasParams;
    private char _private;
    private bool _stringEscape;

    public VtParser(Action<IVtExpression> emit) => _emit = emit;

    public void Parse(ReadOnlySpan<char> input)
    {
        foreach (char c in input) Step(c);
        FlushPrint();
    }

    public void Parse(string input) => Parse(input.AsSpan());

    private void Step(char c)
    {
        switch (_state)
        {
            case State.OscString:
                StepOsc(c);
                return;
            case State.DcsString:
            case State.IgnoreString:
                StepIgnoredString(c);
                return;
        }

        if (c == '\x1b')
        {
            FlushPrint();
            EnterEscape();
            return;
        }
        if (c == '\x18' || c == '\x1a')
        {
            FlushPrint();
            _state = State.Ground;
            return;
        }

        switch (_state)
        {
            case State.Ground:
                if (c < 0x20)
                {
                    FlushPrint();
                    _emit(new ControlExpression(c));
                }
                else if (c == 0x7f || (c >= 0x80 && c <= 0x9f))
                {
                    // DEL і C1-керуючі символи ігноруються.
                }
                else
                {
                    _print.Append(c);
                }
                break;

            case State.Escape:
                if (c < 0x20) _emit(new ControlExpression(c));
                else if (c <= 0x2f)
                {
                    _intermediates.Append(c);
                    _state = State.EscapeIntermediate;
                }
                else if (c == '[')
                {
                    ClearParams();
                    _state = State.CsiEntry;
                }
                else if (c == ']')
                {
                    _osc.Clear();
                    _stringEscape = false;
                    _state = State.OscString;
                }
                else if (c == 'P')
                {
                    _stringEscape = false;
                    _state = State.DcsString;
                }
                else if (c is 'X' or '^' or '_')
                {
                    _stringEscape = false;
                    _state = State.IgnoreString;
                }
                else if (c <= 0x7e)
                {
                    _emit(VtGrammar.CreateEsc(_intermediates.ToString(), c));
                    _state = State.Ground;
                }
                else
                {
                    _state = State.Ground;
                }
                break;

            case State.EscapeIntermediate:
                if (c < 0x20) _emit(new ControlExpression(c));
                else if (c <= 0x2f) _intermediates.Append(c);
                else if (c <= 0x7e)
                {
                    _emit(VtGrammar.CreateEsc(_intermediates.ToString(), c));
                    _state = State.Ground;
                }
                else _state = State.Ground;
                break;

            case State.CsiEntry:
                if (c < 0x20) _emit(new ControlExpression(c));
                else if (c >= '<' && c <= '?')
                {
                    _private = c;
                    _state = State.CsiParam;
                }
                else if (IsParamChar(c))
                {
                    AddParamChar(c);
                    _state = State.CsiParam;
                }
                else if (c <= 0x2f)
                {
                    _intermediates.Append(c);
                    _state = State.CsiIntermediate;
                }
                else if (c >= 0x40 && c <= 0x7e) DispatchCsi(c);
                else _state = State.CsiIgnore;
                break;

            case State.CsiParam:
                if (c < 0x20) _emit(new ControlExpression(c));
                else if (IsParamChar(c)) AddParamChar(c);
                else if (c >= '<' && c <= '?') _state = State.CsiIgnore;
                else if (c <= 0x2f)
                {
                    _intermediates.Append(c);
                    _state = State.CsiIntermediate;
                }
                else if (c >= 0x40 && c <= 0x7e) DispatchCsi(c);
                else _state = State.CsiIgnore;
                break;

            case State.CsiIntermediate:
                if (c < 0x20) _emit(new ControlExpression(c));
                else if (c <= 0x2f) _intermediates.Append(c);
                else if (c <= 0x3f) _state = State.CsiIgnore;
                else if (c <= 0x7e) DispatchCsi(c);
                else _state = State.CsiIgnore;
                break;

            case State.CsiIgnore:
                if (c < 0x20) _emit(new ControlExpression(c));
                else if (c >= 0x40 && c <= 0x7e) _state = State.Ground;
                break;
        }
    }

    private void StepOsc(char c)
    {
        if (_stringEscape)
        {
            _stringEscape = false;
            _emit(new OscExpression(_osc.ToString()));
            _osc.Clear();
            EnterEscape();
            if (c == '\\')
            {
                _state = State.Ground; // ST = ESC \
                return;
            }
            Step(c);
            return;
        }
        switch (c)
        {
            case '\x07':
                _emit(new OscExpression(_osc.ToString()));
                _osc.Clear();
                _state = State.Ground;
                return;
            case '\x1b':
                _stringEscape = true;
                return;
            case '\x18':
            case '\x1a':
                _osc.Clear();
                _state = State.Ground;
                return;
        }
        if (c >= 0x20 && _osc.Length < MaxOscLength) _osc.Append(c);
    }

    private void StepIgnoredString(char c)
    {
        if (_stringEscape)
        {
            _stringEscape = false;
            EnterEscape();
            if (c == '\\')
            {
                _state = State.Ground;
                return;
            }
            Step(c);
            return;
        }
        if (c == '\x1b') _stringEscape = true;
        else if (c is '\x07' or '\x18' or '\x1a') _state = State.Ground;
    }

    private void EnterEscape()
    {
        _intermediates.Clear();
        _state = State.Escape;
    }

    private static bool IsParamChar(char c) => (c >= '0' && c <= '9') || c == ';' || c == ':';

    private void ClearParams()
    {
        _values.Clear();
        _joined.Clear();
        _intermediates.Clear();
        _current = -1;
        _currentJoined = false;
        _hasParams = false;
        _private = '\0';
    }

    private void AddParamChar(char c)
    {
        _hasParams = true;
        if (c >= '0' && c <= '9')
        {
            if (_current < 0) _current = 0;
            if (_current < 100_000) _current = _current * 10 + (c - '0');
            return;
        }
        if (_values.Count >= 64) return;
        _values.Add(_current);
        _joined.Add(_currentJoined);
        _current = -1;
        _currentJoined = c == ':';
    }

    private void DispatchCsi(char final)
    {
        if (_hasParams)
        {
            _values.Add(_current);
            _joined.Add(_currentJoined);
        }

        var groups = new List<int[]>();
        var group = new List<int>();
        for (int i = 0; i < _values.Count; i++)
        {
            if (i > 0 && !_joined[i])
            {
                groups.Add(group.ToArray());
                group.Clear();
            }
            group.Add(_values[i]);
        }
        if (group.Count > 0) groups.Add(group.ToArray());

        var parameters = groups.Count == 0 ? CsiParameters.Empty : new CsiParameters(groups.ToArray());
        _emit(VtGrammar.CreateCsi(_private, _intermediates.ToString(), final, parameters));
        _state = State.Ground;
    }

    private void FlushPrint()
    {
        if (_print.Length == 0) return;
        _emit(new PrintExpression(_print.ToString()));
        _print.Clear();
    }
}
