using NAudio.Wave;

namespace TzOrbity.Tests;

static partial class Program
{
    sealed class FakeMic : IWaveIn
    {
        public WaveFormat WaveFormat { get; set; } = new();
        public event EventHandler<WaveInEventArgs>? DataAvailable { add { } remove { } }
        public event EventHandler<StoppedEventArgs>? RecordingStopped;
        public int Starts, Stops, Releases;
        public Action? DuringStop;
        public void StartRecording() => Starts++;
        public void StopRecording() { Stops++; DuringStop?.Invoke(); }
        public void End() => RecordingStopped?.Invoke(this, new StoppedEventArgs());
        public void Dispose() => Releases++;
    }

    static void MicSessionTests()
    {
        var mic = new FakeMic();
        var session = new MicSession(mic);
        session.Stop(); session.Start();
        Check("desligado antes da abertura, o microfone não inicia", mic is { Starts: 0, Stops: 0, Releases: 1 });
        mic = new();
        session = new(mic);
        session.Start();
        mic.End(); session.Stop();
        Check("um dispositivo já encerrado não recebe StopRecording", mic is { Stops: 0, Releases: 1 });
        mic = new();
        session = new(mic);
        session.Start();
        using var entered = new ManualResetEventSlim();
        Task? callback = null;
        mic.DuringStop = () =>
        {
            callback = Task.Run(() => { entered.Set(); mic.End(); });
            Check("a liberação espera a parada nativa", entered.Wait(2000) && !callback.Wait(40) && mic.Releases == 0);
        };
        session.Stop();
        session.Stop();
        Check("duas paradas liberam uma única vez", callback!.Wait(2000) && mic is { Stops: 1, Releases: 1 });
    }
}
