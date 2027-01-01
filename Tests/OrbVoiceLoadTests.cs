using System.Threading;

namespace TzOrbity.Tests;

static partial class Program
{
    sealed class SlowVoice(ManualResetEventSlim gate) : VoiceModel
    {
        public int Gone;
        public override int Rate => 1000;
        public override float[] Say(string text, int voice, float speed, int steps, CancellationToken token) { gate.Wait(5000); return new float[] { .1f }; }
        public override void Dispose() => Interlocked.Increment(ref Gone);
    }

    /// <summary>Cada fala tem dez segundos.</summary>
    sealed class LongVoice : VoiceModel
    {
        public int Times;
        public override int Rate => 44100;
        public override float[] Say(string text, int voice, float speed, int steps, CancellationToken token) { Times++; return Enumerable.Range(0, 441000).Select(i => .8f * MathF.Sin(i * .05f)).ToArray(); }
        public override void Dispose() { }
    }

    /// <summary>Desligar a voz enquanto ela carrega devolve a memória; religar fica só com o modelo novo.</summary>
    static void VoiceLoadTests()
    {
        var source = OrbVoice.Source;
        try
        {
            var made = new List<SlowVoice>();
            var gates = new Queue<ManualResetEventSlim>();
            OrbVoice.Source = () => { lock (made) { var v = new SlowVoice(gates.Dequeue()); made.Add(v); return v; } };
            bool Until(Func<bool> done) => SpinWait.SpinUntil(done, 3000);

            var one = new ManualResetEventSlim(); gates.Enqueue(one);
            var voice = new OrbVoice();
            var load = voice.LoadAsync();
            Until(() => made.Count == 1);
            voice.Unload();
            one.Set(); load.Wait(3000);
            Check("voz desligada durante a carga não fica na memória", !voice.Ready && Until(() => made[0].Gone == 1), $"pronta {voice.Ready}, descartes {made[0].Gone}");

            made.Clear();
            ManualResetEventSlim old = new(), now = new(); gates.Enqueue(old); gates.Enqueue(now);
            voice = new OrbVoice();
            var first = voice.LoadAsync();
            Until(() => made.Count == 1);
            voice.Unload();
            var second = voice.LoadAsync();
            Until(() => made.Count == 2);
            now.Set(); second.Wait(3000);
            old.Set(); first.Wait(3000);
            Check("religada, fica só o modelo novo", voice.Ready && second.Result && !first.Result && Until(() => made[0].Gone == 1) && made[1].Gone == 0, $"descartes {made[0].Gone} e {made[1].Gone}");
            voice.Unload();
            Check("e ele também é devolvido ao desligar", !voice.Ready && Until(() => made[1].Gone == 1));

            // As falas prontas ficam guardadas para não serem feitas de novo, mas até um teto de som.
            var talker = new LongVoice();
            OrbVoice.Source = () => talker;
            float[] heard = [];
            voice = new OrbVoice { Play = (pcm, _, _, _) => { heard = pcm; return Task.CompletedTask; } };
            voice.LoadAsync().Wait(3000);
            void Say(string text) => Task.Run(() => voice.SayAsync(text, 0, 1)).Wait(3000);
            for (int i = 0; i < 12; i++) Say("fala " + i);
            int stored = voice.Stored, times = talker.Times;
            var fresh = heard;
            Say("fala 11");
            Check("as falas guardadas não passam de um minuto de som", stored > 0 && stored <= OrbVoice.Room, $"{stored} de {OrbVoice.Room}");
            Check("a fala repetida sai do guardado, com o mesmo som", talker.Times == times && heard.Length == fresh.Length && heard.Zip(fresh).All(p => Math.Abs(p.First - p.Second) < .0001f));
            Say("fala 0");
            Check("a mais antiga saiu e é feita de novo", talker.Times == times + 1);
            voice.Unload();
        }
        finally { OrbVoice.Source = source; }
    }
}
