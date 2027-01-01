using System.Windows.Automation;

namespace TzOrbity;

/// <summary>
/// A ilha em miniatura da página Seções: olhos, hora e a barra com as seções na ordem atual. Passar o mouse num ícone acende a
/// linha dele; clicar abre aquela seção na ilha de verdade.
/// </summary>
internal sealed class SectionsPreview : Grid
{
    const double Radius = 12, RailW = 34, Edge = 14, RailPad = 7, MaxCell = 26, Art = 14;

    readonly Canvas _rail = new() { ClipToBounds = true };
    readonly Border _capsule, _island, _lens, _hint;
    readonly TextBlock _time, _hintText;
    readonly BlinkEyes _eyes = new() { Width = 54, Height = 18 };
    readonly Dictionary<string, Grid> _icons = new();
    readonly FrameworkElement _gear;
    readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromSeconds(5) };
    List<string> _ids = new();
    string? _lit;
    bool _placed;

    public event Action<string?>? Hovered, Clicked;
    internal IReadOnlyList<string> Ids => _ids;

    public SectionsPreview()
    {
        Cursor = Cursors.Hand;
        Children.Add(new Dusk());

        _time = K.Lbl("", 32, Brushes.White);
        _time.HorizontalAlignment = HorizontalAlignment.Center;
        var face = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        face.Children.Add(_eyes);
        face.Children.Add(_time.M(0, 2, 0, 0));
        var rim = new LinearGradientBrush(new GradientStopCollection
        {
            K.AccentStop(0xE6, 0), K.AccentStop(0x40, 0.35), K.AccentStop(0x40, 0.65), K.AccentStop(0xE6, 1)
        }, new Point(0, 0), new Point(1, 1));
        _island = new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(8, 8, 10)), BorderBrush = rim, BorderThickness = new Thickness(1.2), CornerRadius = new CornerRadius(26),
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Child = face, IsHitTestVisible = false
        };
        Children.Add(_island);

        _lens = new Border { Width = RailW - 10, CornerRadius = new CornerRadius(8), Background = K.AccentTint(0xB0), IsHitTestVisible = false };
        Canvas.SetLeft(_lens, 4);
        _rail.Children.Add(_lens);
        _gear = Ico.Make("gear", Art, Brushes.White, 1.7);
        Canvas.SetLeft(_gear, (RailW - 2 - Art) / 2);
        Canvas.SetTop(_gear, RailPad + (MaxCell - Art) / 2);
        _rail.Children.Add(_gear);
        _capsule = new Border
        {
            Width = RailW, CornerRadius = new CornerRadius(RailW / 2), Background = new SolidColorBrush(Color.FromArgb(0xE6, 8, 8, 10)),
            BorderBrush = K.StrokeHi, BorderThickness = new Thickness(1), HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, Edge, 0), Child = _rail
        };
        Children.Add(_capsule);

        _hintText = K.Lbl("", 12, Brushes.White, true);
        _hint = new Border
        {
            Height = 26, CornerRadius = new CornerRadius(13), Background = new SolidColorBrush(Color.FromArgb(0xCC, 8, 8, 10)), Padding = new Thickness(12, 0, 12, 0),
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(Edge, 0, 0, 10),
            Child = _hintText.Vc(), Opacity = 0, IsHitTestVisible = false
        };
        Children.Add(_hint);

        MouseEnter += (_, _) => Fade(_hint, 1);
        MouseLeave += (_, _) => Fade(_hint, 0);
        MouseLeftButtonUp += (_, e) => { e.Handled = true; Clicked?.Invoke(null); };
        AutomationProperties.SetName(this, "Prévia da ilha");
        _clock.Tick += (_, _) => Sync();
        SizeChanged += (_, _) => { Clip = new RectangleGeometry(new Rect(RenderSize), Radius, Radius); Place(false); };
        Sync();
    }

    public void Live(bool on)
    {
        if (on) { Sync(); _clock.Start(); } else _clock.Stop();
    }

    public void Sync()
    {
        _time.Text = DateTime.Now.ToString("HH:mm", CultureInfo.InvariantCulture);
        _eyes.Visibility = Settings.Current.EyesEnabled ? Visibility.Visible : Visibility.Collapsed;
    }

    public void Show(IReadOnlyList<string> ids, string? lit)
    {
        bool same = _placed && ids.SequenceEqual(_ids);
        if (same && lit == _lit) return;
        _ids = ids.ToList();
        _lit = lit;
        _hintText.Text = lit == null ? "Abrir a ilha" : "Experimentar " + Modules.Title(lit);
        _hint.Visibility = lit == null ? Visibility.Collapsed : Visibility.Visible;
        Place(true);
    }

    static bool Animate => SettingsUi.Animate;

    static void Fade(UIElement el, double to)
    {
        if (Animate) MotionEngine.To(el, OpacityProperty, to, Tz.Springs.Fade);
        else MotionEngine.Jump(el, OpacityProperty, to);
    }

    void Go(DependencyObject el, DependencyProperty p, double to, bool animate)
    {
        if (animate && IsLoaded && Animate && !double.IsNaN((double)el.GetValue(p))) MotionEngine.To(el, p, to, Tz.Springs.Edge);
        else MotionEngine.Jump(el, p, to);
    }

    void Place(bool animate)
    {
        if (ActualHeight <= 0) return;
        animate &= _placed;
        _placed = true;
        double room = ActualWidth - RailW - 3 * Edge;
        _island.Width = Math.Min(room, 210);
        _island.Height = Math.Clamp(_island.Width * 0.42, 66, 84);
        _island.Margin = new Thickness(Edge + (room - _island.Width) / 2, 0, 0, 0);
        _time.FontSize = _island.Width < 150 ? 24 : 32;

        // Com muitas seções os ícones encolhem para caberem todos: a ordem inteira precisa aparecer.
        double cell = Math.Min(MaxCell, Math.Floor((ActualHeight - 2 * Edge - 2 * RailPad) / Math.Max(1, _ids.Count) * 2) / 2);
        double scale = Math.Clamp((cell - 5) / Art, 0.6, 1);
        Go(_capsule, HeightProperty, Math.Max(1, _ids.Count) * cell + 2 * RailPad + 2, animate);
        _gear.Visibility = _ids.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        for (int i = 0; i < _ids.Count; i++)
        {
            string id = _ids[i];
            bool fresh = !_icons.TryGetValue(id, out var icon);
            if (icon == null) _rail.Children.Add(_icons[id] = icon = Icon(id));
            icon.Height = cell;
            icon.IsHitTestVisible = true;
            var art = (ScaleTransform)((FrameworkElement)icon.Children[0]).RenderTransform;
            Go(icon, Canvas.TopProperty, RailPad + i * cell, animate && !fresh);
            Go(art, ScaleTransform.ScaleXProperty, scale, animate);
            Go(art, ScaleTransform.ScaleYProperty, scale, animate);
            Go(icon, OpacityProperty, id == _lit ? 1 : 0.78, animate);
        }
        foreach (var (id, icon) in _icons)
        {
            if (_ids.Contains(id)) continue;
            icon.IsHitTestVisible = false;
            Go(icon, OpacityProperty, 0, animate);
        }

        int at = _lit == null ? -1 : _ids.IndexOf(_lit);
        double h = Math.Min(24, cell);
        Go(_lens, OpacityProperty, at < 0 ? 0 : 1, animate);
        if (at < 0) return;
        _lens.Height = h;
        Go(_lens, Canvas.TopProperty, RailPad + at * cell + (cell - h) / 2, animate);
    }

    Grid Icon(string id)
    {
        var art = SectionsBoard.Glyph(id, Brushes.White, Art);
        art.RenderTransformOrigin = new Point(0.5, 0.5);
        art.RenderTransform = new ScaleTransform(1, 1);
        var g = new Grid { Width = RailW - 2, Background = Brushes.Transparent, Opacity = 0 };
        g.Children.Add(art);
        g.MouseEnter += (_, _) => Hovered?.Invoke(id);
        g.MouseLeave += (_, _) => Hovered?.Invoke(null);
        g.MouseLeftButtonUp += (_, e) => { e.Handled = true; Clicked?.Invoke(id); };
        return g;
    }

    /// <summary>Fim de tarde de mentira nas cores do tema: os pincéis seguem o acento sozinhos.</summary>
    sealed class Dusk : FrameworkElement
    {
        static readonly Brush Sky = Frozen(Color.FromRgb(0x33, 0x2C, 0x38), Color.FromRgb(0x1B, 0x18, 0x20));
        static readonly Brush Far = Frozen(Color.FromArgb(0xB0, 0x2A, 0x25, 0x2E), Color.FromRgb(0x17, 0x15, 0x1B));
        static readonly Brush Near = Frozen(Color.FromArgb(0xE0, 0x1C, 0x19, 0x20), Color.FromRgb(0x0F, 0x0E, 0x12));
        readonly Brush _sun = Glow(0xB8), _low = Glow(0x8C);

        public Dusk() => IsHitTestVisible = false;

        static Brush Frozen(Color a, Color b)
        {
            var g = new LinearGradientBrush(a, b, 90);
            g.Freeze();
            return g;
        }

        static Brush Glow(byte alpha) => new RadialGradientBrush(new GradientStopCollection
        {
            K.AccentStop(alpha, 0), K.AccentStop((byte)(alpha / 3), 0.5), K.AccentStop(0, 1)
        });

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            if (w <= 0 || h <= 0) return;
            dc.PushClip(new RectangleGeometry(new Rect(0, 0, w, h)));
            dc.DrawRectangle(Sky, null, new Rect(0, 0, w, h));
            dc.DrawEllipse(_sun, null, new Point(w * 0.3, h * 0.36), w * 0.75, h * 0.3);
            Hill(dc, Far, h * 0.62, h * 0.10, w, 0.1);
            dc.DrawEllipse(_low, null, new Point(w * 0.5, h * 0.74), w * 0.5, h * 0.2);
            Hill(dc, Near, h * 0.86, h * 0.09, w, 0.55);
            dc.Pop();
        }

        static void Hill(DrawingContext dc, Brush fill, double y, double wave, double w, double phase)
        {
            var g = new StreamGeometry();
            using (var c = g.Open())
            {
                c.BeginFigure(new Point(0, y + wave * Math.Sin(phase * 6.28)), true, true);
                for (int i = 1; i <= 24; i++)
                    c.LineTo(new Point(w * i / 24, y + wave * Math.Sin(phase * 6.28 + i / 24.0 * 7.5)), true, true);
                c.LineTo(new Point(w, y + 400), true, false);
                c.LineTo(new Point(0, y + 400), true, false);
            }
            g.Freeze();
            dc.DrawGeometry(fill, null, g);
        }
    }
}
