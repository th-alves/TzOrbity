using System.Diagnostics;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Windows.Media;

namespace TzOrbity.Tests;

static partial class Program
{
    /// <summary>
    /// <c>--media-live</c>: um player de mentira que se anuncia ao Windows antes de ter a faixa, como o Mystify. Usa o serviço de mídia de
    /// verdade, por uns 8 s; fora da bateria porque aparece como player no Windows.
    /// </summary>
    static void MediaLiveTests()
    {
        Console.WriteLine("mídia: player sem faixa pronta");
        if (Application.Current == null) _ = new Application();
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        void Wait(double seconds, Func<bool>? until = null)
        {
            var frame = new DispatcherFrame();
            var end = DateTime.Now.AddSeconds(seconds);
            var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
            t.Tick += (_, _) => { if (DateTime.Now >= end || until?.Invoke() == true) { t.Stop(); frame.Continue = false; } };
            t.Start();
            Dispatcher.PushFrame(frame);
        }
        // O Windows dá ao player um nome que depende de como o teste foi aberto: vale o que não existia antes dele.
        var known = Ids();
        static HashSet<string> Ids() => Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager.RequestAsync().AsTask().Result
            .GetSessions().Select(s => s.SourceAppUserModelId ?? "").ToHashSet();
        var w = new Window { Width = 80, Height = 40, Left = -30000, Top = -30000, WindowStyle = WindowStyle.None, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false, ShowActivated = false };
        w.Show();
        var controls = SystemMediaTransportControlsInterop.GetForWindow(new WindowInteropHelper(w).Handle);
        controls.IsEnabled = true;                         // antes dos botões: na ordem inversa o Windows não lista o player
        controls.IsPlayEnabled = controls.IsPauseEnabled = true;
        controls.PlaybackStatus = MediaPlaybackStatus.Playing;
        Wait(1);
        var mine = Ids().Except(known).ToHashSet();
        Check("o Windows vê o player do ensaio", mine.Count == 1, string.Join(" ", mine));
        long before = Diagnostics.Errors;
        var media = new MediaService { Only = mine.Contains };
        _ = media.StartAsync();
        Wait(3);
        Console.WriteLine($"  sem faixa: sessão={media.HasSession} tocando={media.Playing} título=\"{media.Title}\" erros={Diagnostics.Errors - before}");
        foreach (var e in Diagnostics.Recent(2)) Console.WriteLine("  " + e.Signature);
        Check("player sem faixa não é erro", Diagnostics.Errors == before && media.HasSession);
        var show = controls.DisplayUpdater;
        show.Type = MediaPlaybackType.Music;
        show.MusicProperties.Title = "Faixa do ensaio";
        show.Update();
        Wait(4, () => media.Title == "Faixa do ensaio");
        Check("a faixa aparece quando fica pronta", media.Title == "Faixa do ensaio", media.Title);

        Check("sem duração, a barra de tempo não promete mover", !media.CanSeek || media.Timeline().dur == 0);
        double asked = -1;
        void Publish(double at) => controls.UpdateTimelineProperties(new Windows.Media.SystemMediaTransportControlsTimelineProperties
        {
            StartTime = TimeSpan.Zero, MinSeekTime = TimeSpan.Zero, Position = TimeSpan.FromSeconds(at), MaxSeekTime = TimeSpan.FromSeconds(200), EndTime = TimeSpan.FromSeconds(200)
        });
        controls.PlaybackPositionChangeRequested += (_, e) => asked = e.RequestedPlaybackPosition.TotalSeconds;
        controls.PlaybackStatus = MediaPlaybackStatus.Paused;
        Publish(20);
        Wait(4, () => media.CanSeek && !media.Playing && media.Timeline().dur > 0);
        Check("com duração e pedido aceito, dá para mover", media.CanSeek && media.Timeline() is (20, 200), $"{media.CanSeek} {media.Timeline()}");
        media.Seek(120);
        Check("a barra fica no ponto escolhido enquanto o player não responde", media.Timeline() is (120, 200), media.Timeline().ToString());
        Wait(2, () => asked >= 0);
        Check("o player recebe o ponto escolhido", Math.Abs(asked - 120) < .01, asked.ToString());
        Publish(120);
        Wait(.5);
        Check("depois vale o tempo do player", media.Timeline() is (120, 200), media.Timeline().ToString());
        media.Seek(60);
        Wait(3.6);
        Check("player que ignora o pedido: a barra volta ao tempo real", media.Timeline() is (120, 200), media.Timeline().ToString());
        // Navegador que sai tocando ao mudar o tempo de um vídeo pausado.
        int pauses = 0; bool starts = true;
        controls.ButtonPressed += (_, e) => { if (e.Button == SystemMediaTransportControlsButton.Pause) { pauses++; controls.PlaybackStatus = MediaPlaybackStatus.Paused; } else if (e.Button == SystemMediaTransportControlsButton.Play) controls.PlaybackStatus = MediaPlaybackStatus.Playing; };
        controls.PlaybackPositionChangeRequested += (_, _) => { if (starts) controls.PlaybackStatus = MediaPlaybackStatus.Playing; };
        media.Seek(80); Wait(3);
        Check("o que estava pausado continua pausado depois do salto", pauses == 1 && !media.Playing, $"{pauses} {media.Playing}");
        starts = false; media.Seek(90); Wait(.3); media.PlayPause(); Wait(3);
        Check("mas quem aperta tocar logo depois é atendido", pauses == 1 && media.Playing, $"{pauses} {media.Playing}");
        media.Seek(100); Wait(3);
        Check("e tocando, o salto não pausa", pauses == 1 && media.Playing, $"{pauses} {media.Playing}");
        controls.PlaybackStatus = MediaPlaybackStatus.Paused; Wait(1);
        asked = -1; media.Seek(9999); Wait(2, () => asked >= 0);
        Check("além do fim, vai até o fim", Math.Abs(asked - 200) < .01, asked.ToString());
        asked = -1; media.Seek(double.NaN); Wait(.5);
        Check("valor inválido não manda nada", asked == -1);
        Wait(3.4);      // passa a espera do último salto
        controls.PlaybackRate = 2; controls.PlaybackStatus = MediaPlaybackStatus.Playing; Publish(50); Wait(.5);
        double from = media.Timeline().pos; Wait(2);
        double ran = media.Timeline().pos - from;
        Check("vídeo em velocidade 2x: a barra anda no mesmo passo", ran is > 3.4 and < 4.8, $"{ran:0.0} s em 2 s");
        // Navegador ocupado: a busca da capa demora, e a faixa nova não pode esperar por ela.
        var slow = new TaskCompletionSource<(VideoPlatform, System.Windows.Media.Imaging.BitmapImage?)>();
        int looked = 0; before = Diagnostics.Errors;
        media.FakeArt = (_, stop) => { looked++; return slow.Task.WaitAsync(stop); };
        void Play(string title) { show.MusicProperties.Title = title; show.Update(); }
        var clock = Stopwatch.StartNew(); Play("Vídeo novo"); Wait(6, () => media.Title == "Vídeo novo");
        Check("com a capa demorando, o título novo aparece logo", media.Title == "Vídeo novo" && clock.Elapsed.TotalSeconds < 3.5 && media.Cover == null, $"{clock.Elapsed.TotalSeconds:0.0} s, {looked} busca(s)");
        slow.SetResult((VideoPlatform.YouTube, Art())); Wait(3, () => media.Cover != null);
        Check("e a capa entra quando chega", media.Cover != null && media.Platform == VideoPlatform.YouTube);
        slow = new(); Play("Mais um"); Wait(6, () => media.Title == "Mais um");
        var first = slow; slow = new(); Play("O seguinte"); Wait(6, () => media.Title == "O seguinte");
        first.SetResult((VideoPlatform.Netflix, Art())); Wait(.6);
        Check("a capa atrasada de um vídeo não cai no seguinte, e nada disso é erro", media.Title == "O seguinte" && media.Platform != VideoPlatform.Netflix && media.Cover == null && Diagnostics.Errors == before, $"{media.Title} {media.Platform} erros {Diagnostics.Errors - before}");
        // O navegador manda a própria miniatura e repete o aviso da mesma faixa enquanto a capa boa ainda vem.
        slow = new();
        var shot = new System.Windows.Media.Imaging.PngBitmapEncoder(); var small = new System.IO.MemoryStream();
        shot.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(System.Windows.Media.Imaging.BitmapSource.Create(16, 16, 96, 96, System.Windows.Media.PixelFormats.Bgr24, null, new byte[16 * 16 * 3], 16 * 3)));
        shot.Save(small);
        var pixels = new Windows.Storage.Streams.InMemoryRandomAccessStream(); var into = new Windows.Storage.Streams.DataWriter(pixels);
        into.WriteBytes(small.ToArray()); into.StoreAsync().AsTask().Wait(); pixels.Seek(0);
        show.Thumbnail = Windows.Storage.Streams.RandomAccessStreamReference.CreateFromStream(pixels);
        Play("Com miniatura"); Wait(6, () => media.Title == "Com miniatura" && media.Cover != null);
        int early = media.Cover?.PixelWidth ?? 0;
        show.MusicProperties.AlbumArtist = "canal"; show.Update(); Wait(1);
        slow.SetResult((VideoPlatform.YouTube, Art())); Wait(3, () => media.Platform == VideoPlatform.YouTube);
        Check("o aviso repetido da mesma faixa não perde a capa boa nem a plataforma", early is > 0 and not 64 && media.Platform == VideoPlatform.YouTube && media.Cover is { PixelWidth: 64 }, $"{early} {media.Platform} {media.Cover?.PixelWidth} {looked} busca(s)");
        static System.Windows.Media.Imaging.BitmapImage Art()
        {
            var png = new System.Windows.Media.Imaging.PngBitmapEncoder();
            png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(System.Windows.Media.Imaging.BitmapSource.Create(64, 36, 96, 96, System.Windows.Media.PixelFormats.Bgr24, null, new byte[64 * 36 * 3], 64 * 3)));
            var ms = new System.IO.MemoryStream(); png.Save(ms); ms.Position = 0;
            return MediaService.Decode(ms)!;
        }
        media.Stop();
        controls.IsEnabled = false;
        w.Close();
    }
}
