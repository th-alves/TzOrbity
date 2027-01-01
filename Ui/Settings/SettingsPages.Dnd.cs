using System.Windows.Automation;
using System.Windows.Threading;

namespace TzOrbity;

sealed partial class SettingsPage
{
    static readonly (string Label, int Minutes)[] DndDurations =
    {
        ("15 min", 15), ("30 min", 30), ("1 hora", 60), ("2 horas", 120), ("Até amanhã", Dnd.UntilMorning), ("Até desligar", Dnd.UntilOff)
    };

    public void DoNotDisturb()
    {
        DndNow();
        DndSchedule();

        var auto = Section("Ligar sozinho");
        Switch(auto, "Em chamadas e reuniões", "Liga enquanto outro programa usa o microfone. Precisa de \"Mostrar quem usa o microfone\", em Privacidade e dados.",
            () => S.MicDnd, v => { S.MicDnd = v; Hub.EvaluateDnd(); }, SettingsChange.Service, "reunião silêncio microfone dnd", () => S.MonitorMicrophone);
        Switch(auto, "Durante o foco", "Liga com o Pomodoro e mostra um resumo quando o foco acaba.",
            () => S.FocusDnd, v => { S.FocusDnd = v; Hub.EvaluateDnd(); }, SettingsChange.Service, "silêncio dnd pomodoro");
        Switch(auto, "Jogando em tela cheia", "Precisa do \"Modo jogo automático\", em Jogos e energia.",
            () => (S.GameDefaultActions & GameActions.HoldBanners) != 0,
            v => S.GameDefaultActions = v ? S.GameDefaultActions | GameActions.HoldBanners : S.GameDefaultActions & ~GameActions.HoldBanners,
            SettingsChange.Behavior, "jogo avisos segurar", () => S.GameMode);

        var quiet = Section("Como silenciar");
        Segmented(quiet, "Avisos que chegarem", "\"Mostrar sem som\": o aviso aparece na ilha, calado.",
            new[] { ("Não mostrar", false), ("Mostrar sem som", true) },
            () => S.DndSoundOnly, v => { S.DndSoundOnly = v; Hub.EvaluateDnd(); }, SettingsChange.Service, "estilo silêncio banner");
        Switch(quiet, "Resumo quando acabar", "Um só aviso diz quantos chegaram. Você lê todos na página Notificações da ilha.",
            () => S.DndSummary, v => S.DndSummary = v, SettingsChange.Service, "resumo dnd");
        Switch(quiet, "Silenciar também o computador", "Tira todo o som do computador quando você liga o silêncio ou no horário marcado, e devolve depois. Nem os avisos que podem interromper fazem som.",
            () => S.DndMutePc, v => { S.DndMutePc = v; Hub.EvaluateDnd(); }, SettingsChange.Service, "mudo volume som pc");

        var pass = Section("Quem pode interromper");
        Switch(pass, "Meus alarmes", "Timer, fim do foco, tarefas com hora e compromissos da agenda.",
            () => S.DndAlarms, v => S.DndAlarms = v, SettingsChange.Service, "exceção alarme timer agenda");
        Switch(pass, "Bateria acabando", "", () => S.DndBattery, v => S.DndBattery = v, SettingsChange.Service, "exceção energia crítica");
        Switch(pass, "Quem insiste", "Se a mesma pessoa mandar 3 mensagens em 5 minutos, a terceira passa.",
            () => S.DndRepeat, v => S.DndRepeat = v, SettingsChange.Service, "exceção repetida urgente");
        var names = Field("Pessoas e aplicativos que sempre passam", () => S.DndAllow, v => S.DndAllow = v, multiline: true);
        Row(pass, "Sempre deixar passar", "Um nome por linha: uma pessoa, um grupo ou um aplicativo. Basta parte do nome.",
            keys: "exceção favoritos contatos permitidos").Below(names);
    }

    // ---------------- cartão de agora ----------------

