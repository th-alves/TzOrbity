using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace TzOrbity;

/// <summary>
/// Mouse de mentira das conferências ao vivo: entrega o movimento e os cliques só ao WPF da janela de teste. O ponteiro da pessoa não
/// sai do lugar, e funciona mesmo com um programa de administrador na frente (o Windows recusa mover o mouse de verdade nesse caso).
/// O que ele não prova é o caminho do Windows até a janela.
/// </summary>
sealed class FakeMouse
{
    const int Activate = 2, Enter = 0x10 | Activate, Down = 0x40, Up = 0x80;
    static readonly Assembly Core = typeof(InputManager).Assembly;
    static readonly ConstructorInfo Raw = Core.GetType("System.Windows.Input.RawMouseInputReport", true)!.GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)[0];
    static readonly ConstructorInfo Wrap = Core.GetType("System.Windows.Input.InputReportEventArgs", true)!.GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)[0];
    static readonly RoutedEvent Preview = (RoutedEvent)typeof(InputManager).GetField("PreviewInputReportEvent", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;

    readonly HwndSource _to;
    Point _at;

    public FakeMouse(Visual within) => _to = (HwndSource)PresentationSource.FromVisual(within);

    void Send(int actions, Point screen)
    {
        _at = screen;
        var p = new POINT { X = (int)Math.Round(screen.X), Y = (int)Math.Round(screen.Y) };
        ScreenToClient(_to.Handle, ref p);
        var kind = Raw.GetParameters()[3].ParameterType;
        object report = Raw.Invoke(new object[] { InputMode.Foreground, Environment.TickCount, _to, Enum.ToObject(kind, actions), p.X, p.Y, 0, IntPtr.Zero });
        var e = (InputEventArgs)Wrap.Invoke(new[] { (object)Mouse.PrimaryDevice, report });
        e.RoutedEvent = Preview;
        InputManager.Current.ProcessInput(e);
    }

    public void Move(Point screen) => Send(Enter, screen);
    public void Press() => Send(Enter | Down, _at);
    public void Release() => Send(Enter | Up, _at);
    public async Task Click(Point screen, int hold = 50) { Move(screen); await Task.Delay(30); Press(); await Task.Delay(hold); Release(); await Task.Delay(40); }
    /// <summary>A rolagem lateral do touchpad (WM_MOUSEHWHEEL), esta pela mensagem do Windows.</summary>
    public void Sideways(int delta) => SendMessage(_to.Handle, 0x20E, new IntPtr((long)delta << 16), IntPtr.Zero);

    [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
    [DllImport("user32.dll")] static extern bool ScreenToClient(IntPtr window, ref POINT p);
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr window, int message, IntPtr w, IntPtr l);
}
