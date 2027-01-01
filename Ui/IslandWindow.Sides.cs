namespace TzOrbity;

/// <summary>
/// As peças ao lado da pílula, com a mesma medida para todas: a chamada à esquerda; à direita, um lugar só, dividido entre o agente e o
/// download. A pílula não sai do meio, os vãos são iguais e os topos se alinham. Sem espaço, a peça primeiro encolhe (fica o ícone) e
/// só depois troca de lado.
/// </summary>
public sealed partial class IslandWindow
{
    /// <summary>Altura das peças ao lado e a distância delas até a lateral da pílula. No Clássico, os ombros da ilha ficam nesse vão.</summary>
    internal static (double Size, double Gap) MiniFit(double height, bool floating) =>
        (Math.Clamp(Math.Round(height * .91), 24, 50), floating ? Math.Round(height * .29) : HitRegion.Ear(height) + 4);

    /// <summary>
    /// O canto da janela de uma peça. <paramref name="body"/> é a pílula na tela e <paramref name="dpi"/> a escala dela (1 = tudo em DIP). No
    /// Clássico a pílula nasce da borda da tela, e a peça fica 2 DIP abaixo para não ser cortada por ela.
    /// </summary>
    internal static Point MiniPlace(Rect body, double dpi, bool floating, double height, bool left)
    {
        var (size, rest) = MiniFit(height, floating);
        double ear = floating ? 0 : HitRegion.Ear(body.Height / dpi), wide = MiniDrop.Room(size, rest).Width;
        return new(left ? body.Left + (ear - wide + size / 2) * dpi : body.Right - (ear + size / 2) * dpi, body.Top + ((floating ? 0 : 2) - MiniDrop.Pad) * dpi);
    }

    /// <summary>
    /// De quem é o lugar da direita: do agente, menos com um download em andamento, que só cede a quem precisa da pessoa ou acabou de
    /// terminar. Ninguém vira uma quarta peça.
    /// </summary>
    internal static bool AgentFirst(AgentPhase? agent, bool download) =>
        agent is { } phase && (!download || phase is AgentPhase.Waiting or AgentPhase.Error or AgentPhase.Done);

    bool AgentOn => AgentFirst(_agPart?.Phase, _dlOn);
    bool DownloadOn => _dlOn && !AgentOn;

    /// <summary>
    /// Onde a chamada fica: à esquerda; sem espaço nem encolhida, do outro lado, ou por fora da peça que estiver lá. <paramref name="slot"/> é
    /// o lado do agente ou do download (nulo = nenhum).
    /// </summary>
    internal static (bool Left, bool Outer)? CallSpot(bool? slot, Func<bool, bool, bool> fits)
    {
        (bool, bool)[] order = slot switch { null => [(true, false), (false, false)], false => [(true, false), (false, true)], _ => [(false, false), (true, true)] };
        foreach (var (left, outer) in order) if (fits(left, outer)) return (left, outer);
        return null;
    }

    /// <summary>A pílula parada, à vista e no lugar: é a hora de haver peças ao lado.</summary>
    bool SidesReady => IsVisible && _st == St.Collapsed && !StageOver && !_moving && !_hopping && !_bonding && !_gluing && _h.Settled && _r.Settled;
    /// <summary>A ilha está crescendo: as peças voltam para dentro em vez de sumir.</summary>
    bool SidesFold => S.Animate && _st != St.Collapsed && IsVisible && !_moving && !_hopping && !_bonding && !_gluing;

    /// <summary>A pílula na tela, a escala e quanto sobra de cada lado (DIP) para uma peça.</summary>
    (Rect Body, double Dpi, double Left, double Right) Sides()
    {
        double dpi = VisualTreeHelper.GetDpi(this).DpiScaleX, ear = Floating ? 0 : HitRegion.Ear(Math.Max(1, _h.Value)), rest = MiniFit(S.CollapsedHeight, Floating).Gap;
        var body = BodyOnScreen().Body;
        var screen = System.Windows.Forms.Screen.FromHandle(_hwnd).Bounds;
        return (body, dpi, (body.Left - screen.Left) / dpi + ear - rest - 4, (screen.Right - body.Right) / dpi + ear - rest - 4);
    }

    /// <summary>Põe o agente ou o download no lugar deles; devolve o lado.</summary>
    bool PutRight<T>(DropWindow<T> mini, bool fresh) where T : MiniDrop
    {
        var (size, rest) = MiniFit(S.CollapsedHeight, Floating);
        if (fresh) mini.Dot.Fit(size, rest, false);
        var (body, dpi, roomLeft, roomRight) = Sides();
        bool left = !mini.Dot.Squeeze(roomRight) && mini.Dot.Squeeze(roomLeft);
        if (!left) mini.Dot.Squeeze(roomRight);
        mini.Dot.Fit(size, rest, left);
        var at = MiniPlace(body, dpi, Floating, S.CollapsedHeight, left);
        mini.Put(_hwnd, at.X, at.Y, MiniDrop.Room(size, rest), dpi);
        return left;
    }

    // ---------------- Cor ----------------

    Brush _sideFill = K.Bg, _underFill = K.Bg;
    long _fillAt;

    /// <summary>A cor da ilha nas laterais, em média: o vidro é uma foto do que está atrás, com grão, e um pedaço dela não serviria.</summary>
    Brush MiniFill() { ReadFill(); return _sideFill; }
    /// <summary>A cor da ilha no meio da borda de baixo, onde o Mini Orb se encaixa.</summary>
    Brush UnderFill() { ReadFill(); return _underFill; }

    /// <summary>Ler a cor desenha a pílula inteira: uma leitura serve a todas as peças e vale 4 s, porque ela muda devagar.</summary>
    void ReadFill()
    {
        long now = Environment.TickCount64;
        if (!RenderOnly && now < _fillAt) return;
        _fillAt = now + 4000;
        try
        {
            var (w, h) = IslandDip();
            int pw = (int)Math.Round(_layW), ph = (int)Math.Round(h);
            if (pw < 8 || ph < 8) return;
            var image = new RenderTargetBitmap(pw, ph, 96, 96, PixelFormats.Pbgra32);
            image.Render(_shell);
            Brush Mean(int x, int y, int wide, int high)
            {
                int stride = wide * 4;
                var px = new byte[stride * high];
                image.CopyPixels(new Int32Rect(Math.Clamp(x, 0, pw - wide), Math.Clamp(y, 0, ph - high), wide, high), px, stride, 0);
                long r = 0, g = 0, b = 0;
                for (int at = 0; at < px.Length; at += 4) { b += px[at]; g += px[at + 1]; r += px[at + 2]; }      // já vem sobre preto, como na janela
                int n = wide * high;
                var fill = new SolidColorBrush(Color.FromRgb((byte)(r / n), (byte)(g / n), (byte)(b / n)));
                fill.Freeze();
                return fill;
            }
            int side = Math.Clamp((int)(w * .2), 1, pw), tall = Math.Max(1, ph / 3), foot = Math.Clamp((int)(h * 1.2), 1, pw), band = Math.Clamp(ph / 8, 1, ph);
            _sideFill = Mean((int)((pw + w) / 2 - h * .6) - side, (ph - tall) / 2, side, tall);
            _underFill = Mean((pw - foot) / 2, ph - band - 1, foot, band);
        }
        catch (Exception e) { Log.Write(e); }
    }
}
