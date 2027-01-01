using System.Windows.Automation;
using Windows.Media;

namespace TzOrbity;

/// <summary>O disco com a capa no rótulo, igual na página Mídia e na tela cheia. Gira enquanto a música toca.</summary>
internal sealed class Vinyl : Grid
{
    const double Native_ = 156, LabelPart = 72 / 156.0;
    readonly RotateTransform _rotation = new();
    MotionHandle? _spin;
    readonly Border _icon;
    string _iconId = "music";
    readonly double _iconSize;

    internal Image Cover { get; } = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    internal Grid Label { get; }
    /// <summary>Os dois discos trocam de lugar no meio da volta: o que entra continua de onde o outro estava.</summary>
    internal double Angle { get => _rotation.Angle; set { bool on = _spin != null; Spin(false); _rotation.Angle = value; Spin(on); } }

    // Os sulcos compartilham um único desenho congelado. Só a arte da etiqueta muda entre faixas.
    static DrawingImage? _grooves;
    static DrawingImage Grooves()
    {
        if (_grooves != null) return _grooves;
        var drawing = new DrawingGroup();
        using (var dc = drawing.Open())
        {
            var center = new Point(Native_ / 2, Native_ / 2);
            dc.DrawEllipse(K.Card, new Pen(K.CardStroke, 1), center, Native_ / 2 - 1, Native_ / 2 - 1);
            var fine = new Pen(AyaKit.Soft(K.Fg, 12), .8);
            var band = new Pen(K.RowHover, 1);
            for (int r = 74; r > 36; r -= 3) dc.DrawEllipse(null, r % 4 == 0 ? band : fine, center, r, r);
        }
        drawing.Freeze();
        var image = new DrawingImage(drawing);
        image.Freeze();
        return _grooves = image;
    }

    /// <param name="solid">Fundo opaco por baixo dos sulcos, para o disco que fica por cima de outras coisas.</param>
    internal Vinyl(double diameter = Native_, bool solid = false)
    {
        Width = Height = diameter;
        RenderTransformOrigin = new Point(.5, .5);
        // A capa chega em alta resolução e é reduzida para a etiqueta: o modo HighQuality (Fant) evita o serrilhado da escala padrão.
        RenderOptions.SetBitmapScalingMode(Cover, BitmapScalingMode.HighQuality);
        UseLayoutRounding = false;
        SnapsToDevicePixels = false;
        RenderTransform = _rotation;
        double label = Math.Round(diameter * LabelPart);
        _iconSize = Math.Round(26 * diameter / Native_);
        // Na tela cheia ele gira a cada quadro: em imagem, os sulcos não são redesenhados a cada volta.
        if (solid) CacheMode = new BitmapCache(1.15);
        if (solid) Children.Add(new System.Windows.Shapes.Ellipse { Fill = new SolidColorBrush(Color.FromRgb(0x12, 0x12, 0x15)), Margin = new Thickness(1) });
        Children.Add(new Image { Source = Grooves(), IsHitTestVisible = false });
        Label = new Grid { Width = label, Height = label, Background = K.CardStrong };
        K.RoundClip(Label, label / 2);
        _icon = new Border { Child = Ico.Make("music", _iconSize, K.Faint, 1.6) };
        Label.Children.Add(_icon.Vc());
        AutomationProperties.SetName(Cover, "Capa do álbum");
        Label.Children.Add(Cover);
        Children.Add(Label);
        Children.Add(new System.Windows.Shapes.Ellipse { Width = 6, Height = 6, Fill = K.Ink, Stroke = K.Stroke, StrokeThickness = 1 });
    }

    /// <summary>Sem capa, o rótulo do vinil usa a plataforma reconhecida (Netflix, Prime Video...) ou a nota musical.</summary>
    internal void Icon(MediaService m)
    {
        string id = m.Platform != VideoPlatform.None ? Ico.PlatformIcon(m.Platform) : "music";
        if (id == _iconId) return;
        _icon.Child = Ico.Make(id, _iconSize, K.Faint, 1.6);
        _iconId = id;
    }

