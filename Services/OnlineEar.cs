using System.Text;
using System.Text.Json;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Win32;

namespace TzOrbity;

/// <summary>
/// Transforma a fala em texto com o reconhecimento de voz do Edge, que o Windows já traz (WebView2). Não pesa no PC: quem
/// transcreve é a Microsoft, e por isso só funciona depois do aceite (<see cref="AppSettings.OrbOnline"/>). A página não
/// abre o microfone: recebe só o áudio do pedido, que o Orb já gravou na memória. Tudo aqui roda na thread da ilha.
/// </summary>
public class OnlineEar
{
    /// <summary>
    /// Do 153 em diante o WebView2 usa um serviço novo que recusa a conexão de alguns apps ("network"); sem esta opção ele
    /// volta ao anterior. Falha aberta na Microsoft: MicrosoftEdge/WebView2Feedback, 5724.
    /// </summary>
    const string Arguments = "--disable-features=msSpeechRecognitionServiceUseCetoService";
    /// <summary>".invalid" nunca existe na internet: a página é entregue pelo próprio app.</summary>
    const string Home = "https://fala.tzorbity.invalid/";
    /// <summary>Quantas vezes mais rápido que a fala o áudio é entregue. Medido até 8 sem perder palavra; sem pausa nenhuma, falha.</summary>
    const int Speed = 4;
    /// <summary>Sem pedidos por este tempo, fecha e devolve a memória. Reabrir leva cerca de meio segundo.</summary>
    static readonly TimeSpan Keep = TimeSpan.FromSeconds(60);
    static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TzOrbity", "fala-online");

    /// <summary>O runner troca: a voz sintética deste PC só fala inglês.</summary>
    internal static string Language = SpeechHelp.Language;

    static bool? _available;
    /// <summary>O WebView2 está instalado. O Windows 11 já vem com ele; no 10, quase sempre.</summary>
    public static bool Available
    {
        get
        {
            if (_available is { } known) return known;
            try { _available = CoreWebView2Environment.GetAvailableBrowserVersionString() is { Length: > 0 }; }
            catch (Exception e) { Log.Write("orb: WebView2: " + e.GetType().Name); _available = false; }
            return _available.Value;
        }
    }

    /// <summary>A pessoa aceitou, e dá para usar neste PC.</summary>
    public virtual bool Ready => Settings.Current.OrbOnline && Available;

    CoreWebView2Environment? _env;
    Task<CoreWebView2Controller>? _page;
    DispatcherTimer? _rest;
    TaskCompletionSource<(string Text, string Error)>? _wait;
    int _id;

    /// <summary>A pessoa vai falar: abre a página enquanto isso, para não esperar depois. Nada é enviado aqui.</summary>
    public virtual void Warm()
    {
        if (Ready) _ = Quiet(OpenAsync());
        static async Task Quiet(Task open) { try { await open; } catch (Exception e) { Log.Write("orb: a transcrição não abriu: " + e.Message); } }
    }

    Task<CoreWebView2Controller> OpenAsync()
    {
        if (_rest == null) { _rest = new() { Interval = Keep }; _rest.Tick += (_, _) => { if (_wait == null) Close(); }; }
        _rest.Stop(); _rest.Start();
        if (_page is { IsFaulted: false, IsCanceled: false } open) return open;
        return _page = CreateAsync();
    }

