using System.Windows;
using System.Windows.Media;

namespace TzOrbity.Tests;

/// <summary>Mini Orb sem janela: gestos, corpo mole, temperamento, leitura do mouse, caminho em volta da pílula e o ator inteiro.</summary>
static partial class Program
{
    static void MiniOrbTests()
    {
        Console.WriteLine("Mini Orb: gestos, física e temperamento");
        MiniActTests();
        MiniJellyTests();
        MiniFaceTests();
        MiniSoulTests();
        MiniPointerTests();
        MiniTrackTests();
        MiniActorTests();
        MiniSkinTests();
        MiniStageTests();
    }

    /// <summary>A ilha sobe para a frente (um clique, outro programa) e o palco encaixado continua por cima: senão ela passa por cima dele como uma barra.</summary>
    static void MiniStageTests()
    {
        if (Application.Current == null) _ = new Application();
        var shutdown = Application.Current!.ShutdownMode;
        Application.Current.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        var island = new Window { WindowStyle = WindowStyle.None, AllowsTransparency = true, Topmost = true, Width = 200, Height = 60, Left = -30000, Top = -30000, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false, ShowActivated = false };
        var stage = new MiniOrbStage(new MiniOrbView());
        try
        {
            island.Show();
            var handle = new System.Windows.Interop.WindowInteropHelper(island).Handle;
            bool Above() => Native.GetWindow(handle, Native.GW_HWNDPREV) == stage.Handle;
            void Raise() => Native.SetWindowPos(handle, new IntPtr(-1), 0, 0, 0, 0, Native.SWP_NOACTIVATE | Native.SWP_NOSIZE | 2);
            void Put(bool over) => stage.Put(island, handle, -30000, -30000, new Size(80, 60), 1, over);
            Put(true);
            bool born = Above();
            Raise();
            Check("a ilha sobe e o Mini Orb encaixado continua por cima dela", born && Above(), $"{born} {Above()}");
            Put(false);
            Check("solto, ele fica atrás da ilha", !Above());
            Put(true); Raise();
            Check("e volta a ficar por cima ao encaixar de novo", Above());
        }
        finally { stage.Close(); island.Close(); Application.Current.ShutdownMode = shutdown; }
    }

    /// <summary>Cada skin leva trancos fortes e depois assenta: as peças não podem voar nem ficar fora do lugar. Sem as skins locais, não há o que conferir.</summary>
    static void MiniSkinTests()
    {
        _ = System.IO.Packaging.PackUriHelper.UriSchemePack;
        if (Application.Current == null) _ = new Application();
        string bad = ""; int worn = 0;
        for (int skin = 1; skin < 7; skin++)
        {
            var body = new MiniOrbBody();
            body.Wear(skin, true);
            if (body.Costume is not { } costume) continue;
            worn++;
            double t = 1;
            Rect Box()
            {
                var v = new DrawingVisual();
                using (var dc = v.RenderOpen()) costume.Draw(dc);
                return v.ContentBounds;
            }
            var wild = Rect.Empty;
            for (int i = 0; i < 400; i++)
            {
                costume.Advance(new RigInput(t += i % 9 == 0 ? .09 : .012, new Vector(i % 2 * 180 - 90, i % 5 * 45 - 90), i % 60 - 30, Math.Sin(i), Math.Cos(i), 1, i % 2, i % 100 / 100d));
                if (i % 20 == 0) wild.Union(Box());
            }
            for (int i = 0; i < 400; i++) costume.Advance(new RigInput(t += 1 / 60d, default, 0, 0, 0, .8, 0, 0));
            var calm = Box();
            // A Crown é o espaço que a ilha abre: parado, nada pode passar dele.
            if (!double.IsFinite(wild.Width + wild.Height) || wild.Width > 240 || wild.Height > 240 || -calm.Top > OrbBody.R * (1 + costume.Crown) + 5) bad += $" {skin}:{wild.Width:0}x{wild.Height:0} topo {-calm.Top:0}/{OrbBody.R * (1 + costume.Crown):0}";
        }
        Check($"nenhuma peça das skins voa num tranco, e todas cabem no espaço ({worn} vestidas)", bad == "", bad);
    }