    internal void Spin(bool on)
    {
        if (!on) { _spin?.Stop(); _spin = null; return; }
        if (_spin?.IsAlive == true) return;
        double start = _rotation.Angle;
        _spin = MotionEngine.Wave(_rotation, RotateTransform.AngleProperty, t => (start + 360 * t / Tz.VinylPeriod) % 360);
    }
}

/// <summary>Os controles que a página Mídia e a tela cheia têm em comum. Cada um devolve como se atualiza.</summary>
internal static class MediaKit
{
    internal static (ContextMenu Menu, Action Sync) Options()
    {
        var menu = new ContextMenu();
        MenuItem shuffle = new() { Header = "Aleatório" }, repeat = new() { Header = "Repetir" };
        shuffle.Click += (_, _) => Svc.Media.ToggleShuffle();
        repeat.Click += (_, _) => Svc.Media.CycleRepeat();
        menu.Items.Add(shuffle);
        menu.Items.Add(repeat);
        return (menu, () =>
        {
            var m = Svc.Media;
            shuffle.IsEnabled = m.CanShuffle;
            shuffle.IsChecked = m.Shuffle;
            repeat.IsEnabled = m.CanRepeat;
            repeat.IsChecked = m.Repeat != MediaPlaybackAutoRepeatMode.None;
            repeat.Header = m.Repeat == MediaPlaybackAutoRepeatMode.Track ? "Repetir faixa" : "Repetir";
        });
    }

    internal static (Button Button, Action Sync) Volume(double size = 34, bool wheel = true)
    {
        var volume = AyaKit.Circle("volume", "Volume do sistema", () => Svc.Audio.Muted = !Svc.Audio.Muted, size, K.CardStrong, K.Fg, 18);
        volume.Style = K.Fill;
        volume.BorderBrush = K.CardStroke;
        volume.BorderThickness = new Thickness(1);
        if (wheel) volume.PreviewMouseWheel += (_, e) =>
        {
            float to = Svc.Audio.Volume + Math.Sign(e.Delta) * .02f;
            if (e.Delta > 0) Svc.Audio.SetLevel(to); else Svc.Audio.Volume = to;
            e.Handled = true;
        };
        return (volume, () =>
        {
            bool muted = Svc.Audio.Muted;
            float level = Svc.Audio.Volume;
            string icon = muted || level == 0 ? "volume-off" : level < .5 ? "volume-low" : "volume";
            volume.Content = Ico.Make(icon, 18, K.Fg, 1.8);
            string action = muted ? "Ativar som" : "Silenciar";
            volume.ToolTip = $"{action} · Volume do sistema {level:P0}{(wheel ? " · Role para ajustar" : "")}";
            AutomationProperties.SetName(volume, $"{action} o som do sistema, volume {level:P0}");
        });
    }

    /// <summary>A barra do volume ao lado do botão. Arrastar ou clicar com o som mudo volta a ter som.</summary>
    internal static (PillSlider Bar, Action Sync) VolumeBar(double width)
    {
        var bar = new PillSlider { Fill = K.Fg, Width = width, Height = 28, TrackHeight = 5, ThumbRadius = 7, Halo = false, ShowThumb = true }.Named("Volume do sistema");
        bar.Changed += to => { if (to > 0) Svc.Audio.SetLevel((float)to); else Svc.Audio.Volume = 0; };
        return (bar, () =>
        {
            if (!bar.Dragging) bar.Value = Svc.Audio.Muted ? 0 : Svc.Audio.Volume;
            bar.ToolTip = Svc.Audio.Muted ? "Som desligado" : $"Volume do sistema {Svc.Audio.Volume:P0}";
        });
    }

    /// <summary>Botão de ação com superfície própria (cartão escuro + contorno) para não sumir sobre a capa.</summary>
    internal static Button Action(string glyph, string tip, Action click, double size, double w, double h, Brush fg, Brush? bg = null)
    {
        var b = K.IconBtn(glyph, tip, click, size, w, h, fg);
        b.Style = K.Fill;
        b.Background = bg ?? K.CardStrong;
        b.BorderBrush = bg == null ? K.CardStroke : Brushes.Transparent;
        b.BorderThickness = new Thickness(1);
        return b;
    }
}