    async Task<CoreWebView2Controller> CreateAsync()
    {
        var env = _env = await CoreWebView2Environment.CreateAsync(null, Folder, new CoreWebView2EnvironmentOptions(Arguments) { IsCustomCrashReportingEnabled = true });
        var options = env.CreateCoreWebView2ControllerOptions();
        options.IsInPrivateModeEnabled = true;
        var page = await env.CreateCoreWebView2ControllerAsync(new IntPtr(-3), options);       // HWND_MESSAGE: nunca aparece na tela
        try
        {
            var web = page.CoreWebView2;
            var s = web.Settings;
            s.AreDevToolsEnabled = s.AreHostObjectsAllowed = s.AreDefaultScriptDialogsEnabled = s.AreDefaultContextMenusEnabled = s.IsReputationCheckingRequired = false;
            web.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All, CoreWebView2WebResourceRequestSourceKinds.All);
            web.WebResourceRequested += (_, e) => e.Response = e.Request.Uri == Home
                ? env.CreateWebResourceResponse(new MemoryStream(Encoding.UTF8.GetBytes(Page)), 200, "OK", "Content-Type: text/html; charset=utf-8\nContent-Security-Policy: default-src 'none'; script-src 'unsafe-inline'")
                : env.CreateWebResourceResponse(null, 403, "Forbidden", "");
            web.NavigationStarting += (_, e) => e.Cancel = e.Uri != Home;
            web.NewWindowRequested += (_, e) => e.Handled = true;
            web.PermissionRequested += (_, e) => e.State = CoreWebView2PermissionState.Deny;     // nem o microfone: o áudio vem do app
            web.WebMessageReceived += (_, e) => { if (e.Source == Home) Take(e.WebMessageAsJson); };
            web.ProcessFailed += (_, e) => { Log.Write("orb: a transcrição caiu: " + e.ProcessFailedKind); if (_page is { IsCompletedSuccessfully: true } now && now.Result == page) Close(); };
            var loaded = new TaskCompletionSource<bool>();
            web.NavigationCompleted += (_, e) => loaded.TrySetResult(e.IsSuccess);
            web.Navigate(Home);
            if (!await loaded.Task.WaitAsync(TimeSpan.FromSeconds(15))) throw new InvalidOperationException("a página não carregou");
            return page;
        }
        catch { page.Close(); throw; }
    }

    /// <summary>Fecha os processos do WebView2.</summary>
    public virtual void Close()
    {
        _rest?.Stop();
        var page = _page;
        (_page, _env) = (null, null);
        _wait?.TrySetResult(("", "network"));
        page?.ContinueWith(p => { try { p.Result.Close(); } catch (Exception e) { Log.Write("orb: fim da transcrição: " + e.Message); } },
            CancellationToken.None, TaskContinuationOptions.OnlyOnRanToCompletion | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Current);
    }

    /// <summary>Os processos abertos agora, para medir.</summary>
    internal IReadOnlyList<int> Processes => _env?.GetProcessInfos().Select(p => p.ProcessId).ToList() ?? [];

    void Take(string json)
    {
        using var said = JsonDocument.Parse(json);
        var r = said.RootElement;
        if (r.GetProperty("id").GetInt32() == _id) _wait?.TrySetResult((r.GetProperty("text").GetString() ?? "", r.GetProperty("error").GetString() ?? ""));
    }

    /// <param name="wav">16 kHz, mono, 16 bits, como o <see cref="SpeechGate.Wav"/> faz.</param>
    /// <returns>Vazio = o serviço respondeu que não ouviu palavras.</returns>
    /// <exception cref="OrbAiException">Não deu para transcrever, com o motivo para mostrar.</exception>
    public virtual async Task<string> HearAsync(byte[] wav, CancellationToken token)
    {
        string error = "";
        // De vez em quando o serviço devolve vazio, ou derruba a primeira conexão, e acerta na seguinte.
        for (int attempt = 0; attempt < 2; attempt++)
        {
            // Desligaram a fala livre no meio: o áudio não sai de novo.
            if (attempt > 0 && !Ready) break;
            string text;
            try { (text, error) = await OnceAsync(wav, token); }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
            catch (Exception e) { Log.Write("orb: transcrição: " + e.GetType().Name + ": " + e.Message); Close(); error = "network"; continue; }
            if (text.Length > 0) return OrbText.Own(text);
            if (error.Length > 0) Log.Write("orb: transcrição: " + error);
        }
        if (error is "" or "no-speech") return "";
        throw new OrbAiException(null, Why(Accepted));
    }

    internal static (string, string) Why(bool accepted) => accepted
        ? ("Não consegui transcrever", "O serviço da Microsoft não respondeu. Confira a internet ou escreva o pedido na ilha.")
        : ("Falta uma permissão do Windows", "Ligue \"Reconhecimento de fala online\" em Privacidade e segurança, Fala.");

    /// <summary>A permissão "Reconhecimento de fala online" do Windows. Quem liga é a pessoa: o app só lê.</summary>
    static bool Accepted
    {
        get
        {
            try { return Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Speech_OneCore\Settings\OnlineSpeechPrivacy", "HasAccepted", 0) is 1; }
            catch (Exception e) when (e is System.Security.SecurityException or IOException) { return true; }
        }
    }

    internal virtual async Task<(string Text, string Error)> OnceAsync(byte[] wav, CancellationToken token)
    {
        var page = await OpenAsync().WaitAsync(token);
        int id = ++_id;
        var wait = _wait = new(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            string sound = Convert.ToBase64String(wav.AsSpan(Math.Min(44, wav.Length)));
            page.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(new { id, lang = Language, speed = Speed, sound }));
            return await wait.Task.WaitAsync(TimeSpan.FromSeconds(8 + wav.Length / 32000.0 / Speed), token);
        }
        catch
        {
            // Desistiram, ou passou do prazo: para de enviar.
            try { page.CoreWebView2.PostWebMessageAsJson("{\"id\":0}"); } catch (Exception e) { Log.Write("orb: transcrição interrompida: " + e.Message); }
            throw;
        }
        finally { if (_wait == wait) _wait = null; _rest?.Stop(); _rest?.Start(); }
    }

    /// <summary>
    /// O áudio vira uma faixa de som, entregue mais rápido que a fala. O reconhecimento só abre quando chega som, por isso o
    /// silêncio antes; o silêncio depois é o que faz a última palavra sair.
    /// </summary>
    const string Page = """
        <!doctype html><meta charset="utf-8"><title>TzOrbity</title><script>
        const web = chrome.webview, wait = ms => new Promise(r => setTimeout(r, ms));
        let rec = null, run = 0;
        web.addEventListener('message', e => {
          run++;
          if (rec) { try { rec.abort() } catch { } rec = null }
          if (e.data.id) hear(e.data, run).catch(x => web.postMessage({ id: e.data.id, text: '', error: String(x) }));
        });
        async function hear({ id, lang, speed, sound }, mine) {
          const raw = atob(sound), pcm = new Int16Array(raw.length >> 1);
          for (let i = 0; i < pcm.length; i++) pcm[i] = raw.charCodeAt(i * 2) | raw.charCodeAt(i * 2 + 1) << 8;
          const track = new MediaStreamTrackGenerator({ kind: 'audio' }), out = track.writable.getWriter(), quiet = new Int16Array(160);
          let step = 0, open = false, over = false, error = '', words = [];
          const put = data => out.write(new AudioData({ format: 's16', sampleRate: 16000, numberOfFrames: 160, numberOfChannels: 1, timestamp: step++ * 10000, data }));
          const live = () => !over && mine === run;
          const r = rec = new webkitSpeechRecognition();
          r.lang = lang; r.continuous = true; r.interimResults = true;
          r.onstart = r.onaudiostart = () => open = true;
          r.onresult = e => words = [...e.results].map(x => x[0].transcript.trim()).filter(Boolean);
          r.onerror = e => error = e.error;
          r.onend = () => {
            over = true; track.stop();
            if (mine === run) { rec = null; web.postMessage({ id, text: error ? '' : words.join(' '), error }) }
          };
          r.start(track);
          while (live() && !open) { await put(quiet); await wait(10) }
          const from = performance.now();
          for (let i = -4800; i < pcm.length && live(); i += 160) {
            const part = new Int16Array(160);
            if (i >= 0) part.set(pcm.subarray(i, i + 160));
            await put(part);
            while (live() && (i + 4960) / 16 / speed > performance.now() - from) await wait(4);
          }
          for (const end = performance.now() + 400; live() && performance.now() < end;) { await put(quiet); await wait(10) }
          if (live()) r.stop();
        }
        </script>
        """;
}
