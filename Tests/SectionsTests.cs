using System.Windows;

namespace TzOrbity.Tests;

partial class Program
{
    // A página Seções: arrastar, ocultar, voltar, desfazer e restaurar, pelos mesmos métodos do mouse.
    static void SectionsPage(SettingsWindow window, Action pump)
    {
        var s = Settings.Current;
        var (order, modules, anim, selected) = (s.NavOrder, s.Modules, s.Animations, s.EyesEnabled);
        try
        {
            (s.NavOrder, s.Modules, s.Animations) = (new(), new(), false);
            window.SelectPageForShot("geral");
            window.SelectPageForShot("modulos");
            window.UpdateLayout();
            pump();
            var b = window.BoardForTest!;
            var all = Modules.All.Select(m => m.Id).ToArray();
            Check("Seções: todas na barra, numeradas, e nada para restaurar", b.Shown.SequenceEqual(all) && b.CountsForTest == $"{Modules.All.Length}/0"
                && b.NumberOf("home") == "01" && b.NumberOf("orb") == $"{Array.IndexOf(all, "orb") + 1:00}" && !b.Restore.IsEnabled && !b.CanUndo, b.CountsForTest);

            double first = b.PlaceOf(all[0]).Top;
            Point Mid(int row) => new(60, first + row * 44 + 22);
            b.Begin("focus", new Vector(30, 22));
            b.DragTo(Mid(0));
            Check("arrastando, os outros abrem espaço e a prévia acompanha", b.Shown.Take(3).SequenceEqual(new[] { "focus", "home", "media" })
                && b.RailForTest.SequenceEqual(b.Shown) && b.NumberOf("home") == "02", string.Join(",", b.Shown));
            Check("a ilha de verdade só muda ao soltar", Modules.Order().First() == "home");
            b.Cancel();
            Check("cancelar devolve tudo", b.Shown.SequenceEqual(all) && !b.CanUndo && b.RailForTest.SequenceEqual(all));

            b.Begin("focus", new Vector(30, 22));
            b.DragTo(Mid(0));
            b.Release();
            window.Flush();
            Check("soltar grava a ordem", Modules.Order().First() == "focus" && b.CanUndo && b.Current == "focus" && b.Restore.IsEnabled);

            b.Begin("mixer", new Vector(30, 22));
            b.DragTo(Mid(0));
            b.DragTo(Mid(7));
            b.Release();
            Check("arrastar e devolver ao mesmo lugar mantém o Desfazer à vista", b.UndoShown && Modules.Order().First() == "focus");

            var home = b.PlaceOf("media");
            b.Set("media", false);
            window.Flush();
            Check("desligar leva a seção para as ocultas", !s.IsOn("media") && b.Hidden.SequenceEqual(new[] { "media" }) && b.CountsForTest == $"{Modules.All.Length - 1}/1"
                && b.PlaceOf("media").Left > home.Right && !b.RailForTest.Contains("media"), b.PlaceOf("media").ToString());
            b.Set("media", true);
            Check("religar devolve à última posição", b.Shown.ToList().IndexOf("media") == 2 && b.PlaceOf("media") == home, string.Join(",", b.Shown));
            b.Undo(); b.Undo(); b.Undo();
            window.Flush();
            Check("desfazer volta a ordem e o que estava ligado", b.Shown.SequenceEqual(all) && Modules.Order().SequenceEqual(all) && !b.CanUndo);

            b.Begin("system", new Vector(30, 22));
            b.DragTo(new Point(b.ActualWidth - 40, 500));
            b.Release();
            Check("soltar no painel das ocultas oculta", b.Hidden.SequenceEqual(new[] { "system" }));
            b.Begin("system", new Vector(30, 22));
            b.DragTo(Mid(1));
            b.Release();
            window.Flush();
            Check("e trazer de volta põe onde soltou", s.IsOn("system") && b.Shown.ToList().IndexOf("system") == 1, string.Join(",", b.Shown));

            b.Select("inbox");
            b.HoverLine("mixer");
            Check("o mouse acende a seção na prévia", b.Lit == "mixer" && b.Current == "inbox");
            b.HoverLine(null);
            Check("sem o mouse vale a escolhida", b.Lit == "inbox");
            b.MoveBy("home", -1);
            Check("no topo, subir não muda nada", b.Shown[0] == "home");

            foreach (var id in all) b.Set(id, false);
            window.Flush();
            Check("tudo oculto: sem escolhida e sem erro", b.CountsForTest == $"0/{Modules.All.Length}" && b.Current == null && b.RailForTest.Count == 0);
            b.RestoreDefault();
            window.Flush();
            Check("restaurar traz todas na ordem original", b.Shown.SequenceEqual(all) && all.All(s.IsOn) && !b.Restore.IsEnabled && b.CanUndo);

            s.Modules["mirror"] = false;
            Settings.Apply(SettingsChange.Modules);
            pump();
            Check("mudança feita na ilha aparece aqui e zera o desfazer", b.Hidden.SequenceEqual(new[] { "mirror" }) && !b.CanUndo, b.CountsForTest);
        }
        finally
        {
            (s.NavOrder, s.Modules, s.Animations, s.EyesEnabled) = (order, modules, anim, selected);
            Settings.Apply(SettingsChange.Modules | SettingsChange.Motion);
            pump();
        }
    }

    // Modo leve: o que ele desliga, o que devolve e o que fica do jeito que a pessoa deixou.
    static void LightModePage(SettingsWindow window, Action pump)
    {
        var a = new AppSettings { OrbAlways = true, WindowShadow = false };
        LightMode.Switch(a, true);
        Check("modo leve desliga tudo o que pesa", LightMode.All.All(x => !x.Get(a)) && a.LightMode && a.LightOff.Contains("escuta") && !a.LightOff.Contains("sombra"),
            string.Join(",", a.LightOff));
        Check("ligar de novo não perde as escolhas", LightMode.Switch(a, true) == SettingsChange.None && a.LightOff.Contains("animacoes"));
        a.EyesEnabled = true;
        LightMode.Reconcile(a);
        a.EyesEnabled = false;
        var b = System.Text.Json.JsonSerializer.Deserialize<AppSettings>(System.Text.Json.JsonSerializer.Serialize(a))!;
        LightMode.Switch(b, false);
        Check("ao desligar volta só o que ele desligou, mesmo depois de reabrir", b.Animations && b.OrbAlways && b.LiveGlass && b.SoundBars && !b.WindowShadow && !b.EyesEnabled
            && !b.LightMode && b.LightOff.Count == 0);
        var hidden = new AppSettings { LightMode = true, OrbAlways = false, LightOff = new() { "escuta" } };
        Check("backup não esconde o microfone no modo leve", BackupReview.Lines(hidden, new AppSettings()).Contains("Escutar sempre: ligado"));

        var s = Settings.Current;
        bool anim = s.Animations;
        try
        {
            window.SelectPageForShot("desempenho");
            pump();
            if (!s.LightMode) LightMode.Toggle();
            pump();
            Check("o botão do topo desliga de verdade", s.LightMode && !s.Animations && !s.SoundBars && !s.LiveGlass);
            LightMode.Toggle();
            pump();
            Check("e devolve", !s.LightMode && s.Animations == anim && s.SoundBars && s.LiveGlass);
        }
        finally { if (s.LightMode) LightMode.Toggle(); }
    }
}
