namespace TzOrbity.Tests;

/// <summary>
/// O banco de frases do Orb: pedidos como as pessoas falam, com o que cada um deve fazer, e frases que nunca podem virar ação.
/// Uma frase que alguém disse e ele não entendeu entra aqui antes do conserto.
/// </summary>
static partial class Program
{
    /// <summary>O pedido em poucas letras: verbo, =valor final, +passo, @tela e :nome.</summary>
    static string Short(OrbCommand c) => c.Verb + (c.To is { } to ? "=" + to : "") + (c.By != 0 ? (c.By > 0 ? "+" : "") + c.By : "") + (c.Screen == OrbScreen.Default ? "" : "@" + c.Screen) + (c.Arg.Length > 0 ? ":" + c.Arg : "");

    static readonly (string Want, string Said)[] Bank =
    {
        // Volume
        ("Volume-15", "abaixa o som|abaixa o volume|diminui o volume aí|baixa o som por favor|você pode abaixar o volume|reduz o volume|deixa o som mais baixo|coloca mais baixo|abaixa a música|menos volume|tá muito alto|o som tá muito alto|abaixa o som da música|quero que você abaixe o volume"),
        ("Volume+15", "aumenta o som|aumenta o som aí|sobe o volume|dá pra aumentar o volume|tem como aumentar o som|mais volume|coloca mais alto|deixa o volume mais alto|o volume tá muito baixo|aumenta o volume do computador|levanta o volume|sobe o som"),
        ("Volume-5", "abaixa um pouco o som|diminui um pouquinho o volume|abaixa só um pouco o volume|tá muito alto, abaixa um pouco"),
        ("Volume+5", "aumenta um pouco o som|sobe um pouquinho o volume"),
        ("Volume+30", "aumenta bastante o volume|aumenta muito o som"),
        ("Volume-30", "abaixa bastante o som|diminui bem o volume"),
        ("Volume=30", "coloca o volume em 30|volume 30|volume em 30%|coloca o volume no 30 por cento|bota o volume em trinta|deixa o volume em trinta por cento|põe o som em 30|muda o volume pra 30|volume a 30|quero o volume em 30|ajusta o volume para 30 por cento|abaixa o volume para 30|aumenta o volume até 30"),
        ("Volume=30", "joga o volume pra trinta por cento|Joga o volume para 30%.|o volume pode ficar em trinta|abaixa o volume até uns 30%|Volta o volume em 30.|Só vi o volume para 30%.|Colume em 30."), ("Volume=0", "abaixa o som todo"),
        ("Brightness=0", "Volta o brilho no mínimo."), ("Volume=55", "volume em cinquenta e cinco|coloca o som em 55"),
        ("Volume=100", "volume no máximo|bota o volume no máximo|deixa o som no talo|volume total|coloca o volume em cem por cento"),
        ("Volume=0", "volume no mínimo|zera o volume|volume zero"),
        ("Volume=50", "volume na metade|deixa o volume na metade|coloca o som pela metade"),
        ("Volume+10", "aumenta o volume em 10|aumenta 10 no volume|aumenta mais 10 o volume"),
        ("Volume-20", "abaixa o volume em vinte|diminui 20 do volume"),
        ("Mute", "muta|muta o som|tira o som|desliga o som|deixa mudo|coloca no mudo|silencia|silencia o computador|corta o som|deixa sem som|muta aí por favor|silencia tudo|desliga o áudio"),
        ("Unmute", "desmuta|liga o som|volta o som|tira do mudo|ativa o som|pode voltar o som|desmuta o pc|liga o áudio de volta"),
        // Brilho e contraste
        ("Brightness-20", "diminui o brilho|abaixa o brilho da tela|deixa a tela mais escura|a tela tá muito clara|escurece a tela|menos brilho|reduz o brilho do monitor|tá muito clara essa tela|brilho mais baixo"),
        ("Brightness+20", "aumenta o brilho|sobe o brilho|clareia a tela|deixa a tela mais clara|a tela tá muito escura|mais brilho|aumenta o brilho da tela por favor"),
        ("Brightness-10", "abaixa um pouco o brilho da tela|diminui um pouquinho o brilho|deixa a tela um pouco mais escura"),
        ("Brightness+20@Secondary", "aumenta o brilho do segundo monitor|aumenta o brilho do monitor 2|sobe o brilho do outro monitor|aumenta o brilho do monitor externo|aumenta o brilho da segunda tela|aumenta o brilho do monitor dois"),
        ("Brightness=70@Internal", "põe o brilho do notebook em 70 por cento|brilho do notebook em 70|coloca o brilho da tela do notebook em setenta"),
        ("Brightness=50", "coloca o brilho em 50|brilho 50|brilho em cinquenta por cento|deixa o brilho na metade|põe o brilho da tela em 50%"),
        ("Brightness=100", "brilho no máximo|coloca o brilho no máximo|brilho máximo"),
        ("Brightness=0", "brilho no mínimo|deixa o brilho no mínimo"),
        ("Brightness=40@All", "coloca o brilho de todos os monitores em 40|brilho das telas em quarenta|brilho das duas telas em 40"),
        ("Brightness-20@Primary", "diminui o brilho da tela principal|abaixa o brilho do monitor principal"),
        ("Brightness-20@First", "abaixa o brilho do primeiro monitor|diminui o brilho do monitor 1"),
        ("Contrast+20", "aumenta o contraste|mais contraste"), ("Contrast=60", "contraste em 60|coloca o contraste em sessenta"),
        ("Nudge-1", "abaixa mais um pouco|diminui só mais um pouco|abaixa um pouco"), ("Nudge+1", "aumenta mais um pouco|sobe um pouquinho"),
        ("Glide-1:Brightness", "vai diminuindo o brilho aí|vai abaixando o brilho da tela"), ("Glide+1:Volume", "vai aumentando o som"),
        // Música e vídeo
        ("Pause", "pausa|pausa aí|pausa a música|para a música|para de tocar|pode pausar o vídeo por favor|pause o vídeo|dá pausa na música|desliga a música|para o vídeo aí|pausa o youtube|pausa isso|pausa esse vídeo|interrompe a música|para o som|dá um pause|tira a música"),
        ("Play", "dá play|dá um play na música|coloca pra tocar|volta a tocar|despausa|continua|continua a música|toca música|toca uma música|solta o som|bota uma música|dá play no vídeo|retoma o vídeo|pode continuar|despausa o vídeo|aperta o play|coloca uma música aí|continua tocando"),
        ("Next", "próxima|pula|pula essa música|passa essa música|pula pra próxima|próxima faixa|troca de música|muda de música|passa pra próxima|vai pra próxima música|toca a próxima|pula essa|próximo vídeo|coloca outra música|avança a música|toca outra música"),
        ("Previous", "música anterior|volta pra música anterior|volta uma música|volta a faixa|volta pra anterior|toca a anterior|coloca a música anterior|volta a música"),
        ("NowPlaying", "que música é essa|qual música tá tocando|que som é esse|quem canta essa música|quem tá cantando|o que tá tocando|qual o nome dessa música|que música tá tocando agora|me diz o nome dessa música|qual é o nome da música|como chama essa música|que vídeo é esse"),
        // Relógios
        ("Timer=600", "timer de 10 minutos|coloca um timer de 10 minutos|timer 10 minutos|timer de dez minutos|bota um timer de 10 min|me avisa em 10 minutos|me avisa daqui a dez minutos|marca 10 minutos|cria um timer de dez minutos por favor|inicia um temporizador de 10 minutos|conta 10 minutos|põe um alarme pra daqui 10 minutos|coloca 10 minutos no timer|me chama daqui 10 minutos|quero um timer de 10 minutos|liga o timer de 10 minutos"),
        ("Timer=300", "me avisa daqui 5 minutos|timer de 5min|me lembra em cinco minutos|coloca o timer pra 5 minutos"),
        ("Timer=1800", "me avisa em meia hora|timer de meia hora|coloca um timer de 30 minutos"), ("Timer=3600", "timer de uma hora|timer de 1h|me avisa daqui uma hora"),
        ("Timer=4500", "cria um timer de uma hora e quinze|timer de 1 hora e 15 minutos|timer de 1h15"), ("Timer=5400", "timer de uma hora e meia|timer de 1h30|coloca um timer de uma hora e meia"),
        ("Timer=90", "timer de um minuto e meio|timer de 1 minuto e 30 segundos|timer de noventa segundos"), ("Timer=45", "timer de 45 segundos|coloca quarenta e cinco segundos no timer"),
        ("Timer=1500", "inicia um temporizador de 25 minutos|timer de vinte e cinco minutos"), ("Timer=1200", "põe um alarme pra daqui vinte minutos|me avisa daqui a vinte minutos"), ("Timer=7200", "timer de duas horas|me avisa em 2 horas"),
        ("Timer", "inicia o timer|coloca um timer|começa o timer"),
        ("TimerStop", "cancela o timer|para o temporizador|tira o timer|zera o timer|desliga o alarme|cancela o alarme|para o timer|encerra o timer|apaga o timer"),
        ("PomodoroStart", "inicia o pomodoro|quero focar|começa o modo foco|liga o pomodoro|modo foco ativar|preciso focar|preciso me concentrar|inicia uma sessão de foco|ativa o modo foco|começa um pomodoro aí"),
        ("PomodoroStop", "pausa o foco|para o pomodoro|encerra o pomodoro|desliga o modo foco|cancela o pomodoro|sai do modo foco"),
        ("DndOn", "ativa o não perturbar|coloca no não perturbar|modo silencioso|não quero receber avisos|liga o não perturbe|não me incomode|silencia as notificações|não quero notificações|desativa as notificações|ativa o modo não perturbe|modo não perturbar|para de mostrar avisos|entra no modo silencioso"),
        ("DndOff", "tira do não perturbar|desativa o não perturbar|desliga o modo silencioso|sai do não perturbar|volta as notificações|ativa as notificações|liga os avisos|tira o modo não perturbe"),
        // Abrir
        ("App:Spotify", "abre o spotify|abre spotify|abre o spotify pra mim|abre o app do spotify|quero abrir o spotify|você consegue abrir o spotify|inicia o spotify|abre o spotfy|entra no spotify"),
        ("Quit:Google Chrome", "fecha o chrome|fechar o google chrome|feche o chrome por favor|fecha o chrome aí|encerra o chrome|sai do chrome|fecha pra mim o chrome"), ("Quit:Opera GX Browser", "fecha o ópera|fecha o aplicativo opera"),
        ("Quit:WhatsApp", "fecha o whatsapp|fecha o zap"), ("Quit:AutoCAD 2027 - English", "fecha o autocad"), ("Quit", "fecha esse aplicativo|fechar aplicativo|fecha o app|fecha essa janela|fecha isso aí|fecha o programa aberto"),
        ("Close", "fecha a ilha"), ("Browse:youtube", "abre o youtube|entra no youtube"), ("Browse:netflix", "abre a netflix"),
        ("App:AutoCAD 2027 - English", "abre o autocad|abre o autocadinho"), ("App:SketchUp 2026", "abre o sketchup|abrir o sketchup"), ("App:Opera GX Browser", "abre o ópera|abre o opera gx"),
        ("App:NVIDIA App", "abre o app da nvidia|abre a nvidia"), ("App:OneDrive", "abre o one drive|abre o andrive"), ("App:Control Panel", "abre o painel de controle"),
        ("App:Google Chrome", "abre o chrome|abre o google chrome|abre o navegador|abra o navegador por favor"),
        ("App:Discord", "inicia o discord|quero abrir o discord|abre o discord aí|roda o discord|entra no discord"), ("App:Visual Studio Code", "abre o vs code|abre o visual studio code|abre o vscode"),
        ("App:WhatsApp", "entra no whatsapp|abre o whatsapp|abre o zap|abre o whats"), ("App:Calculadora", "abre a calculadora|mostra a calculadora|preciso da calculadora aberta"),
        ("Launch:Projetos", "abre projetos|abre a pasta projetos"),
        ("Open:productivity", "abre a agenda|mostra minhas tarefas|abre minhas notas|quero ver minhas tarefas|mostra a minha agenda|vai pras tarefas|abre a lista de tarefas|mostra o calendário"),
        ("Open:inbox", "mostra os avisos|quero ver minhas notificações|abre as notificações|mostra as notificações|quais são minhas notificações"),
        ("Open:mixer", "abre o mixer|mostra o mixer"), ("Open:mirror", "abre a câmera|abre o espelho|liga a câmera"), ("Open:media", "abre a música|abre a mídia"), ("Open:system", "abre o sistema|mostra o sistema"),
        ("Open:home", "volta pro início|vai pro início|abre o início"), ("Open:focus", "abre o foco|abre a página de foco"),
        ("Settings", "vai pra configurações|abre as configurações|abre os ajustes|quero abrir as configurações|mostra as configurações|entra nas configurações"), ("Close", "fecha a ilha|esconde a ilha|recolhe a ilha aí|minimiza a ilha"),
        // Perguntas
        ("Time", "que horas são|me diz as horas|que horas são agora|que horas|me fala que horas são|você pode me dizer as horas|tem horas|qual é a hora|sabe que horas são"),
        ("Date", "que dia é hoje|hoje é que dia|qual o dia da semana|que dia da semana é hoje|qual a data de hoje|me diz que dia é hoje|em que dia estamos|qual a data"),
        ("Weather", "como tá o tempo|vai chover hoje|qual a temperatura|tá frio lá fora|previsão pra hoje|como está o clima|como tá o tempo lá fora|quantos graus tá fazendo|tá chovendo|vai chover|previsão do tempo|tá calor hoje|qual a previsão do tempo pra hoje"),
        ("Battery", "quanto tem de bateria|como tá a bateria|quanta bateria eu tenho|tá carregando|quanto de bateria|qual o nível da bateria|bateria|quanto falta de bateria|a bateria tá carregando|como está a bateria do notebook"),
        ("Water", "bebi água|tomei um copo de água|anota um copo d'água|acabei de beber água|bebi um copo d'água|registra um copo de água|tomei água agora|marca mais um copo de água|já bebi água"), ("Water+2", "bebi 2 copos de água|tomei dois copos de água"),
        ("Dismiss", "só isso|mais nada|era só isso"), ("Cancel", "deixa pra lá|cancelar|esquece"),
        // Vários
        ("Pause,App:Spotify", "pausa a música e abre o spotify|pausa a música, abre o spotify|pausa a música e depois abre o spotify"), ("Volume-15,Timer=600", "abaixa o volume e coloca um timer de 10 minutos"),
        ("Brightness+20,App:Google Chrome", "aumenta o brilho e abre o chrome"), ("Volume+15,Brightness+20", "aumenta o volume e o brilho"), ("App:Spotify,App:Google Chrome", "abre o spotify e o chrome"),
        ("Volume=20,Brightness=30", "volume em 20 e brilho em 30"), ("Timer=5400,Volume=35", "timer de uma hora e meia e volume em trinta e cinco"), ("Mute,PomodoroStart,DndOn", "muta o som, inicia o pomodoro e ativa o não perturbar"),
        ("Pause", "e aí orb, pausa a música|oi orb pausa aí|orb, pausa a música por favor"), ("Volume=30", "e aí orbe coloca o volume em 30 por favor"),
    };