    void DndNow()
    {
        var now = Section("Agora");
        var violet = K.Violet;

        var disc = new Border { Width = 56, Height = 56, CornerRadius = new CornerRadius(28), VerticalAlignment = VerticalAlignment.Center };
        var title = K.T("", 19, K.Fg, true);
        var why = K.T("", 12.5, K.Label);
        why.Margin = new Thickness(0, 3, 0, 0);
        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 12, 0) };
        texts.Children.Add(title);
        texts.Children.Add(why);
        var main = SettingsUi.MakeButton("Ligar", () => { Dnd.Toggle(); Sync(); });
        main.MinWidth = 110;
        main.VerticalAlignment = VerticalAlignment.Center;

        var head = K.Cols("auto", "*", "auto");
        head.Children.Add(disc);
        head.Children.Add(texts.At(col: 1));
        head.Children.Add(main.At(col: 2));

        var chips = new WrapPanel { Margin = new Thickness(0, 16, 0, 0) };
        var painters = new List<Action>();
        foreach (var (label, minutes) in DndDurations)
        {
            var b = SettingsUi.MakeButton(label, () => { S.DndMinutes = minutes; Dnd.On(minutes); Sync(); });
            b.Margin = new Thickness(0, 0, 8, 8);
            AutomationProperties.SetName(b, "Silenciar por " + label);
            chips.Children.Add(b);
            painters.Add(() =>
            {
                bool on = Dnd.ManualNow && S.DndMinutes == minutes;
                b.Background = on ? AyaKit.Soft(violet, 0x3D) : K.Raised;
                b.BorderBrush = on ? violet : K.StrokeHi;
            });
        }

        var hero = new StackPanel { Margin = new Thickness(0, 4, 0, 0) };
        hero.Children.Add(head);
        hero.Children.Add(chips);
        Row(now, "", keys: "não perturbe silêncio ligar duração tempo lua dnd", searchTitle: "Não Perturbe agora").Below(hero);

        Slider(now, "Outra duração", "", 5, 480, () => S.DndCustom, v => S.DndCustom = (int)v, new AppSettings().DndCustom, "min",
            SettingsChange.Service, keys: "duração personalizada silêncio");
        Row(now, "Ligar por esse tempo", "A lua no topo da ilha passa a usar o último tempo escolhido.",
            SettingsUi.MakeButton("Ligar", () => { _win.Flush(); S.DndMinutes = S.DndCustom; Dnd.On(S.DndCustom); Sync(); }), "duração personalizada");

        _syncs.Add(() =>
        {
            bool on = Dnd.Active;
            var icon = Ico.Make("moon", 26, on ? violet : K.Label, 1.7);
            icon.HorizontalAlignment = HorizontalAlignment.Center;
            icon.VerticalAlignment = VerticalAlignment.Center;
            disc.Child = icon;
            disc.Background = on ? AyaKit.Soft(violet, 0x33) : K.Raised;
            title.Text = on ? "Silêncio ligado" : "Tudo liberado";
            int held = Hub.HeldCount;
            why.Text = on ? Dnd.Why() + (held > 0 ? held == 1 ? " · 1 aviso esperando" : $" · {held} avisos esperando" : "")
                : "Escolha por quanto tempo quer silêncio.";
            SettingsUi.SetLabel(main, on ? "Desligar" : "Ligar");
            foreach (var paint in painters) paint();
        });

        // O prazo vence e a chamada começa sem ninguém mexer nos ajustes: a página acompanha enquanto está aberta.
        var clock = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
        clock.Tick += (_, _) => Sync();
        void Later() => now.View.Dispatcher.BeginInvoke(Sync);
        _show.Add(() => { Dnd.Changed += Later; Hub.HeldChanged += Later; clock.Start(); Sync(); });
        _hide.Add(() => { Dnd.Changed -= Later; Hub.HeldChanged -= Later; clock.Stop(); });
    }

    // ---------------- horário ----------------

    void DndSchedule()
    {
        var plan = Section("Horário de silêncio");
        Switch(plan, "Silenciar todo dia no mesmo horário", "Bom para dormir ou para o expediente.",
            () => S.DndSchedule, v => { S.DndSchedule = v; S.DndSkipUntil = null; Hub.EvaluateDnd(); }, SettingsChange.Service, "agendar dormir noite automático");

        var halves = Enumerable.Range(0, 48).Select(i => $"{i / 2:00}:{i % 2 * 30:00}").ToArray();
        void Clock(string title, Func<int> get, Action<int> set)
        {
            var pick = new Dropdown(title) { Width = 110, VerticalAlignment = VerticalAlignment.Center };
            pick.Picked += i => { set(i * 30); S.DndSkipUntil = null; Hub.EvaluateDnd(); Changed(SettingsChange.Service); };
            var row = Row(plan, title, "", pick, "horário silêncio");
            _syncs.Add(() => { pick.SetItems(halves, get() / 30, S.DndSchedule); row.SetActive(S.DndSchedule); });
        }
        Clock("Começa às", () => S.DndFrom, v => S.DndFrom = v);
        Clock("Termina às", () => S.DndTo, v => S.DndTo = v);

        var days = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        string[] names = { "Domingo", "Segunda", "Terça", "Quarta", "Quinta", "Sexta", "Sábado" };
        for (int d = 0; d < 7; d++)
        {
            int bit = 1 << d;
            var b = SettingsUi.MakeButton(names[d][..1], () => { S.DndDays ^= bit; S.DndSkipUntil = null; Hub.EvaluateDnd(); Changed(SettingsChange.Service); });
            b.Width = 32;
            b.Padding = new Thickness(0);
            b.Margin = new Thickness(6, 0, 0, 0);
            b.ToolTip = names[d];
            days.Children.Add(b);
            _syncs.Add(() =>
            {
                bool on = (S.DndDays & bit) != 0;
                b.Background = on ? AyaKit.Soft(K.Violet, 0x3D) : K.Raised;
                b.BorderBrush = on ? K.Violet : K.StrokeHi;
                AutomationProperties.SetName(b, names[bit == 1 ? 0 : (int)Math.Log2(bit)] + (on ? ", marcado" : ", desmarcado"));
                b.IsEnabled = S.DndSchedule;
                b.Opacity = S.DndSchedule ? 1 : 0.4;
            });
        }
        var week = Row(plan, "Nos dias", "Um horário que vira a noite conta no dia em que começa.", days, "semana dias");
        _syncs.Add(() => week.SetActive(S.DndSchedule));

        // O dia inteiro em meias horas: o que está pintado fica em silêncio.
        var bar = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1, Height = 10 };
        for (int i = 0; i < 48; i++) bar.Children.Add(new Border());
        var scale = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1, Margin = new Thickness(0, 6, 0, 0) };
        foreach (var h in new[] { "0h", "6h", "12h", "18h" }) scale.Children.Add(K.T(h, 11, K.Label));
        var day = new StackPanel();
        day.Children.Add(new Border { CornerRadius = new CornerRadius(5), ClipToBounds = true, Child = bar });
        day.Children.Add(scale);
        Row(plan, "", keys: "linha do tempo", searchTitle: "Dia em silêncio").Below(day);
        _syncs.Add(() =>
        {
            for (int i = 0; i < 48; i++)
            {
                bool on = S.DndSchedule && Dnd.InSchedule(DateTime.Today.AddMinutes(i * 30), S.DndFrom, S.DndTo, 127);
                ((Border)bar.Children[i]).Background = on ? K.Violet : K.Raised;
            }
        });
    }
}