    static void MiniActTests()
    {
        string rough = "", loose = "", late = "";
        foreach (var act in Enum.GetValues<MiniAct>())
        {
            if (act == MiniAct.None) continue;
            double end = MiniActs.Length(act);
            if (!(end > .3)) loose += $" {act}(sem duração)";
            foreach (double side in new[] { -1d, 1 })
            {
                var last = new MiniPose();
                for (double t = .001; t <= end + .02; t += .004)
                {
                    var p = MiniActs.Pose(act, t, side);
                    if (!double.IsFinite(p.X + p.Y + p.Tall + p.Swell + p.Tilt + p.Spin + p.Along + p.Swing + p.LookX + p.LookY) || Math.Abs(p.X) > 1.6 || Math.Abs(p.Y) > 1.8 || Math.Abs(p.Tall) > .5) { loose += $" {act}@{t:0.00}"; break; }
                    // 4 ms por passo: mais que isto seria um tranco visível. Volta inteira conta como parado.
                    double spin = p.Spin - last.Spin; spin -= 360 * Math.Round(spin / 360);
                    if (Math.Abs(p.X - last.X) > .12 || Math.Abs(p.Y - last.Y) > .12 || Math.Abs(p.Tall - last.Tall) > .09 || Math.Abs(p.Tilt - last.Tilt) > 5 || Math.Abs(spin) > 9 || (last.Route != MiniRoute.Peek || last.Go > 0) && Math.Abs(p.Along - last.Along) > .05 || Math.Abs(p.Swing - last.Swing) > 1.5 && p.Route == MiniRoute.Hang) { rough += $" {act}@{t:0.00}"; break; }
                    last = p;
                }
            }
            double before = 0;
            foreach (var (at, _) in MiniActs.Cues(act)) { if (at < before || at > end) late += $" {act}@{at}"; before = at; }
        }
        Check("todo gesto tem duração e fica dentro dos limites", loose == "", loose);
        Check("nenhum gesto dá tranco, do começo ao repouso", rough == "", rough);
        Check("os efeitos saem em ordem e dentro do gesto", late == "", late);
    }

    static void MiniJellyTests()
    {
        var a = new Jelly(); var b = new Jelly();
        a.Hit(new Vector(0, 1), 6); b.Hit(new Vector(0, 1), 6);
        for (int i = 0; i < 30; i++) a.Step(1 / 60d, default, default, 0);
        for (int i = 0; i < 120; i++) b.Step(1 / 240d, default, default, 0);
        Check("a gelatina treme igual a 60 e a 240 Hz", Math.Abs(a.Oval().M11 - b.Oval().M11) < .002 && Math.Abs(a.Edge(1) - b.Edge(1)) < .002, $"{a.Oval().M11:0.0000} {b.Oval().M11:0.0000}");
        var hit = new Jelly(); hit.Hit(new Vector(0, 1), 6); hit.Step(.03, default, default, 0);
        Check("batida para baixo amassa: mais largo e mais baixo", hit.Oval().M11 > 1.02 && hit.Oval().M22 < .99);
        for (int i = 0; i < 180; i++) hit.Step(1 / 60d, default, default, 0);
        Check("e volta a ser redondo", hit.Calm && Math.Abs(hit.Oval().M11 - 1) < .003);
        var wild = new Jelly(); double most = 0;
        for (int i = 0; i < 600; i++) { wild.Step(i % 7 == 0 ? .1 : .008, new Vector(i % 2 * 160 - 80, 80), new Vector(9000, -9000), .4); wild.Hit(new Vector(1, i % 3), 20); most = Math.Max(most, Math.Max(wild.Oval().M11, Math.Abs(wild.Edge(i)) * 5)); }
        Check("nem o pior empurrão estoura o corpo", double.IsFinite(most) && most < 1.6, most.ToString("0.00"));
    }