    /// <summary>Conversa, outro assunto, condição ou o contrário do pedido. Fazer qualquer uma destas seria um erro.</summary>
    static readonly string[] Never =
    {
        "não aumenta o volume", "volta o brilho que estava antes de ontem", "só vi o volume dois do livro", "sobre o brilho eu não sei", "não pausa a música", "nunca abre o spotify", "não mexe no brilho", "não precisa abaixar o som", "não coloca timer nenhum",
        "abaixa o volume quando a música acabar", "pausa a música daqui a pouco", "aumenta o brilho amanhã", "quando der abre o spotify", "se chover me avisa", "abaixa o volume às dez horas", "pausa a música em 10 minutos",
        "como eu aumento o volume", "como faço pra pausar a música", "por que o volume tá baixando sozinho", "onde fica o brilho", "qual o volume ideal pra ouvir música",
        "a maria disse pra pausar a música", "eu aumentei o volume ontem", "ele abaixou o brilho", "minha mãe pediu pra desligar a televisão", "gosto dessa música", "essa música é muito boa",
        "eu acho que o brilho dessa tela está bom", "o volume está bom", "o som desse filme é ótimo", "comprei um monitor novo", "estou com frio", "tá calor demais nesse escritório novo", "quanto tempo falta", "quanto tempo dura o filme",
        "abre a porta", "abre a janela da sala", "fecha a porta", "abre a boca", "abre o jogo com ela", "liga pro joão", "liga a luz", "desliga a luz da sala", "desliga o computador", "apaga tudo", "apaga minhas notas", "cancela minha assinatura",
        "volume do spotify em 30", "aumenta o volume do discord", "volume em 300", "coloca o volume", "muda o brilho", "volume entre 20 e 30", "aumenta e diminui o volume", "timer das galáxias", "me acorda às 7", "me lembra de comprar pão", "me lembra de tirar o bolo em 10 minutos",
        "a gente se vê em 10 minutos", "chego em 10 minutos", "faltam 10 minutos", "dez minutos de caminhada", "bebi café", "quero beber água", "não bebi água", "bebi 40 copos de água", "minha avó tomou água", "preciso comprar água",
        "bom dia", "boa noite", "tudo bem", "e aí beleza", "obrigado", "valeu", "conta uma piada", "qual a capital da frança", "quanto é dois mais dois", "que horas começa o jogo", "que horas fecha o banco", "que dia é o natal", "vai chover amanhã em curitiba", "como tá o trânsito",
        "toca anitta", "toca evidências do chitãozinho", "a próxima reunião é quando", "o próximo presidente", "o foco da reunião é vendas", "volta logo", "passa o sal", "pula corda", "continua assim que tá bom", "para com isso", "para de falar", "para maria", "tira uma foto", "corta o cabelo", "mais ou menos", "tá bom demais",
        "a bateria do meu carro acabou", "bateria do fone", "bateria de escola de samba", "o modo silencioso do ônibus", "muta o microfone", "desliga o microfone", "silencia o grupo da família", "pause o vídeo e faz um café", "abre o spotify e me liga", "tempo é dinheiro", "sol", "tela", "volume", "som", "",
    };

