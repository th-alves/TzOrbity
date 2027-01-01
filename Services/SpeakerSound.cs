using NAudio.CoreAudioApi;

namespace TzOrbity;

/// <summary>Está saindo som do PC? Um vídeo no alto-falante entra no microfone como se fosse alguém na sala. Lê só o medidor: nada é gravado.</summary>
internal static class SpeakerSound
{
    static readonly object Sync = new();
    static MMDevice? _out;
    static long _foundAt = -60_000, _askedAt = -60_000, _loudAt = -60_000;

    /// <summary>Agora ou há pouco: quem fala no vídeo também respira. Chamado enquanto o microfone ouve alguém, fora da thread da ilha.</summary>
    internal static bool Playing()
    {
        lock (Sync)
        {
            long now = Environment.TickCount64;
            if (now - _askedAt >= 100)
            {
                _askedAt = now;
                try
                {
                    // Trocar de alto-falante não avisa daqui: procura de novo de vez em quando.
                    if (_out == null || now - _foundAt > 10_000)
                    {
                        _foundAt = now;
                        _out?.Dispose();
                        _out = null;
                        using var all = new MMDeviceEnumerator();
                        _out = all.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                    }
                    if (_out.AudioMeterInformation.MasterPeakValue > .005f && !_out.AudioEndpointVolume.Mute && _out.AudioEndpointVolume.MasterVolumeLevelScalar > .01f) _loudAt = now;
                }
                catch (Exception e) when (e is System.Runtime.InteropServices.COMException or InvalidCastException or ObjectDisposedException) { _out = null; }
            }
            return now - _loudAt < 4000;
        }
    }
}
