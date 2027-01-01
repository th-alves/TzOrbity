using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace TzOrbity.Tests;

static partial class Program
{
    /// <summary>
    /// <c>--som-real</c>: o serviço do Mixer no som de verdade deste PC, com um tom baixo tocado pelo próprio teste, e o fechamento da
    /// página da fala livre com o WebView2 de verdade (não abre o microfone nem envia nada). Só mexe no volume do próprio teste.
    /// </summary>
    static void SomRealTests()
    {
        Console.WriteLine("som real: Mixer com um tom deste processo");
        if (Application.Current == null) _ = new Application();
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        void Wait(double seconds, Func<bool>? until = null)
        {
            var frame = new DispatcherFrame();
            var end = DateTime.Now.AddSeconds(seconds);
            var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(30) };
            t.Tick += (_, _) => { if (DateTime.Now >= end || until?.Invoke() == true) { t.Stop(); frame.Continue = false; } };
            t.Start();
            Dispatcher.PushFrame(frame);
        }

        using var en = new MMDeviceEnumerator();
        using var dev = en.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
        // Outra leitura do Windows, sem passar pelo serviço: (volume, mudo, pico) da sessão deste processo.
        (float Volume, bool Muted, float Peak)? Windows()
        {
            var manager = dev.AudioSessionManager;
            manager.RefreshSessions();
            for (int i = 0; i < manager.Sessions.Count; i++)
                using (var s = manager.Sessions[i])
                    if (s.GetProcessID == Environment.ProcessId && s.State == NAudio.CoreAudioApi.Interfaces.AudioSessionState.AudioSessionStateActive)
                        return (s.SimpleAudioVolume.Volume, s.SimpleAudioVolume.Mute, s.AudioMeterInformation.MasterPeakValue);
            return null;
        }
        var master = (dev.AudioEndpointVolume.MasterVolumeLevelScalar, dev.AudioEndpointVolume.Mute);
        var mixer = new MixerService();
        using (var tone = new WasapiOut(AudioClientShareMode.Shared, 100))
        {
            tone.Init(new SignalGenerator(48000, 2) { Gain = .004, Frequency = 330, Type = SignalGeneratorType.Sin });
            tone.Play();
            Wait(.8);
            var before = Windows();
            MixerApp? Mine() => mixer.Apps.FirstOrDefault(a => a.Sessions.Any(s => s.GetProcessID == Environment.ProcessId));
            mixer.Refresh(true);
            var app = Mine();
            Check("o Mixer vê o app que está tocando", app is { Active: true }, string.Join(", ", mixer.Apps.Select(a => a.Name)));
            Check("e a saída de som deste PC", mixer.HasDevice && mixer.Devices.Any(d => d.IsDefault), mixer.DeviceName);
            if (app != null && before is { } was)
            {
                try
                {
                    Check("mede o som dele", mixer.Peak(app) > 0, $"{mixer.Peak(app):0.0000}");
                    mixer.SetVolume(app, .35f); Wait(.3);
                    Check("a barra muda o volume dele no Windows", Windows() is { } v && Math.Abs(v.Volume - .35f) < .01, $"{Windows()?.Volume:0.00}");
                    mixer.SetMuted(app, true); Wait(.5);
                    Check("silenciar cala no Windows", Windows() is { Muted: true }, $"{Windows()}");
                    mixer.Refresh(false); app = Mine()!;
                    Check("outra leitura do Mixer mostra o mesmo", app is { Muted: true } && Math.Abs(app.Volume - .35f) < .01, $"{app?.Volume:0.00} {app?.Muted}");
                    mixer.SetMuted(app!, false); Wait(.5);
                    Check("e religar traz o som de volta", Windows() is { Muted: false, Peak: > 0 }, $"{Windows()}");
                }
                finally { if (Mine() is { } mine) { mixer.SetVolume(mine, was.Volume); mixer.SetMuted(mine, was.Muted); } }
            }
            tone.Stop();
        }
        mixer.Stop();
        Check("o volume geral ficou como estava", (dev.AudioEndpointVolume.MasterVolumeLevelScalar, dev.AudioEndpointVolume.Mute) == master, $"{master}");

        Console.WriteLine("fala livre: a página de verdade fecha com o app");
        Settings.Current.OrbOnline = true;
        static int Alive(IEnumerable<int> ids) => ids.Count(id => { try { using var p = Process.GetProcessById(id); return !p.HasExited; } catch (ArgumentException) { return false; } });
        IReadOnlyList<int> Opened(OnlineEar ear)
        {
            ear.Warm();
            Wait(15, () => ear.Processes.Count > 1);
            Wait(1.5);
            return ear.Processes;
        }
        if (!OnlineEar.Available) { Console.WriteLine("  (sem WebView2 neste PC)"); return; }
        var wrong = new OnlineEar();
        var old = Opened(wrong);
        Task.Run(wrong.Close).Wait(); Wait(2);
        int left = Alive(old);
        Console.WriteLine($"  como era antes, em outra thread: {left} de {old.Count} processos continuam abertos");
        foreach (var id in old) try { using var p = Process.GetProcessById(id); if (p.ProcessName == "msedgewebview2") p.Kill(); } catch (Exception) { }
        Wait(1);
        var right = new OnlineEar();
        var now = Opened(right);
        right.Close(); Wait(5, () => Alive(now) == 0);
        Check("fechada na thread da interface, nenhum processo sobra", now.Count > 1 && Alive(now) == 0, $"{Alive(now)} de {now.Count}");
    }
}
