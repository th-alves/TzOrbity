using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;

namespace TzOrbity;

/// <summary>
/// O volume das vozes da chamada. O Discord só conta quem começou e quem parou de falar; o quanto vem do medidor do Windows, o mesmo
/// da barrinha do mixer: um número por vez, sem abrir o microfone nem ouvir ou guardar som. O que os outros falam chega somado num
/// medidor só: dois ao mesmo tempo mostram o mesmo volume. Funciona só enquanto alguém fala e a ilha mostra.
/// </summary>
public sealed class VoiceLevels
{
    const int EveryMs = 50, SessionsEveryMs = 2000;
    readonly HashSet<object> _watching = new();
    readonly ManualResetEventSlim _wanted = new(false);
    Thread? _thread;
    volatile bool _stopped;
    volatile float _others = -1, _me = -1;

    /// <summary>A voz dos outros, de 0 a 1; vazio = o Windows não tem medidor para ela agora.</summary>
    public double? Others => Fake?.Invoke(false) ?? Read(_others);
    /// <summary>A voz da pessoa deste PC.</summary>
    public double? Me => Fake?.Invoke(true) ?? Read(_me);
    /// <summary>As fotos e os testes põem o volume aqui.</summary>
    internal Func<bool, double?>? Fake;
    /// <summary>Quantas telas pedem o medidor agora.</summary>
    internal int Watchers => _watching.Count;

    double? Read(float v) => Fake != null || v < 0 ? null : Loud(v);

    /// <summary>O ouvido mede em proporção, o medidor em força: sem a curva, uma voz normal mal sairia do zero.</summary>
    internal static double Loud(double peak) => peak <= .002 ? 0 : Math.Clamp(Math.Pow(Math.Min(1, peak), .5) * 1.25, 0, 1);

    /// <summary>Uma parte da tela quer (ou deixou de querer) o volume.</summary>
    public void Watch(object who, bool on)
    {
        lock (_watching)
        {
            if (!(on ? _watching.Add(who) : _watching.Remove(who))) return;
            if (_watching.Count == 0 || _stopped || Fake != null) { _wanted.Reset(); _others = _me = -1; return; }
            _wanted.Set();
            if (_thread != null) return;
            _thread = new Thread(Run) { IsBackground = true, Name = "TzOrbity: medidor de voz", Priority = ThreadPriority.BelowNormal };
            _thread.SetApartmentState(ApartmentState.MTA);
            _thread.Start();
        }
    }

    public void Stop() { _stopped = true; lock (_watching) { _watching.Clear(); } _wanted.Set(); }

    void Run()
    {
        var heard = new List<AudioSessionControl>();
        var spoken = new List<AudioSessionControl>();
        try
        {
            using var devices = new MMDeviceEnumerator();
            long scanned = long.MinValue / 2;
            bool failed = false;
            while (!_stopped)
            {
                if (!_wanted.IsSet) { Drop(heard); Drop(spoken); scanned = long.MinValue / 2; _wanted.Wait(); continue; }
                try
                {
                    if (Environment.TickCount64 - scanned > SessionsEveryMs)
                    {
                        Drop(heard); Drop(spoken);
                        // Todas as saídas e entradas: o Discord pode usar outra que não a padrão do Windows.
                        Find(devices, DataFlow.Render, heard); Find(devices, DataFlow.Capture, spoken);
                        scanned = Environment.TickCount64;
                    }
                    float others = Peak(heard), me = Peak(spoken);
                    if (_wanted.IsSet) { _others = others; _me = me; }
                    failed = false;
                }
                catch (Exception e)
                {
                    // Fone desligado no meio da leitura: procura de novo na próxima volta.
                    if (!failed) Log.Write("medidor de voz: " + e.GetType().Name);
                    Drop(heard); Drop(spoken);
                    failed = true; _others = _me = -1; scanned = Environment.TickCount64;
                }
                Thread.Sleep(EveryMs);
            }
        }
        catch (Exception e) { Log.Write(e); }
        finally { Drop(heard); Drop(spoken); }
    }

    /// <summary>De quem é o som lido: só do Discord. A conferência ao vivo troca pelo próprio processo.</summary>
    internal Func<uint, bool> From = pid => DiscordWire.IsDiscord(pid);

    void Find(MMDeviceEnumerator devices, DataFlow flow, List<AudioSessionControl> into)
    {
        foreach (var device in devices.EnumerateAudioEndPoints(flow, DeviceState.Active))
            using (device)
            {
                SessionCollection sessions;
                try { sessions = device.AudioSessionManager.Sessions; }
                catch (System.Runtime.InteropServices.COMException) { continue; }
                for (int i = 0; i < sessions.Count; i++)
                {
                    var s = sessions[i];
                    bool ours = false;
                    try { ours = s.State != AudioSessionState.AudioSessionStateExpired && From(s.GetProcessID); }
                    finally { if (ours) into.Add(s); else s.Dispose(); }
                }
            }
    }

    static float Peak(List<AudioSessionControl> sessions)
    {
        if (sessions.Count == 0) return -1;
        float top = 0;
        foreach (var s in sessions) top = Math.Max(top, s.AudioMeterInformation.MasterPeakValue);
        return top;
    }

    static void Drop(List<AudioSessionControl> sessions)
    {
        foreach (var s in sessions) try { s.Dispose(); } catch (Exception e) { Log.Write(e); }
        sessions.Clear();
    }
}