    /// <summary>Escritas depois do primeiro ajuste, com outro jeito de falar, para medir o que ele nunca tinha visto.</summary>
    static readonly (string Want, string Said)[] Unseen =
    {
        ("Volume-15", "dá uma abaixada no som|esse som tá alto demais|o volume tá alto demais|som mais baixo por favor|dá uma diminuída no volume|consegue abaixar o som pra mim"), ("Volume+15", "não tô ouvindo nada, aumenta o som|dá uma aumentada no volume|quero o som mais alto|esse vídeo tá muito baixo|aumenta aí o volume pra mim"),
        ("Volume=70", "coloca em 70 o volume|volume pra 70|deixa em setenta por cento o volume|som em 70"), ("Volume=15", "volume em quinze|põe o volume em 15 por favor"), ("Volume+30", "aumenta o som pra caramba|aumenta demais o volume"),
        ("Mute", "fica mudo|silêncio|coloca o som no mudo|deixa o computador mudo|muta tudo"), ("Unmute", "tira o mudo do computador|tira do mute|volta com o som|religa o som"),
        ("Brightness-20", "essa tela tá clara demais|abaixa a claridade da tela|minha tela tá muito clara|diminui a luz da tela"), ("Brightness+20", "tá muito escuro o monitor|aumenta a luminosidade|deixa mais claro a tela"), ("Brightness=25", "brilho em vinte e cinco|coloca vinte e cinco por cento de brilho"),
        ("Brightness=80@Secondary", "coloca o brilho do segundo monitor em 80|brilho do monitor externo em oitenta por cento|monitor 2 com brilho em 80"), ("Brightness+20@Internal", "aumenta o brilho da tela do notebook|sobe o brilho do note"),
        ("Pause", "dá uma pausada|pausa esse negócio|para esse vídeo|pausa rapidinho|dá um pause aí|pausa o filme|pausa o som aí"), ("Play", "deixa a música tocando|pode tocar|volta o vídeo a tocar|continua o filme|dá o play aí|solta a música|bota pra tocar de novo|tira da pausa"),
        ("Next", "pula essa aí|não gostei dessa, pula|passa pra outra música|vai pra próxima|bota a próxima|próxima por favor|toca a próxima música aí"), ("Previous", "volta pra música de antes|bota a anterior|quero ouvir a música anterior|volta uma faixa"),
        ("NowPlaying", "qual é essa música que tá tocando|sabe que música é essa|quem é o cantor dessa música|que banda é essa|o que eu tô ouvindo|me fala qual música é essa"),
        ("Timer=900", "timer de quinze|quinze minutos de timer|coloca quinze minutinhos aí no timer|me avisa quando der 15 minutos|me avisa daqui uns 15 minutos|daqui a 15 minutos me avisa|bota 15 minutos pra mim"), ("Timer=180", "timer 3 min|cronometra 3 minutos|três minutos no timer|começa a contar 3 minutos"),
        ("Timer=2700", "timer de três quartos de hora|timer de 45 minutos|me chama em quarenta e cinco minutos"), ("Timer=8100", "timer de duas horas e quinze minutos|timer de 2h15"), ("TimerStop", "pode cancelar o timer|esquece o timer|não precisa mais do timer|cancela a contagem|tira esse alarme"),
        ("PomodoroStart", "vamos focar|hora de focar|bora começar o pomodoro|liga o foco|entra no modo foco"), ("PomodoroStop", "acaba com o pomodoro|sai do foco|para o modo foco"), ("DndOn", "não me perturbe|não quero ser incomodado|desliga os avisos|segura as notificações|bloqueia as notificações|coloca em não perturbe"), ("DndOff", "pode me avisar de novo|libera as notificações|tira do modo silencioso|cancela o não perturbar"),
        ("App:Discord", "me abre o discord|abre lá o discord|discord por favor|bota o discord pra abrir|quero o discord aberto"), ("App:Bloco de Notas", "abre o bloco de notas|abre um bloco de notas"), ("App:Excel", "abre o excel aí|preciso abrir o excel|abre uma planilha do excel"), ("App:Steam", "abre a steam|abre a steam pra eu jogar"), ("App:Microsoft Edge", "abre o edge|abre o microsoft edge"),
        ("Open:productivity", "o que eu tenho pra fazer hoje|abre a minha agenda de hoje|mostra as tarefas"), ("Open:inbox", "tem alguma notificação|me mostra os avisos|vê as notificações"), ("Settings", "abre a tela de configurações|abre configuração|quero mexer nas configurações"), ("Close", "fecha essa ilha|pode fechar a ilha"),
        ("Time", "que hora é agora|são que horas|que horas tem aí|fala as horas pra mim|me informa a hora"), ("Date", "que data é hoje|hoje é dia quanto|qual é o dia de hoje|em que dia a gente tá"), ("Weather", "tá chovendo lá fora|como tá o clima hoje|precisa de guarda-chuva hoje|tá quente hoje|quantos graus|qual é a temperatura agora|faz frio hoje"),
        ("Battery", "quanto falta pra acabar a bateria|tô com quanto de bateria|a bateria tá em quanto|quanto de carga tem"), ("Water", "tomei mais um copo d'água|anota que eu bebi água|bebi mais água|coloca mais um copo de água"),
        ("Mute,Pause", "tira o som e pausa o vídeo"), ("Volume=50,App:Spotify", "coloca o volume em 50 e abre o spotify aí por favor"), ("Pause,Timer=600", "pausa a música e me avisa em 10 minutos"), ("Next,Volume+15", "pula essa música e aumenta o som"),
    };
    static readonly string[] NeverUnseen =
    {
        "o volume de vendas subiu", "abaixa a cabeça", "aumenta o meu salário", "sobe a escada", "aumenta a temperatura do ar", "a tela do celular quebrou", "deixa o som ligado", "ele falou que o som tá alto", "meu filho tá com o som muito alto", "desce daí",
        "para o carro", "para casa", "pausa pro café", "vamos fazer uma pausa", "a próxima vez eu vou", "toca a campainha", "toca o telefone", "continua falando", "volta aqui", "volta pra casa", "troca de roupa", "passa a bola", "pula o muro", "essa é a próxima música do show",
        "em 15 minutos eu saio", "o filme tem duas horas", "marca uma reunião em 30 minutos", "marca consulta amanhã às 10", "me chama de amor", "chama o joão", "conta uma história", "conta até 10", "o timer do forno tocou", "para o ônibus", "daqui a 10 minutos a gente sai", "liga em 5 minutos",
        "foco é tudo na vida", "não perturbe meu irmão", "avisa a maria", "a notificação chegou atrasada", "abre o portão", "abre o olho", "entra no carro", "vai embora", "mostra a língua", "inicia o carro", "roda o pneu", "fecha a conta", "fecha o olho",
        "que horas você chega", "que dia você viaja", "que tempo bom", "faz tempo que não chove", "há quanto tempo", "a bateria tá tocando alto", "tomei remédio", "água é vida", "abre o spotify não", "melhor não pausar", "esquece a música", "sem som não dá", "muda de assunto", "tira isso daí", "coloca na mesa",
    };

