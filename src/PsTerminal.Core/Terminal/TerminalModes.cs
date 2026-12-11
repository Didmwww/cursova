namespace PsTerminal.Core.Terminal;

public enum MouseTrackingMode
{
    None = 0,
    X10 = 9,
    Normal = 1000,
    ButtonEvent = 1002,
    AnyEvent = 1003,
}

/// <summary>Режими терміналу, які вмикає/вимикає програма через DECSET/DECRST (CSI ? n h/l).</summary>
public sealed class TerminalModes
{
    public bool ApplicationCursorKeys { get; set; }
    public bool ApplicationKeypad { get; set; }
    public bool AutoWrap { get; set; } = true;
    public bool OriginMode { get; set; }
    public bool InsertMode { get; set; }
    public bool LineFeedNewLine { get; set; }
    public bool CursorVisible { get; set; } = true;
    public bool CursorBlink { get; set; } = true;
    public bool ReverseVideo { get; set; }
    public bool BracketedPaste { get; set; }
    public bool FocusEvents { get; set; }
    public MouseTrackingMode MouseTracking { get; set; }
    public bool SgrMouse { get; set; }

    public void Reset()
    {
        ApplicationCursorKeys = false;
        ApplicationKeypad = false;
        AutoWrap = true;
        OriginMode = false;
        InsertMode = false;
        LineFeedNewLine = false;
        CursorVisible = true;
        CursorBlink = true;
        ReverseVideo = false;
        BracketedPaste = false;
        FocusEvents = false;
        MouseTracking = MouseTrackingMode.None;
        SgrMouse = false;
    }
}
