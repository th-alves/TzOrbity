namespace TzOrbity.Tests;

static partial class Program
{
    sealed class FakeVoice : VoiceModel
    {
        public override int Rate => 1000;
        public override float[] Say(string text, int voice, float speed, int steps, CancellationToken token) { Thread.Sleep(20); return new float[] { .5f, -.5f }; }
        public override void Dispose() { }
    }

    /// <summary>Uma voz por cima da outra, e o ouvido tapado do começo da primeira até o fim da última.</summary>
    static void VoiceTurns()
    {
        var source = OrbVoice.Source;
        int kind = Settings.Current.OrbVoiceKind;
        OrbVoice.Source = () => new FakeVoice();
        try
        {
            var orb = new OrbService();
            var plays = new List<bool>();
            orb.Voicing.Play = async (_, _, _, token) => { plays.Add(false); int me = plays.Count - 1; await Task.Delay(400, token); plays[me] = true; };
            void Turn(bool cached)
            {
                plays.Clear();
                var frame = new System.Windows.Threading.DispatcherFrame();
                bool held = false;
                async void Go()
                {
                    if (!cached) Settings.Current.OrbVoiceKind = 1;
                    var one = orb.TryVoiceAsync();
                    await Task.Delay(150);
                    if (!cached) Settings.Current.OrbVoiceKind = 2;
                    var two = orb.TryVoiceAsync();
                    await Task.Delay(250);
                    held = orb.Voicing.Aloud && orb.Own.Deaf;
                    await Task.WhenAll(one, two);
                    held &= !orb.Voicing.Aloud;
                    // O instante depois do fim ainda é surdo, também para o medidor do microfone.
                    held &= orb.Own.Deaf;
                    await Task.Delay(OrbService.Echo + TimeSpan.FromMilliseconds(200));
                    held &= !orb.Own.Deaf;
                    frame.Continue = false;
                }
                System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(Go);
                System.Windows.Threading.Dispatcher.PushFrame(frame);
                string how = cached ? " (a mesma voz, já pronta)" : "";
                Check("trocar de voz no meio da amostra toca a nova até o fim" + how, plays is [false, true], string.Join(",", plays));
                Check("o ouvido fica tapado até a última acabar, e um pouco depois" + how, held);
            }
            Turn(false); Turn(true);
            orb.Own.Cover();
            orb.FixtureAttentive();
            for (int i = 0; i < 40; i++) orb.EarAsync(.9, 50).GetAwaiter().GetResult();
            Check("com o ouvido tapado, o eco no medidor não conta como a pessoa falando", !orb.Speaking);
            orb.Own.Uncover();
            for (int i = 0; i < 40; i++) orb.EarAsync(.9, 50).GetAwaiter().GetResult();
            Check("destapado, conta", orb.Speaking);
            orb.Rest();
        }
        finally { OrbVoice.Source = source; Settings.Current.OrbVoiceKind = kind; }
    }

    static void OrbSpeechTests()
    {
        Console.WriteLine("Voz do Orb");
        void Is(string title, string text, string want, bool found = false) { string got = OrbSpeech.Spoken(title, text, found); Check($"diz \"{want}\"", got == want, got); }
        Is("Volume em 20%", "", "Volume em vinte por cento.");
        Is("Volume em 100%", "", "Volume em cem por cento.");
        Is("Brilho em 35%", "Monitor externo (LG ULTRAWIDE)", "Brilho em trinta e cinco por cento.");
        Is("Brilho em 30% e 45%", "Todas as telas", "Brilho em trinta por cento e quarenta e cinco por cento.");
        Is("14:32", "", "São quatorze horas e trinta e dois minutos.");
        Is("01:00", "", "É uma hora.");
        Is("00:01", "", "É meia-noite e um minuto.");
        Is("12:30", "", "É meio-dia e trinta minutos.");
        Is("22:05", "", "São vinte e duas horas e cinco minutos.");
        Is("Timer de 15 minutos", "Termina às 15:04.", "Timer de quinze minutos.");
        Is("Bateria em 9%", "Acaba às 15:04.", "Bateria em nove por cento. Acaba às quinze horas e quatro minutos.");
        Is("Bateria em 9%", "Acaba às 01:04.", "Bateria em nove por cento. Acaba à uma hora e quatro minutos.");
        Is("Bateria em 9%", "Acaba às 12:00.", "Bateria em nove por cento. Acaba ao meio-dia.");
        Is("24° em São Paulo", "Nublado", "vinte e quatro graus em São Paulo. Nublado.");
        Is("Bateria em 87%", "Carregando.", "Bateria em oitenta e sete por cento. Carregando.");
        Is("Copo de água anotado", "3 de 8 hoje.", "Copo de água anotado. três de oito hoje.");
        Is("Pomodoro ligado", "Foco: faltam 25 min.", "Pomodoro ligado. Foco: faltam vinte e cinco minutos.");
        Is("Abrindo AutoCAD 2027 - English", "", "Abrindo AutoCAD.");
        Is("Fechei Google Chrome", "", "Fechei Google Chrome.");
        Is("WhatsApp não está aberto", "", "WhatsApp não está aberto.");
        Is("AutoCAD 2027 - English ainda está aberto", "Veja se ele está perguntando algo antes de fechar.", "AutoCAD ainda está aberto. Veja se ele está perguntando algo antes de fechar.");
        Is("Você quis dizer \"fechar Google Chrome\"?", "Diga \"sim\" ou peça de outro jeito.", "Você quis dizer fechar Google Chrome?");
        Is("Não achei \"photoshop\" neste PC", "Diga o nome como aparece no menu Iniciar.", "Não achei photoshop neste computador.");
        Is("Não entendi", "Ouvi \"baixa o bolo\". Pode pedir de outro jeito?", "Não entendi. Pode pedir de outro jeito?");
        Is("Não entendi", "Pode repetir?", "Não entendi. Pode repetir?");
        Is("Volume em 20% · Brilho em 40%", "", "Volume em vinte por cento, Brilho em quarenta por cento.");
        Is("capital da França", "É Paris 🗼. Veja https://exemplo.com/a", "É Paris. Veja.", true);
        foreach (var (title, text) in new[] { ("Pode falar", "Fale com calma."), ("Pensando", ""), ("Ouvindo", "Quer mais alguma coisa?"), ("Me chamou?", ""), ("Som desligado", "Diga \"ativar o som\" para voltar."), ("Enviando para Ana em 3 s", "\"oi, tudo bem?\""), ("", "") })
            Check($"\"{title}\" fica calado", OrbSpeech.Spoken(title, text) == "", OrbSpeech.Spoken(title, text));
        Check("o texto da mensagem nunca é lido", !OrbSpeech.Spoken("Enviar para Ana?", "\"minha senha é batata\"").Contains("batata"));
        VoiceTurns(); VoiceLoadTests();
        string essay = string.Concat(Enumerable.Repeat("Esta é uma frase da resposta. ", 30));
        Check("resposta comprida para no fim de uma frase", OrbSpeech.Spoken("Orb", essay) is { Length: <= 240 and > 150 } cut && cut.EndsWith("resposta."), OrbSpeech.Spoken("Orb", essay));
    }
}