    /// <summary>A última medição: escritas com o código pronto. O primeiro resultado está em docs/DESENVOLVIMENTO.md.</summary>
    static readonly (string Want, string Said)[] Blind =
    {
        ("Volume-15", "abaixa esse volume|baixa o volume da música aí|diminui o áudio|o som tá alto demais, abaixa"), ("Volume+15", "aumenta esse som|sobe o áudio|põe mais alto|aumenta o volume do vídeo"), ("Volume=40", "quero o volume em quarenta|volume em 40 por favor|passa o volume pra 40|seta o volume em 40"), ("Volume=100", "volume máximo|coloca o som no máximo"),
        ("Mute", "deixa o som mudo|silencia o pc|bota no mudo aí"), ("Unmute", "pode ligar o som|devolve o som|tira o computador do mudo"), ("Brightness-20", "baixa o brilho|tá muito claro|a luz da tela tá muito forte|deixa mais escuro"), ("Brightness+20", "quero mais brilho|sobe o brilho da tela|deixa a tela mais brilhante"), ("Brightness=60", "brilho a 60|deixa o brilho da tela em sessenta por cento"),
        ("Brightness-20@Secondary", "diminui o brilho da outra tela|abaixa o brilho do segundo monitor por favor"), ("Pause", "dá pause|para essa música|pausa o spotify|congela o vídeo"), ("Play", "volta a música a tocar|dá o play|pode soltar a música|toca aí"), ("Next", "passa essa|próxima aí|muda essa música|pula esse vídeo"), ("Previous", "a anterior|volta a anterior|toca a música de antes"), ("NowPlaying", "qual o nome da música|quem tá cantando essa|que música é essa que tá tocando"),
        ("Timer=1200", "timer de 20|coloca 20 minutos aí|me dá um toque em 20 minutos|me avisa em vinte minutinhos|quero ser avisado em 20 minutos"), ("Timer=600", "daqui a 10 minutos me chama|cronômetro de 10 minutos|bota o timer pra 10 minutos"), ("TimerStop", "para esse timer|pode tirar o timer|cancela esse alarme"), ("PomodoroStart", "começa uma sessão de foco|bora focar|coloca no modo foco"), ("PomodoroStop", "termina o pomodoro|tira do modo foco"),
        ("DndOn", "silencia os avisos aí|fica no modo silencioso|não quero ver notificações"), ("DndOff", "pode voltar as notificações|desliga o não perturbe"), ("App:Spotify", "abre aí o spotify|coloca o spotify pra abrir|abre o meu spotify"), ("App:Word", "abre o word|preciso do word"), ("App:Calculadora", "me abre a calculadora|cadê a calculadora"),
        ("Open:productivity", "abre as minhas tarefas|quais são minhas tarefas|me mostra a agenda|o que tem na agenda hoje"), ("Open:clipboard", "abre a prateleira|mostra a área de transferência"), ("Settings", "abre suas configurações|entra em configurações"), ("Time", "que horas tem|pode me falar as horas|horas"), ("Date", "hoje é dia o quê|que dia da semana a gente tá"), ("Weather", "tá frio hoje|como vai ficar o tempo hoje|qual o clima hoje"), ("Battery", "quanto resta de bateria|como anda a bateria|tem bateria ainda"), ("Water", "bebi um copo de água agora|soma um copo de água|mais um copo d'água"),
        ("Mute,Next", "muta o som e pula a música"), ("DndOn,Timer=1500", "ativa o não perturbar e coloca um timer de 25 minutos"), ("Brightness=30,Volume=10", "coloca o brilho em 30 e o volume em 10"),
    };
    static readonly string[] NeverBlind =
    {
        "abaixa a bola", "aumenta a aposta", "o brilho dos seus olhos", "sobe no palco", "para de graça", "pausa dramática", "a próxima parada é a minha", "volta pro trabalho", "tira o lixo", "desliga o fogão", "desliga o wifi", "liga o ar condicionado", "fecha a janela", "abre um chamado", "abre a gaveta", "cancela o pedido", "cancela a reunião das 3",
        "o timer era de 10 minutos", "demorou 20 minutos", "20 minutos atrás", "em 5 minutos eu te ligo", "a música que tocou ontem", "ela canta muito bem", "a tela congelou", "essa tela é cara", "o mudo falou", "silêncio no tribunal", "me avisa quando ele chegar", "avisa quando acabar", "que horas ele vem", "hoje é dia de festa", "tá quente esse café",
        "a carga do caminhão", "tomei um susto", "ninguém tomou água", "não abre o word", "não deixa a tela escura", "não troca de música", "melhor abaixar o volume depois", "se o volume estiver alto abaixa", "aumenta o volume só do chrome", "coloca a música do coldplay", "toca jazz", "pula duas músicas", "manda um áudio", "qual o som do cachorro", "horas extras", "a data do casamento", "previsão do jogo", "bota fé",
    };

