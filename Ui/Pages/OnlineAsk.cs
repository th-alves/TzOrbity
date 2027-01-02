namespace TzOrbity;

/// <summary>Uma pergunta no lugar dos widgets do Início: o título, o que cada parte quer dizer e dois botões.</summary>
public abstract class Ask : Grid
{
    protected Ask(string question, (string Icon, Brush Ink, string Title, string Text)[] parts, string where, string no, string yes, Action<bool> answer)
    {
        Margin = new Thickness(8, 4, 8, 4);
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = K.GL("*") });
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Children.Add(K.T(question, 15, K.Fg, true));

        var what = new Grid { VerticalAlignment = VerticalAlignment.Center };
        void Item(int col, string icon, Brush ink, string title, string text)
        {
            what.ColumnDefinitions.Add(new ColumnDefinition { Width = K.GL("*") });
            var g = K.Cols("auto", "*");
            g.Margin = new Thickness(col == 0 ? 0 : 10, 0, 0, 0);
            var badge = AyaKit.Badge(icon, ink, 30, 15);
            badge.VerticalAlignment = VerticalAlignment.Top;
            g.Children.Add(badge);
            var words = new StackPanel { Margin = new Thickness(9, 0, 0, 0) };
            words.Children.Add(K.T(title, 12.5, K.Fg, true));
            var help = K.T(text, 11, K.Dim);
            help.TextWrapping = TextWrapping.Wrap;
            help.TextTrimming = TextTrimming.None;
            words.Children.Add(help.M(0, 2, 0, 0));
            g.Children.Add(words.At(col: 1));
            what.Children.Add(g.At(col: col));
        }
        for (int i = 0; i < parts.Length; i++) Item(i, parts[i].Icon, parts[i].Ink, parts[i].Title, parts[i].Text);
        Children.Add(what.At(row: 1));

        var foot = K.Cols("*", "auto", "auto");
        var later = K.T(where, 11, K.Dim);
        later.TextWrapping = TextWrapping.Wrap;
        later.VerticalAlignment = VerticalAlignment.Center;
        foot.Children.Add(later);
        foot.Children.Add(AyaKit.Pill(no, () => answer(false), K.Fg, K.CardStrong, 32, 12, 16).M(12, 0, 0, 0).At(col: 1));
        foot.Children.Add(AyaKit.Pill(yes, () => answer(true), K.Accent, null, 32, 12, 16).M(8, 0, 0, 0).At(col: 2));
        Children.Add(foot.At(row: 2));
    }
}

/// <summary>
/// Primeira abertura: pergunta se a ilha pode buscar clima, letras e capas de vídeo, dizendo o que vai e para quem.
/// Nada é enviado antes da resposta (<see cref="AppSettings.OnlineAsked"/>).
/// </summary>
/// <param name="next">Depois de gravada a resposta.</param>
public sealed class OnlineAsk(Action next) : Ask("A ilha pode buscar isto na internet?", new[]
    {
        ("partly", (Brush)K.Sky, "Clima", "O Open-Meteo recebe a cidade escolhida, não a sua localização."),
#if !LOJA
        ("lyrics", K.Green, "Letras", "O LRCMux e o LRCLIB recebem título, artista, álbum e duração da música."),
#else
        ("lyrics", K.Green, "Letras", "O LRCLIB recebe título, artista, álbum e duração da música."),
#endif
        ("video", K.Red, "Capas de vídeo", "O YouTube recebe o título. Outros sites, o endereço do vídeo.")
    }, "Dá para mudar cada um em Configurações, Privacidade e dados.", "Não permitir", "Permitir", allow =>
    {
        Settings.Current.AnswerOnline(allow);
        Settings.Apply(SettingsChange.Service);
        next();
    });

#if !LOJA
/// <summary>
/// Quem avisa: só a ilha, ou a ilha e o Windows. Nada muda no Windows antes da resposta (<see cref="AppSettings.OnlyIslandAsked"/>).
/// </summary>
/// <param name="next">Depois de gravada a resposta.</param>
public sealed class AlertsAsk(Action next) : Ask("Onde você quer ver os avisos?", new[]
    {
        ("bell", (Brush)K.Violet, "Só na ilha", "O Windows não mostra nem toca os avisos enquanto o TzOrbity está aberto. Ao fechar, tudo volta."),
        ("copy", K.Sky, "Na ilha e no Windows", "Cada aviso aparece duas vezes: na ilha e no canto da tela.")
    }, "Dá para mudar em Configurações, Notificações.", "Nos dois", "Só na ilha", only =>
    {
        Settings.Current.AnswerAlerts(only);
        Settings.Apply(SettingsChange.Service);
        next();
    });
#endif