    static void MiniFaceTests()
    {
        MiniFace[] all = [MiniFace.Calm, MiniFace.Curious, MiniFace.Joy, MiniFace.InLove, MiniFace.Scared, MiniFace.Mad, MiniFace.Shy, MiniFace.Fret, MiniFace.Bore, MiniFace.Asleep, MiniFace.Puzzled, MiniFace.Yawning];
        Span<Point> now = stackalloc Point[EyeBall.Points], then = stackalloc Point[EyeBall.Points];
        double jump = 0; bool whole = true;
        foreach (var from in all)
            foreach (var to in all)
                for (int side = 0; side < 2; side++)
                {
                    MiniFace.Mix(from, to, 0).Contour(side, .3, -.2, 1, then);
                    for (int i = 1; i <= 40; i++)
                    {
                        MiniFace.Mix(from, to, i / 40d).Contour(side, .3, -.2, 1, now);
                        for (int p = 0; p < now.Length; p++) { jump = Math.Max(jump, (now[p] - then[p]).Length); whole &= double.IsFinite(now[p].X + now[p].Y); }
                        now.CopyTo(then);
                    }
                }
        Check("de qualquer cara para qualquer outra o olho escorre, sem trocar de desenho", whole && jump < 2.2, jump.ToString("0.00"));
        // Pela área: fechado, o olho é uma linha curva, que tem altura mas quase nenhuma abertura.
        static double Area(ReadOnlySpan<Point> p) { double a = 0; for (int i = 1; i < p.Length; i++) a += p[i - 1].X * p[i].Y - p[i].X * p[i - 1].Y; return Math.Abs(a / 2); }
        string wide = "";
        foreach (var face in new[] { MiniFace.Calm, MiniFace.Scared, MiniFace.Mad, MiniFace.Shy, MiniFace.Curious, MiniFace.Puzzled })
        {
            face.Contour(0, 0, 0, 1, then); face.Contour(0, 0, 0, 0, now);
            if (Area(now) > Area(then) * .35) wide += $" {Area(now):0}/{Area(then):0}";
        }
        Check("piscando, qualquer olho fecha, até o arregalado", wide == "", wide);
    }

    static void MiniSoulTests()
    {
        var soul = new OrbSoul(new Random(3));
        var seen = new HashSet<MiniAct>(); var last = MiniAct.None; bool repeats = false;
        for (int i = 0; i < 400; i++) { soul.Pass(9); soul.Wake(); var act = soul.Idle(true, true, MiniAct.Jingle); repeats |= act == last && act != MiniAct.None; last = act; seen.Add(act); }
        Check("nunca faz o mesmo gesto duas vezes seguidas", !repeats);
        Check("com o tempo mostra um repertório grande, com o gesto da skin", seen.Count >= 12 && seen.Contains(MiniAct.Jingle), seen.Count.ToString());
        var stay = new OrbSoul(new Random(5)); bool left = false;
        for (int i = 0; i < 300; i++) { stay.Pass(6); stay.Wake(); left |= MiniActs.Travels(stay.Idle(false, false)); }
        Check("sem espaço em volta, não sai passeando", !left);
        var cross = new OrbSoul(new Random(1)); var first = cross.Feel(OrbNews.Rush);
        for (int i = 0; i < 4; i++) { cross.Pass(.4); cross.Feel(OrbNews.Rush); }
        Check("um susto assusta; vários seguidos irritam", first == MiniAct.Startle && cross.Feel(OrbNews.Rush) == MiniAct.Huff && MiniFace.Gap(cross.Mood(), MiniFace.Calm) > .3);
        for (int i = 0; i < 60; i++) cross.Pass(1);
        Check("a irritação passa sozinha", cross.Annoyance < .05);
        var tired = new OrbSoul(new Random(2)); double s = 0;
        while (!tired.WantsNap(false) && s < 1000) { tired.Pass(1); s++; }
        Check("sozinho por um bom tempo, cochila", s is > 40 and < 240, $"{s} s");
        tired.Sleep(); tired.Pass(60);
        Check("dormindo recupera energia e acorda quando chamado", tired.Energy > .5 && tired.Wake() && !tired.Asleep);
    }