    static OrbGrammar BankGrammar() => new(new[] { "home", "media", "focus", "ambience", "inbox", "productivity", "clipboard", "mixer", "system", "ai", "mirror" }, new[] { "Projetos" },
        new[] { "Spotify", "Google Chrome", "Discord", "Visual Studio Code", "WhatsApp", "Calculadora", "Bloco de Notas", "Word", "Excel", "Steam", "Microsoft Edge", "AutoCAD 2027 - English", "AutoCAD Architecture 2027 - English (Danish)", "Reset AutoCAD Settings to Default", "SketchUp 2026", "Opera GX Browser", "NVIDIA App", "OneDrive", "Control Panel" }, new[] { "maria", "joão" }, OrbGrammar.Names);

    static void OrbSenseTests()
    {
        Console.WriteLine("Orb: o banco de frases");
        var g = BankGrammar();
        string Does(string said) => g.Understand(said) is { } all ? string.Join(",", all.Select(Short)) : "-";
        int right = 0, total = 0;
        var wrong = new List<string>(); var missed = new List<string>();
        foreach (var (want, all) in Bank)
            foreach (var said in all.Split('|'))
            {
                total++;
                string got = Does(said);
                if (got == want) right++; else (got == "-" ? missed : wrong).Add($"\"{said}\" deu {got}, era {want}");
            }
        foreach (var m in missed.Concat(wrong)) Console.WriteLine("       " + m);
        var acted = Never.Where(n => Does(n) != "-").Select(n => $"\"{n}\" virou {Does(n)}").ToList();
        foreach (var a in acted) Console.WriteLine("       " + a);
        Console.WriteLine($"       {right} de {total} pedidos entendidos ({100.0 * right / total:0.0}%); {Never.Length - acted.Count} de {Never.Length} frases que não são pedido ignoradas");
        Check("pelo menos 95% dos pedidos do banco são entendidos", right >= total * .95, $"{right} de {total}");
        Check("nenhum pedido vira outra ação", wrong.Count == 0, wrong.Count.ToString());
        Check("o que não é pedido nunca vira ação", acted.Count == 0, acted.Count.ToString());
        double Measure(string name, (string Want, string Said)[] bank, string[] never)
        {
            var all = bank.SelectMany(b => b.Said.Split('|').Select(said => (b.Want, Said: said, Got: Does(said)))).ToList();
            var bad = never.Where(n => Does(n) != "-").ToList();
            foreach (var x in all.Where(x => x.Got != x.Want)) Console.WriteLine($"       {name}: \"{x.Said}\" deu {x.Got}, era {x.Want}");
            foreach (var n in bad) Console.WriteLine($"       {name}: \"{n}\" virou {Does(n)}");
            int ok = all.Count(x => x.Got == x.Want);
            Console.WriteLine($"       {name}: {ok} de {all.Count} ({100.0 * ok / all.Count:0.0}%); ignoradas {never.Length - bad.Count} de {never.Length}");
            Check(name + ": nenhuma ação errada", bad.Count == 0 && all.All(x => x.Got == x.Want || x.Got == "-"));
            return (double)ok / all.Count;
        }
        Check("frases do segundo grupo: 95%", Measure("segundo grupo", Unseen, NeverUnseen) >= .95);
        Check("frases do terceiro grupo: 95%", Measure("terceiro grupo", Blind, NeverBlind) >= .95);
        var lost = g.Commands.Concat(OrbGrammar.Everyday).Where(s => g.Understand(s) is not [var one] || OrbGrammar.Everyday.Contains(s) && g.Understand(OrbSense.Say(one)) is not [_] && one.Verb is not (OrbVerb.Nudge or OrbVerb.Glide)).Take(5).ToList();
        Check("toda frase da lista continua valendo, e a que ele diz de volta também é entendida", lost.Count == 0, string.Join("; ", lost));
        Check("uma condição que ele não entende vira pergunta, nunca ação", g.Nearly("abaixa o volume quando a música acabar") is { Verb: OrbVerb.Volume, By: < 0 } && g.Nearly("me lembra de tirar o bolo em 10 minutos") is { Verb: OrbVerb.Timer, To: 600 }
            && g.Nearly("não abaixa o volume") == null && g.Nearly("qual a capital da frança") == null, $"{g.Nearly("abaixa o volume quando a música acabar")} / {g.Nearly("me lembra de tirar o bolo em 10 minutos")} / {g.Nearly("qual a capital da frança")}");

        // O caminho inteiro, escrito, sem IA. Só ações sem efeito fora do teste: hora e data.
        var orb = new OrbService { Ai = () => new OrbAi(new FakeAi()) };
        string ia = Settings.Current.OrbAi;
        Settings.Current.OrbAi = "";
        try
        {
            void Write(string text) => orb.WriteAsync(text).GetAwaiter().GetResult();
            bool Hour() => System.Text.RegularExpressions.Regex.IsMatch(orb.Reply.Title, @"^\d\d:\d\d$");
            Write("me fala que horas são aí");
            Check("escrito do jeito que se fala, ele faz", Hour(), orb.Reply.Title);
            Write("que horas são em tóquio");
            Check("com um pedaço que não entende, pergunta em vez de fazer", orb.Reply.Title == "Você quis dizer \"que horas são\"?" && !Hour(), orb.Reply.Title);
            Write("sim");
            Check("o sim faz o que foi perguntado", Hour(), orb.Reply.Title);
            Write("sim");
            Check("e vale uma vez só", !Hour(), orb.Reply.Title);
            Write("que horas são em tóquio"); Write("não");
            Check("o não desiste", orb.Reply.Title == "Orb" && !Hour(), orb.Reply.Title);
            Write("que horas são em tóquio"); Write("que dia é hoje"); Write("sim");
            Check("outro pedido no meio esquece a pergunta", !Hour(), orb.Reply.Title);
            Write("timer de 5 horas");
            Check("um timer longo demais é recusado, e não encurtado", orb.Reply is { Title: "Não consigo um timer tão longo", Text: "O máximo é 3 horas." } && !Svc.Focus.Timer.Touched, orb.Reply.ToString());
            Write("avisa a Maria que cheguei bem");
            Check("avisar alguém mostra a mensagem e espera o sim", orb.Pending is { Confirm: true, Who: "Maria", Text: "Cheguei bem" }, $"{orb.Reply} {orb.Pending}");
            orb.Refuse();
            Write("fala pro João que ela esqueceu a chave");
            Check("o que teria de ser reescrito vira pergunta", orb.Pending is { Confirm: false, Who: "João", Text: "" }, $"{orb.Reply} {orb.Pending}");
            Write("deixa pra lá");
            Check("aviso para ninguém não é mensagem", new[] { "fala pra mim que horas são", "diz pra gente que dia é hoje", "avisa que cheguei", "fala a verdade" }.All(t => WhatsApp.Relay(t) == null));
        }
        finally { Settings.Current.OrbAi = ia; }
    }

