using NAudio.Wave;

namespace TzOrbity;

/// <summary>Serializa o acesso ao dispositivo nativo sem prender a trava dos dados de áudio.</summary>
internal sealed class MicSession
{
    readonly object _gate = new();
    readonly IWaveIn _mic;
    bool _started, _closing, _disposed;

    internal MicSession(IWaveIn mic)
    {
        _mic = mic;
        // RecordingStopped pode chegar antes de StopRecording devolver o controle.
        _mic.RecordingStopped += (_, _) => { lock (_gate) Release(); };
    }

    internal void Start()
    {
        lock (_gate)
        {
            if (_closing || _disposed || _started) return;
            _started = true;
            try { _mic.StartRecording(); }
            catch { Release(); throw; }
        }
    }

    internal void Stop()
    {
        lock (_gate)
        {
            if (_closing || _disposed) return;
            _closing = true;
            if (!_started) { Release(); return; }
            try { _mic.StopRecording(); }
            catch (Exception e) { Log.Write("orb: parada do microfone: " + e.Message); Release(); }
        }
    }

    void Release()
    {
        if (_disposed) return;
        _disposed = true;
        try { _mic.Dispose(); }
        catch (Exception e) { Log.Write("orb: liberação do microfone: " + e.Message); }
    }
}