    static void MiniPointerTests()
    {
        const double dt = 1 / 60d, r = 14;
        static List<OrbNews> Walk(Func<double, Point> path, double seconds)
        {
            var sense = new PointerSense(); var news = new List<OrbNews>();
            for (double t = 0; t < seconds; t += dt) { var at = path(t); if (sense.Feel((Vector)at, at, r, dt) is { } n) news.Add(n); }
            return news;
        }
        Check("mouse que vem correndo assusta", Walk(t => new Point(-600 + 3000 * t, 0), .3).Contains(OrbNews.Rush));
        var slow = Walk(t => new Point(Math.Min(-26, -200 + 200 * t), 0), 4);
        Check("devagar é uma visita, e parado perto vira curiosidade", slow is [OrbNews.Approach, OrbNews.Linger], string.Join(",", slow));
        var tease = Walk(t => new Point(40 * Math.Sin(t * 9), 0), 4);
        Check("passar várias vezes por cima faz cócegas e depois irrita", tease.Contains(OrbNews.Tickle) && tease.Contains(OrbNews.Tease), string.Join(",", tease));
        Check("esfregar em cima é carinho", Walk(t => new Point(t < .5 ? -120 + 240 * t : 8 * Math.Sin(t * 14), 0), 3).Contains(OrbNews.Pet));
        Check("longe, nada acontece", Walk(t => new Point(300 + 80 * Math.Sin(t * 8), 200), 3).Count == 0);
        // O corpo se mexe sozinho: isso não pode contar como mouse.
        var still = new PointerSense(); bool fooled = false;
        for (double t = 0; t < 1.2; t += dt) fooled |= still.Feel(new Vector(20 + 60 * Math.Sin(t * 20), 0), new Point(5, 5), r, dt) is OrbNews.Rush or OrbNews.Pet;
        Check("o próprio pulo dele não vira susto", !fooled);
    }

    static void MiniTrackTests()
    {
        string bad = "";
        foreach (var (w, h, c) in new[] { (150d, 36d, 18d), (90, 28, 14), (320, 44, 20), (150, 36, 0) })
            foreach (double y in new[] { h / 2, h * .8 })
            {
                var pill = new MiniTrack(w, h, c);
                Point last = pill.Under(0, y, 16), first = last;
                for (double u = 0; u <= 1.0001; u += .002)
                {
                    var p = pill.Under(u, y, 16);
                    if ((p - last).Length > (pill.Lap(y, 16) * .002) + .5) bad += $" salto {w}×{h} u={u:0.000}";
                    // A distância até o corpo da pílula.
                    double dx = Math.Max(0, Math.Abs(p.X) - (w / 2 - c)), dy = Math.Max(0, p.Y - (h - c)), d = p.Y <= h - c ? Math.Abs(p.X) - w / 2 : Math.Sqrt(dx * dx + dy * dy) - c;
                    if (d < 15.4) bad += $" encosta {w}×{h} u={u:0.000} d={d:0.0}";
                    last = p;
                }
                if (Math.Abs(first.X + last.X) > .01 || Math.Abs(first.Y - last.Y) > .01) bad += " lados diferentes";
            }
        Check("o caminho por baixo contorna a pílula sem salto nem encostar", bad == "", bad.Length > 200 ? bad[..200] : bad);
    }