    /// <summary>
    /// A regra que o reconhecedor do Windows ouve só vale se o Orb entender tudo o que sai dela. Sorteia frases e confere a ação,
    /// e passa por todos os números de 0 a 100.
    /// </summary>
    static void OrbLevels()
    {
        Console.WriteLine("Orb: brilho e volume, a regra");
        var parts = OrbGrammar.LevelParts;
        var rng = new Random(11);
        string Make(string rule, int only = -1)
        {
            var options = parts[rule];
            var (_, tokens) = OrbGrammar.Option(options[only >= 0 ? only : rng.Next(options.Length)]);
            return string.Join(' ', tokens.Select(t => t[0] != '<' ? t : t[^1] == '?' && rng.Next(2) == 0 ? "" : Make(t.Trim('<', '>', '?'))).Where(t => t.Length > 0));
        }
        var g = new OrbGrammar(["home"], []);
        var numbers = Enumerable.Range(0, 101).ToDictionary(n => OrbGrammar.Plain(OrbGrammar.Words(n)));
        string wrong = "";
        int done = 0;
        for (int i = 0; i < 30_000; i++)
        {
            string said = i % 4 == 0 ? Make("pedido") : Make("ajuste"), plain = OrbGrammar.Plain(said);
            done++;
            var hit = g.Heard(said);
            bool called = OrbGrammar.Wakes.Any(w => plain.StartsWith(OrbGrammar.Plain(w) + " ", StringComparison.Ordinal));
            // O número dito tem de ser o número feito.
            var tail = System.Text.RegularExpressions.Regex.Match(plain, "(?:^| )(?<n>(?:" + string.Join('|', numbers.Keys.OrderByDescending(k => k.Length)) + "))(?: por cento)?$");
            bool amount = !tail.Success || plain.EndsWith("monitor um") || plain.EndsWith("monitor dois") || hit is { } h && numbers[tail.Groups["n"].Value] is var n && (h.Command.To == n || h.Command.To == null && Math.Abs(h.Command.By) == n);
            bool thing = !plain.Contains("brilho") || hit?.Command.Verb is OrbVerb.Brightness or OrbVerb.Glide;
            bool sound = !(plain.Contains("volume") || plain.Contains(" som")) || hit?.Command.Verb == OrbVerb.Volume;
            if (hit == null || hit.Value.Called != called || !amount || !thing || !sound) { wrong = $"{said} -> {(hit is { } x ? Short(x.Command) : "nada")}"; break; }
        }
        Check($"tudo o que a regra ouve, o Orb entende ({done} frases sorteadas)", wrong == "", wrong);
        string missed = "";
        for (int n = 0; n <= 100; n += n == 0 ? 3 : 1)
            foreach (var (say, verb) in new[] { ("abaixa o brilho pra ", OrbVerb.Brightness), ("aumentar o volume para ", OrbVerb.Volume), ("bota o som em ", OrbVerb.Volume), ("brilho ", OrbVerb.Brightness), ("e aí orb diminui o volume pra ", OrbVerb.Volume) })
                foreach (var end in new[] { "", " por cento" })
                    if (g.Heard(say + OrbGrammar.Words(n) + end)?.Command is not { } c || c.Verb != verb || c.To != n) missed = say + n;
        Check("qualquer número de 0 a 100 vira o valor pedido (menos 1 e 2)", missed == "", missed);
        string Did(string said) => g.Heard(said) is { } hit ? Short(hit.Command) : "nada";
        Check("abaixar ao máximo é ir a zero", Did("abaixa o volume ao máximo") == "Volume=0" && Did("aumenta o volume ao máximo") == "Volume=100", Did("abaixa o volume ao máximo"));
        var last = new OrbCommand(OrbVerb.Volume, By: -15);
        OrbCommand? Then(string said) => g.Heard(said) is { } hit ? OrbGrammar.Continue(hit.Command, last) : null;
        Check("a frase cortada no meio continua o ajuste", Then("para vinte por cento") is { Verb: OrbVerb.Volume, To: 20, By: 0 } && Then("pra zero") is { To: 0 } && Then("abaixa pra dez") is { To: 10 }
            && Then("no máximo") is { To: 100 } && Then("mais dez por cento") is { To: null, By: 10 } && Then("menos cinco por cento") is { To: null, By: -5 } && Then("mais") is { To: null, By: -15 });
        Check("sem um ajuste antes, o resto da frase não faz nada", g.Heard("para vinte por cento") is { } alone && OrbGrammar.Continue(alone.Command, null) == null);
        Check("ruído sem palavra não derruba", g.Heard("") == null && g.Heard("e aí orb") is { Called: true, Command.Verb: OrbVerb.Wake } && g.Heard("vinte") == null);
        var lines = g.Lines(false);
        Check("com a regra, a lista não repete os ajustes, e o resto continua nela", lines.Count < g.Lines().Count / 2 && !lines.Contains("aumentar o brilho") && lines.Contains("mais alto") && lines.Contains("pausar a música") && lines.Contains("deixa a tela mais clara"));
        var xml = System.Xml.Linq.XDocument.Parse(OrbGrammar.LevelRules);
        var ids = xml.Descendants().Where(x => x.Name.LocalName == "rule").Select(x => x.Attribute("id")!.Value).ToHashSet();
        Check("o arquivo da regra é válido e não aponta para o que não existe", xml.Descendants().Where(x => x.Name.LocalName == "ruleref").All(x => ids.Contains(x.Attribute("uri")!.Value[1..])));
    }
}
