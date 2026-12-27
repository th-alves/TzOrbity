using System.Windows;
using System.Windows.Input;

namespace TzOrbity;

public partial class IslandWindow
{
    // ---------------- Esc: a volta rápida ao Início ----------------
    // Quem abre a ilha com o mouse não dá o teclado a ela: o Esc iria para o programa de baixo. Com o ponteiro sobre a
    // ilha, fora do Início, ela pede a tecla ao Windows; saiu o ponteiro, a tecla volta a ser de todos.

    const int EscapeKey = 7;
    bool _escapeOn;
    /// <summary>Sessão de teste não registra atalhos; o ensaio do Esc (--escape) liga este.</summary>
    internal bool EscapeInTest { get; init; }
    internal bool EscapeHeld => _escapeOn;
    internal Point? TestPointer { get; set; }

    /// <summary>
    /// A ilha pode ficar com o Esc agora? <paramref name="typing"/>: ela já tem o teclado, e a tecla chega sozinha.
    /// <paramref name="busy"/>: arrasto, menu ou paleta, em que o Esc quer dizer outra coisa.
    /// </summary>
    internal static bool WantsEscape(bool open, bool awayFromHome, bool pointer, bool typing, bool busy) => open && awayFromHome && pointer && !typing && !busy;

    bool AwayFromHome => _pageId != null && _pageId != "home" && S.IsOn("home");

    // O WPF pode manter o foco lógico de um controle quando outra janela já tem o teclado.
    // Uma janela WS_EX_NOACTIVATE não recebe KeyDown só porque o botão parece focado.
    bool HasEscapeFocus
    {
        get
        {
            var foreground = Native.GetForegroundWindow();
            // Durante uma troca o Windows pode ainda não informar a janela da frente.
            return foreground == IntPtr.Zero ? IsActive : foreground == _hwnd && (IsActive || IsKeyboardFocusWithin);
        }
    }
    bool EscapeBusy => _held != null || _hotkeysPaused || _palette.Visibility == Visibility.Visible
        || _island.ContextMenu?.IsOpen == true || Mouse.Captured != null;
    bool EscapeTarget => _st == St.Expanded && CanPollPages && AwayFromHome;

    internal void EscapeHotkey()
    {
        // Uma mensagem já enfileirada pode chegar durante a troca de foco.
        if (EscapeTarget && !EscapeBusy && CursorOnIsland()) GoHome();
    }

    bool _escapeQueued;
    void QueueEscapeSync()
    {
        if (_closed || _escapeQueued || RenderOnly) return;
        _escapeQueued = true;
        // Button.Click pode trocar a página antes de o controle devolver a captura do mouse.
        Dispatcher.InvokeAsync(() =>
        {
            _escapeQueued = false;
            if (!_closed) SyncEscape();
        }, DispatcherPriority.Input);
    }

    void SyncEscape()
    {
        if (_hwnd == IntPtr.Zero || RenderOnly || Settings.Ephemeral && !EscapeInTest) return;
        bool want = _st == St.Expanded && WantsEscape(CanPollPages, AwayFromHome, CursorOnIsland(), HasEscapeFocus,
            EscapeBusy || System.Windows.Forms.Control.MouseButtons != System.Windows.Forms.MouseButtons.None);
        if (want == _escapeOn) return;
        if (want) _escapeOn = Native.RegisterHotKey(_hwnd, EscapeKey, 0x4000, 0x1B);
        else { Native.UnregisterHotKey(_hwnd, EscapeKey); _escapeOn = false; }
    }

    /// <summary>Volta ao Início. false = já está nele, ou ele está desligado.</summary>
    internal bool GoHome()
    {
        if (_st != St.Expanded || !AwayFromHome || _held != null) return false;
        if (CurrentPage() is FocusPage { IsPickerOpen: true } focus) { focus.ClosePicker(); return true; }
        if (_edit) { ExitEdit(); return true; }            // arrumando os ícones: primeiro conclui
        DropTextFocus(null);                               // o que estava sendo escrito é guardado como ao clicar fora
        // O Início pode ser menor que a seção: com o ponteiro parado onde estava, a ilha não recolhe no meio da volta.
        if (CursorOnIsland() && Native.GetCursorPos(out var at)) { _railClick = PointFromScreen(new Point(at.X, at.Y)); _collapseT.Stop(); }
        _activity = DateTime.Now;
        ShowPage("home");
        SyncEscape();
        return true;
    }

    /// <summary>
    /// O Esc que ninguém usou: campos, listas e formulários abertos ficam com ele antes. Fora do Início, volta a ele. No Início
    /// recolhe, para quem usa só o teclado; segurar a tecla não faz as duas coisas.
    /// </summary>
    void OnEscape(KeyEventArgs e)
    {
        if (e.Handled || e.Key != Key.Escape || e.IsRepeat || _st != St.Expanded || _held != null) return;
        if (GoHome()) { e.Handled = true; return; }
        if (S.PinIsland || TypingInText(e.OriginalSource)) return;
        Collapse();
        e.Handled = true;
    }

    protected override void OnActivated(EventArgs e)
    {
        base.OnActivated(e);
        SyncEscape();                                      // com o teclado, o Esc é primeiro do campo em uso
    }
}
