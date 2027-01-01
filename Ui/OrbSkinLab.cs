#if ORB_SKINS_LOCAL
using System.Windows.Controls.Primitives;
using System.Windows.Automation;

namespace TzOrbity;

internal static class OrbSkinLab
{
    /// <summary>TZORBITY_SKIN=5 já abre com a quinta, para as fotos de conferência.</summary>
    internal static int Selected { get; private set; } = int.TryParse(Environment.GetEnvironmentVariable("TZORBITY_SKIN"), out int skin) ? Math.Clamp(skin, 0, 6) : 0;
    internal static readonly string[] Names = ["Original", "Natal", "Carnaval", "Páscoa", "Dia dos Namorados", "Festa Junina", "Halloween"];

    internal static OrbCostume? Create(int skin) => skin switch
    {
        1 => new SnowGlobe(), 2 => FestiveSkins.Carnaval(), 3 => FestiveSkins.Pascoa(), 4 => new CrystalHeart(), 5 => new PaperLantern(), 6 => FestiveSkins.Halloween(), _ => null
    };

    /// <summary>Troca a skin em tudo que está na tela.</summary>
    internal static void Pick(int skin)
    {
        Selected = Math.Clamp(skin, 0, Names.Length - 1);
        if (Application.Current == null) return;
        foreach (Window window in Application.Current.Windows)
            if (window.IsVisible) Refresh(window);
        IslandWindow.Instance?.OnOrbSkin();
    }

    static void Refresh(DependencyObject node)
    {
        if (node is OrbSphere or OrbSpy or IslandWindow) ((UIElement)node).InvalidateVisual();
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
            Refresh(VisualTreeHelper.GetChild(node, i));
    }

    /// <summary>
    /// O Orb de cada cartão: vivo com o mouse em cima ou selecionado, parado nos outros. Faz o gesto da própria skin ao ser
    /// apontado, para a pessoa ver o que está escolhendo.
    /// </summary>
    sealed class Portrait : FrameworkElement, IFrameSink
    {
        const double Ball = 27;
        readonly MiniOrbBody _body = new();
        readonly MiniAct _own;
        bool _on;
        double _t = 1.3, _flow = .9, _at = 99, _look, _y, _vy;
        Jelly _jelly;
        MiniFace _face = MiniFace.Calm;

        public Portrait(int skin)
        {
            _body.Wear(skin, false);
            _own = _body.Costume?.Own ?? MiniAct.Flip;
            Unloaded += (_, _) => Live(false);
            IsVisibleChanged += (_, _) => { if (!IsVisible) Live(false); };
        }

        double IFrameSink.MinInterval => 0;
        public void Live(bool on)
        {
            on &= IsVisible && Settings.Current.Animate && IslandWindow.Instance?.RenderOnly != true;
            if (on) _at = 0;
            if (_on == on) return;
            _on = on;
            if (on) MotionHost.Attach(this); else MotionHost.Detach(this);
        }

        bool IFrameSink.Step(double dt)
        {
            dt = Math.Min(dt, .05);
            _t += dt; _flow += dt * .9; _at += dt;
            var pose = MiniActs.Pose(_own, _at, 1);
            if (_at > MiniActs.Length(_own) + 1.1) _at = 0;
            double was = _vy;
            (_y, _vy) = Spring.Solve(_y - pose.Y, _vy, 900, 42, dt); _y += pose.Y;
            var force = new Vector(0, (_vy - was) / Math.Max(dt, .001));
            _jelly.Step(dt, new Vector(0, _vy), force, pose.Tall);
            _look += (pose.LookX * pose.Gaze - _look) * (1 - Math.Exp(-dt * 14));
            _face = MiniFace.Mix(_face, MiniFace.Mix(MiniFace.Calm, pose.Face, pose.Hold), 1 - Math.Exp(-dt * 20));
            _body.Costume?.Advance(new RigInput(_t, force, pose.Tilt, _look, 0, .8, 0, pose.Show));
            _pose = pose;
            InvalidateVisual();
            return _on;
        }

        MiniPose _pose = new();
        protected override void OnRender(DrawingContext dc)
        {
            var at = new Point(ActualWidth / 2 + _pose.X * Ball, ActualHeight - Ball - 21 + _y * Ball * .8);
            _body.Draw(dc, at, Ball, new MiniLook(_t, _flow, .8, _jelly, _pose.Swell, _pose.Tilt + _pose.Spin, _look, 0, _face, EyeBall.Lid(_t % 3.7)));
        }
    }

    internal static FrameworkElement Gallery()
    {
        var panel = new StackPanel();
        var grid = new UniformGrid { Columns = 4 };
        var status = K.T("", 13, K.Muted, false);
        void Update()
        {
            status.Text = $"Em uso nesta sessão · {Names[Selected]}";
            for (int i = 0; i < grid.Children.Count; i++)
            {
                var b = (Button)grid.Children[i];
                b.BorderBrush = i == Selected ? K.Accent : K.StrokeHi;
                b.BorderThickness = new Thickness(i == Selected ? 2 : 1);
                AutomationProperties.SetItemStatus(b, i == Selected ? "Selecionada" : "");
            }
        }
        for (int i = 0; i < Names.Length; i++)
        {
            int id = i;
            var button = SettingsUi.MakeButton(Names[id], () => { Pick(id); Update(); });
            button.Height = 150;
            button.Margin = new Thickness(4);
            button.Padding = new Thickness(0);
            var orb = new Portrait(id) { Width = 130, Height = 104 };
            button.MouseEnter += (_, _) => orb.Live(true);
            button.MouseLeave += (_, _) => orb.Live(button.IsKeyboardFocused);
            button.GotKeyboardFocus += (_, _) => orb.Live(true);
            button.LostKeyboardFocus += (_, _) => orb.Live(button.IsMouseOver);
            var stack = new StackPanel();
            stack.Children.Add(orb);
            stack.Children.Add(K.T(Names[id], 13, K.Fg, true));
            ((FrameworkElement)stack.Children[1]).HorizontalAlignment = HorizontalAlignment.Center;
            button.Content = stack;
            grid.Children.Add(button);
        }
        panel.Children.Add(grid);
        panel.Children.Add(status.M(5, 8, 0, 0));
        Update();
        panel.Loaded += (_, _) => Update();
        return panel;
    }
}
#endif