    static void MiniActorTests()
    {
        _ = System.IO.Packaging.PackUriHelper.UriSchemePack;
        if (Application.Current == null) _ = new Application();
        var pill = new MiniTrack(150, 36, 18);
        MiniScene Scene(double top = -10) => new(pill, new Rect(-700, top, 1400, 800));
        MiniOrbActor Born(MiniScene s, int seed, double dt, double side = -1)
        {
            var orb = new MiniOrbActor(new Random(seed));
            var (r, y) = MiniOrbActor.Fit(36, s.Area.Top, 0);
            orb.Split(s, new MiniDock(new Point(side * pill.Side(y), y), new Vector(side, 0), 8), r, Brushes.Black);
            for (double t = 0; t < 1.2; t += dt) orb.Step(dt, s);
            return orb;
        }
        string stray = "", jumpy = "", lost = "";
        foreach (double top in new[] { -10d, 0 })
            foreach (double side in new[] { -1d, 1 })
                foreach (var act in Enum.GetValues<MiniAct>())
                {
                    if (act == MiniAct.None) continue;
                    const double dt = 1 / 120d;
                    var s = Scene(top); var orb = Born(s, 11, dt, side);
                    orb.Direct(act, MiniActs.Travels(act) || act == MiniAct.Nuzzle ? -side : 1);
                    var last = orb.At; double step = 0;
                    for (double t = 0; t < MiniActs.Length(act) + .8; t += dt)
                    {
                        orb.Step(dt, s);
                        step = Math.Max(step, (orb.At - last).Length); last = orb.At;
                        if (!double.IsFinite(last.X + last.Y) || last.Y - orb.Radius < top - 3 || Math.Abs(last.X) > 140 || last.Y > 100) { stray += $" {act}({last.X:0},{last.Y:0})"; break; }
                    }
                    if (step > 9) jumpy += $" {act} {step:0.0}";
                    var home = orb.Home.Edge + orb.Home.Away * (orb.Home.Gap + orb.Radius);
                    if ((orb.At - home).Length > 5) lost += $" {act} {(orb.At - home).Length:0.0}";
                }
        Check("nenhum gesto sai da tela nem do palco", stray == "", stray);
        Check("nem dá salto de um quadro para o outro", jumpy == "", jumpy);
        Check("todos terminam em casa", lost == "", lost);

        // O relógio fino entrega 60 tiques regulares; o timer comum pulava para 31 ms.
        {
            var at = new List<double>(); var w = System.Diagnostics.Stopwatch.StartNew();
            var fine = new FineClock(() => { lock (at) at.Add(w.Elapsed.TotalMilliseconds); });
            bool has = fine.Start(MotionHost.Even * 1000);
            Thread.Sleep(700); fine.Stop(); Thread.Sleep(60);
            int n; lock (at) n = at.Count;
            Thread.Sleep(80);
            Check("o relógio fino dá uns 60 tiques por segundo", !has || n is > 30 and < 50, n.ToString());
            Check("e para quando ninguém o usa", at.Count == n);
            fine.Start(MotionHost.Even * 1000); Thread.Sleep(200); fine.Stop();
            Check("e volta quando alguém pede de novo", !has || at.Count > n + 5, (at.Count - n).ToString());
        }

        // A esfera da seção: devagar só enquanto nada além das cores anda.
        {
            var ball = new OrbSphere(); bool rest = ball.Drifting;
            ball.Look(new Point(400, 40));
            Check("a esfera do Orb só desacelera com o olhar parado", rest && !ball.Drifting);
        }

        // Encaixado na borda de baixo: nenhum gesto cobre o horário nem sai da bolsa, em qualquer altura da pílula.
        {
            string over = "", away = "", leap = "", upside = "";
            foreach (double h in new[] { 20d, 28, 36, 44, 56 })
            {
                var body = new MiniTrack(Math.Max(120, h * 6), h, h / 2);
                var s = new MiniScene(body, new Rect(-700, -10, 1400, 800)) { Music = true, Bass = .8 };
                var (r, seat) = MiniOrbActor.Seat(h, 0);
                double clock = h / 2 + IslandWindow.ClockSize(h) * .37, deep = h + MiniOrbActor.PouchDeep(h, r, seat);
                var orb = new MiniOrbActor(new Random(3));
                orb.Split(s, new MiniDock(new Point(0, h), new Vector(0, 1), 0) { Seat = seat }, r, Brushes.Black);
                double before = 0, most = 0;
                for (int i = 0; i < 120; i++) { orb.Step(1 / 120d, s); most = Math.Max(most, orb.Pouch - before); before = orb.Pouch; }
                if (most > .12 || Math.Abs(orb.Pouch - 1) > .02) leap += $" {h}: {most:0.00} {orb.Pouch:0.00}";
                foreach (var act in Enum.GetValues<MiniAct>())
                {
                    if (act == MiniAct.None) continue;
                    orb.Direct(act, 1);
                    for (double t = 0; t < MiniActs.Length(act) + .4; t += 1 / 60d)
                    {
                        orb.Step(1 / 60d, s with { Cursor = new Point(60 * Math.Sin(t * 5), -40) });
                        if (orb.At.Y - r < clock) over += $" {h}/{act}";
                        if (Math.Abs(orb.At.X) > r * .25 || orb.At.Y + r > deep + r * .2) away += $" {h}/{act}";
                    }
                }
                // A ilha abre no meio de um pulo: a borda desce e alcança a bolsa, que não pode virar para cima do horário.
                foreach (double later in new[] { .05, .1, .15, .2, .3, .4 })
                {
                    orb.Direct(MiniAct.Hop, 1);
                    for (double t = 0, grown = h; t < MiniActs.Length(MiniAct.Hop); t += 1 / 60d)
                    {
                        if (t > later) grown += h / 30;
                        orb.Step(1 / 60d, s with { Pill = new MiniTrack(body.W, grown, h / 2) });
                        if (orb.Bag() is { Transform: MatrixTransform { Matrix.M22: <= 0 } }) { upside += $" {h}/{later}"; break; }
                    }
                    for (int i = 0; i < 60; i++) orb.Step(1 / 60d, s);
                }
                orb.Join(s, Brushes.Black); int n = 0;
                while (orb.Step(1 / 60d, s) && n < 100) n++;
                if (orb.State != MiniOrbActor.Phase.Hidden || n > 24) leap += $" {h}: saída {n}";
            }
            Check("a ilha abrindo no meio de um pulo não vira a bolsa dele", upside == "", upside);
            Check("encaixado, nenhum gesto cobre o horário", over == "", over.Length > 200 ? over[..200] : over);
            // O palco encaixado é justo: tudo que ele desenha, até a última faísca, tem de caber.
            string cut = "";
            foreach (double h in new[] { 20d, 36, 56 })
            {
                var (r, seat) = MiniOrbActor.Seat(h, 0);
                var room = IslandWindow.MiniDockRoom(r, h);
                foreach (var cue in Enum.GetValues<MiniCue>())
                    foreach (int side in new[] { -1, 1 })
                    {
                        var sparks = new MiniSparks(new Random(5));
                        sparks.Burst(cue, new Point(side * r * .25, h + seat), r, side);
                        for (int i = 0; i < 150 && sparks.Step(1 / 60d); i++)
                        {
                            var art = new DrawingGroup();
                            using (var dc = art.Open()) { sparks.Draw(dc, Brushes.White, Brushes.White, true); sparks.Draw(dc, Brushes.White, Brushes.White, false); }
                            if (art.Bounds is { IsEmpty: false } b && (b.Left < room.Left || b.Right > room.Right)) { cut += $" {h}/{cue}: {b.Left:0}..{b.Right:0} em {room.Right:0}"; break; }
                        }
                    }
                var full = new Rect(room.X, h, room.Width, room.Bottom - h);
                if (full.Height < 2 * r + 34) cut += $" {h}: baixo {full.Height:0}";
            }
            Check("o palco encaixado não corta nenhuma faísca", cut == "", cut.Length > 200 ? cut[..200] : cut);
            Check("nem sai da bolsa", away == "", away.Length > 200 ? away[..200] : away);
            Check("a bolsa nasce e some sem salto", leap == "", leap);
            string odd = "";
            foreach (double c in new[] { 1d, 3.6, 12, 26 })
                foreach (double bowl in new[] { 9d, 14.8, 22 })
                    foreach (double reach in new[] { bowl + 3, 30, 46 })
                    {
                        if (reach < bowl + 3) continue;
                        var b = MiniOrbActor.Bowl(c, bowl, reach).Bounds;
                        if (!double.IsFinite(b.Width) || Math.Abs(b.Bottom - c - bowl) > .3 || Math.Abs(b.Left + reach) > .3 && b.Left > -reach || Math.Abs(b.Left + b.Right) > .01) odd += $" {c}/{bowl}/{reach}: {b}";
                    }
            Check("a bolsa é inteira e simétrica em qualquer tamanho", odd == "", odd);
        }

        // Interromper no pior momento: o que sobrou do gesto se desfaz, não some.
        {
            const double dt = 1 / 120d; var s = Scene(); double worst = 0; string where = "";
            var rng = new Random(4); var acts = Enum.GetValues<MiniAct>().Where(a => a != MiniAct.None).ToArray();
            var orb = Born(s, 9, dt); var last = orb.At;
            for (int i = 0; i < 160; i++)
            {
                var act = acts[rng.Next(acts.Length)];
                var prev = orb.Doing; orb.Direct(act, rng.Next(2) * 2 - 1);
                for (double t = 0, stop = rng.NextDouble() * 1.6; t < stop; t += dt) { orb.Step(dt, s); double d = (orb.At - last).Length; if (d > worst) (worst, where) = (d, $"{act} t={t:0.000} de ({last.X:0},{last.Y:0}) a ({orb.At.X:0},{orb.At.Y:0}) antes {prev}"); last = orb.At; }
            }
            Check("trocar de gesto no meio não teleporta", worst < 12, $"{worst:0.0} DIP em {where}");
        }
        // Uma hora de vida em ritmo lento, com o mouse passeando: sem travar, sem se perder, sempre com o que fazer.
        {
            var s = Scene(); var orb = Born(s, 21, 1 / 60d); var did = new HashSet<MiniAct>(); bool sane = true, slept = false; var rng = new Random(8);
            for (int i = 0; i < 3600 * 30; i++)
            {
                double t = i / 30d; bool visit = t % 240 < 40;
                // Uma visita de gente: chega, para e olha, acaricia, brinca por cima e vai embora.
                double v = t % 240;
                var cursor = !visit ? new Point(500, 500) : v < 2 ? new Point(-400 + 130 * v, 30) : v < 9 ? new Point(-140, 30) : v < 18 ? new Point(-97 + 9 * Math.Sin(v * 11), 20)
                    : v < 24 ? new Point(-260, 90) : v < 34 ? new Point(-97 + 45 * Math.Sin(v * 8), 20) : new Point(-300, 200);
                orb.Step(1 / 30d, s with { Cursor = cursor, CursorFixed = cursor, Music = t % 900 > 700, Night = t > 3000 });
                did.Add(orb.Doing); slept |= orb.Soul.Asleep;
                sane &= double.IsFinite(orb.At.X + orb.At.Y) && Math.Abs(orb.At.X) < 160 && orb.At.Y is > 0 and < 110;
            }
            Check("uma hora inteira de vida sem se perder", sane);
            Check("viveu: muitos gestos diferentes e pelo menos um cochilo", did.Count > 18 && slept, $"{did.Count} gestos, dormiu {slept}: {string.Join(",", did)}");
        }
        {
            var s = Scene(); var orb = Born(s, 2, 1 / 60d);
            orb.Step(1 / 60d, s with { Pressed = true }); var held = orb.At;
            for (int i = 0; i < 90; i++) orb.Step(1 / 60d, s with { Pressed = true, Cursor = new Point(-90, 40) });
            Check("com o botão apertado ele não foge do clique", (orb.At - held).Length < 2.5, (orb.At - held).Length.ToString("0.0"));
            orb.Join(s, Brushes.Black); int n = 0;
            while (orb.Step(1 / 60d, s) && n < 100) n++;
            Check("volta para a ilha depressa e some", orb.State == MiniOrbActor.Phase.Hidden && n < 24, n.ToString());
            orb.Tell(OrbNews.DownloadDone);
            orb.Split(s, new MiniDock(new Point(-75, 18), new Vector(-1, 0), 8), 14, Brushes.Black);
            bool cheered = false;
            for (int i = 0; i < 180; i++) { orb.Step(1 / 60d, s); cheered |= orb.Doing == MiniAct.Cheer; }
            Check("a novidade que chegou com ele escondido é comemorada na volta", cheered);
        }
        {
            var quiet = Scene() with { Quiet = true }; var orb = Born(quiet, 6, 1 / 60d); bool acted = false;
            for (int i = 0; i < 60 * 90; i++) { orb.Step(1 / 60d, quiet); acted |= orb.Doing != MiniAct.None; }
            Check("em foco ou tela cheia ele não inventa nada", !acted);
            Check("parado, pede poucos quadros", orb.Pace >= 1 / 45d, orb.Pace.ToString("0.000"));
        }
        {
            // Ninguém no PC: dorme, assenta e libera o relógio, mesmo com o cursor esquecido em cima dele. Uma novidade ainda o acorda.
            var s = Scene(); var orb = Born(s, 5, 1 / 60d); var away = s with { Away = true, Cursor = orb.At, Quiet = true };
            double took = 0;
            for (; took < 30 && !orb.Resting; took += 1 / 30d) orb.Step(1 / 30d, away);
            Check("sem ninguém no PC ele dorme e libera o relógio", orb.Resting && orb.Soul.Asleep && took < 15, took.ToString("0.0"));
            var last = orb.At; bool moved = false;
            for (int i = 0; i < 60; i++) { orb.Step(1 / 12d, away); moved |= (orb.At - last).Length > 1.5; last = orb.At; }
            Check("e continua assim, quase imóvel", orb.Resting && !moved);
            // A ilha abriu antes de ele notar a volta: entrar e sair pedem quadros, ou ele travava no meio do caminho.
            orb.Join(s, Brushes.Black); bool leaves = !orb.Resting;
            for (int i = 0; i < 6; i++) orb.Step(1 / 60d, s);
            orb.Split(s, orb.Home, orb.Radius, Brushes.Black); leaves &= !orb.Resting;
            for (int i = 0; i < 180; i++) orb.Step(1 / 60d, s);
            Check("dormindo, ele ainda entra e sai da ilha quando ela abre", leaves && orb.State == MiniOrbActor.Phase.Free && !orb.Resting);
            for (int i = 0; i < 60 * 30 && !orb.Resting; i++) orb.Step(1 / 30d, away);
            orb.Tell(OrbNews.UserBack); bool hop = false;
            for (int i = 0; i < 60; i++) { orb.Step(1 / 60d, s); hop |= orb.Doing == MiniAct.Hop; }
            Check("quando a pessoa volta, acorda e comemora", hop && !orb.Resting && !orb.Soul.Asleep);
        }
        foreach (double top in new[] { 0d, -10 })
        {
            var (r, y) = MiniOrbActor.Fit(36, top, 1);
            Check($"com chapéu ele cabe abaixo do alto da tela ({top})", y - r * 2 >= top && r > 11, $"r {r:0.0} y {y:0.0}");
        }
    }
}
