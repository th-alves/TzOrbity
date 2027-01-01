namespace TzOrbity;

/// <summary>As cores de um Orb: três luzes do plasma, o fundo da esfera e a brasa dos olhos.</summary>
readonly record struct OrbPalette(Color A, Color B, Color C, Color Deep, Color Ember, Color Eye)
{
    /// <summary>As cores do app: acento, céu e violeta.</summary>
    public static OrbPalette Own
    {
        get
        {
            var accent = CometStage.Vivid(K.Accent.Color);
            var sky = ((SolidColorBrush)K.Sky).Color;
            return new(accent, sky, ((SolidColorBrush)K.Violet).Color, FK.Lerp(Color.FromRgb(0x05, 0x07, 0x0D), sky, .12), accent, Colors.White);
        }
    }
}

/// <summary>Pincéis congelados do Orb, para nenhum desenho refazer os seus.</summary>
static class OrbInk
{
    public static T Ice<T>(T f) where T : Freezable { f.Freeze(); return f; }
    public static readonly Color White = Colors.White;
    public static Color C(uint rgb, double a = 1) => Color.FromArgb((byte)Math.Round(255 * a), (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
    public static Brush Flat(Color c) => Ice(new SolidColorBrush(c));
    public static Brush Flat(uint rgb, double a = 1) => Flat(C(rgb, a));
    /// <summary>Uma luz redonda: cor, opacidade e distância do centro.</summary>
    public static Brush Glow(params (Color C, double A, double At)[] stops)
    {
        var b = new RadialGradientBrush();
        foreach (var (c, a, at) in stops) b.GradientStops.Add(new GradientStop(c with { A = (byte)Math.Round(255 * a) }, at));
        return Ice(b);
    }
    public static Pen Line(Brush ink, double wide) => Ice(new Pen(ink, wide) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round });
}

/// <summary>O que o corpo conta à skin a cada passo: aceleração em raios/s², giro em graus, olhar e quanto caprichar.</summary>
readonly record struct RigInput(double Time, Vector Force, double Tilt, double LookX, double LookY, double Energy, double Beat, double Show);

/// <summary>Onde os olhos ficam na arte: centro, tamanho e quanto o olhar anda. Um rosto plano aguenta menos que uma esfera.</summary>
readonly record struct FaceSpot(double X, double Y, double Size, double Gaze)
{
    /// <summary>Altura dos olhos em relação à largura: os buracos de uma máscara são baixos.</summary>
    public double Tall { get; init; } = 1;
}

/// <summary>
/// Uma skin é um corpo inteiro no lugar da esfera, com física própria: só os olhos continuam sendo os do Orb. Desenha no espaço
/// da cabeça (centro no zero, raio <see cref="OrbBody.R"/>, girando com ela).
/// </summary>
abstract class OrbCostume
{
    /// <summary>Cores das partículas e do brilho dos olhos.</summary>
    public abstract OrbPalette Colors { get; }
    /// <summary>Quanto passa da esfera em cima, em raios: a ilha abre esse espaço.</summary>
    public abstract double Crown { get; }
    public abstract MiniAct Own { get; }
    public abstract FaceSpot Face { get; }
    /// <summary>Tamanho e altura no lugar da esfera grande: quase toda arte passa dela em alguma ponta e precisa caber na coroa.</summary>
    public virtual (double Size, double Y) Fit => (.9, 0);
    /// <summary>DIP por unidade neste desenho: diz quanto detalhe vale a pena.</summary>
    public double Scale { get; set; } = 1;

    double _last = double.NaN;
    /// <summary>Acabou de virar esta skin: o corpo salta no lugar.</summary>
    public abstract void Wear();

    /// <summary>Anda até <paramref name="k"/>.Time. Chamado de novo no mesmo instante, não faz nada.</summary>
    public void Advance(in RigInput k)
    {
        double dt = double.IsNaN(_last) ? 0 : k.Time - _last;
        _last = k.Time;
        if (dt is <= 0 or > 1) return;
        // Passos curtos: num engasgo as molas não podem saltar.
        for (; dt > 0; dt -= 1 / 60d) Step(k, Math.Min(dt, 1 / 60d));
    }

    protected abstract void Step(in RigInput k, double dt);
    /// <summary>O corpo todo, sem os olhos.</summary>
    public abstract void Draw(DrawingContext dc);
}
