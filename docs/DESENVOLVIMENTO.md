# TzOrbity

Dynamic Island para Windows 10/11 (x64). C# · WPF · .NET 10.

## Como compilar e instalar
    dotnet run                                  # testar
    dotnet publish -c Release -r win-x64 -o publish   # gera publish\TzOrbity.exe (arquivo único)
    tools\vpk.exe pack -u TzIsland -v 2.7.0 -p publish -e TzOrbity.exe -i Assets\TzOrbity.ico -c win -o releases
Rode `releases\TzIsland-win-Setup.exe` para instalar. Detalhes de empacotamento, publicação no
GitHub Releases e atualização automática (Velopack): **docs/VELOPACK.md**. O `installer.iss` é legado e não é usado pelo release.

## Arquitetura
    Core/       configurações (JSON), barramento de eventos (Hub), motor de mola (Motion), P/Invoke, IPC
    Services/   integrações com o Windows: mídia (SMTC), bateria, volume/microfone (Core Audio),
                brilho (WMI + DDC/CI), Bluetooth, arquivos, notificações, câmera, voz (Orb), clima, agenda, foco
    Ai/         monitor de agentes: um adaptador independente por provedor (IAgentAdapter)
    Ui/         janela da ilha, kit de estilos, páginas (uma por módulo) e janela de configurações
Os módulos são configurados em Configurações > Seções. O serviço de mídia também atende à pílula e ao Início, mesmo com a página desligada.

## Animação "estilo Apple"
Tamanho, raio dos cantos, entrada do conteúdo e o indicador da barra inferior usam **molas amortecidas**
(`Core/Motion.cs`), não curvas fixas: há overshoot sutil, a velocidade é preservada se você interromper
(entrar e sair rápido não "trava"), e o conteúdo entra em cascata com atraso. O loop de animação só roda
enquanto algo se move (consumo ocioso ≈ 0). Botões têm "squish" ao clicar e rolagem tem inércia.
Para desligar tudo: Configurações > Movimento > Animações. A ilha também obedece à preferência “Efeitos de animação” do Windows (*Configurações → Acessibilidade → Efeitos visuais*; com ela desligada, a página *Movimento* mostra um botão que abre essa tela); se ela estiver desligada, o app fica sem molas — religue nas duas telas para testar.

### O que o Orb entende

**Números parecidos.** "Quinze" e "onze" se confundem num microfone fraco (visto no teste do usuário em 30/12/2026). Lido certo, o segundo número mais provável fica 4 ou mais atrás; trocado, quase colado. Por isso um número quebrado só vale se nenhum múltiplo de cinco estiver a menos de 3 (`LocalEar.Settle`). "Não, quinze minutos", até 30 s depois, corrige o timer (`OrbSense.Amended`).

O nome mal lido ("Fecha a nível" era "Fecha o NVIDIA") é comparado pelo som só com os programas abertos (`OrbGrammar.Closing`, `LocalEar.Closing`): com ruído, 183 de 190 certos contra 90 da leitura livre, sem trocar um pelo outro. Só para quem disse "fecha" e um nome que não é coisa da casa ("fecha o zíper" fica em -5,5 do Zap): até -6 fecha (-3,5 sem o chamado ou respondendo qual), até -12 pergunta, e longe disso pergunta "Qual programa você quer fechar?". Com uma IA ligada, fechar continua sendo resolvido no PC: os nomes dos programas abertos nunca vão para ela. Ela só tem `fechar_programa` para frases de outro jeito, e um nome que a pessoa não disse vira pergunta.

**Acordar sozinho**. Um vídeo no alto-falante acordou o Orb com notas de -8 a -9,9 (30/12/2026); os chamados da pessoa ficaram quase todos entre -5,1 e 0,9. Por isso: com som saindo do PC (`SpeakerSound`, só o medidor) o chamado precisa de -6, e no meio de fala corrida também (com -7, uma fala de vídeo passou com -6,1 num momento em que o medidor não viu som); e insistir só conta em outra fala. Custa chamados: sem som nenhum, 170 de 182 valem; com outra voz 10 dB abaixo da pessoa, 36 de 74 (51 sem a regra, mas com 3 falsos); 5 dB abaixo, 12 (24 sem). Com vídeo alto, o caminho é o atalho; melhorar isso pede cancelar o eco do alto-falante. A bancada não reproduz o vídeo de verdade: valem as linhas "chamado recusado" do Diagnóstico.

**Sistema** (`Ui/Pages/SystemPage.cs`, `Ui/Pages/SystemParts.cs`). As telas vêm de `Services/ScreenService.cs` (QueryDisplayConfig para o nome e a identidade, IDesktopWallpaper para o papel de parede) e casam com as do brilho pela identidade, nunca pela ordem. Durante a prova a frequência nova não é gravada no Windows ("Manter" grava a nova, voltar grava a antiga), então uma queda de energia no meio também volta ao que era. O brilho é lido de novo a cada abertura. `Services/NetworkService.cs` ignora adaptadores virtuais e conta os bytes só com os detalhes abertos. `Services/NightLight.cs` só escreve nos dois formatos que conhece. A página não recebe mais cartões de outras páginas: a estrutura de `Core/Cards.cs` continua, sem nenhuma página usando. Conferir: `TzOrbity.Tests.exe --sistema <pasta>` (testes e fotos) e `--sistema real <pasta>` (só lê este PC, com a página viva).

**Voz** (`Core/OrbSpeech.cs`, `Services/OrbVoice.cs`, `Services/OnnxVoice.cs`). Só responde em voz alta a quem pediu falando, e só com o ouvido próprio. `OrbSpeech.Spoken` decide o que é dito: a resposta, sem as dicas da tela; andamento, contagem de envio e texto de mensagem nunca. O pedido é feito na hora e a voz vem uns 0,5 s depois. Enquanto ela toca, `LocalEar.Cover` tapa o ouvido, e o prazo de escuta recomeça 0,4 s depois do fim: "Volume em 20%" no alto-falante é um pedido perfeito. Chamar por cima da voz não funciona (as duas se misturam); clique e atalho a calam. Sem som e de ponta a ponta, com a voz voltando pelo microfone: `ORB_ECO=1 ORB_VOZ=Maria TzOrbity.exe --shot pasta --voice proprio`; com `ORB_ECO=destapado` o teste tem de falhar.

**Enviar mensagem por voz** (`OrbService.AskToSend`, `Letter`; desenho em `ChatCard.Show(OrbLetter)`). Falada, a mensagem vira `OrbPending { Confirm, Spoken }` e o balão a mostra enquanto isso existir, depois "enviando" e "enviada" no mesmo cartão. A resposta é lida por `OrbGrammar.Answer`; no ouvido próprio, `LocalEar.Confirming` desliga a comparação pelo som. Com a IA no meio de vários pedidos, o ouvido só abre depois deles (`HearChoice`). Texto que não cabe (`ChatCard.Fits`) ou ilha já aberta: a página do Orb, com os mesmos botões. "Corrigir" põe o texto na caixa da página. Nas vozes do Windows, com ruído: 35 de 36 respostas certas, nenhum sim falso em 24 falas que não eram resposta (a errada, "manda", virou "não"). Testes: `OrbLetterTests`; com a voz do Orb voltando pelo microfone, `ORB_ECO=carta` em `--voice proprio`; na tela, `--banner --letter --live`; imagens, `--orb` (`orb-mensagem.png`).

**Fechar programas** (`OrbVerb.Quit`, `Services/AppWindows.cs`). O nome tem de bater; ouvido só por aproximação, fecha sem perguntar apenas se o programa está aberto (distância até -6), senão pergunta. Sem repetir o chamado (o caso mais comum: "abre X" e logo "fecha X"), a aproximação só pergunta, e só com o programa aberto. Em 280 falas de conversa, a mais próxima ficou em -9,6. A janela da frente é guardada na hora da pergunta. "Fecha a janela" e "fecha a loja" ficam de fora: são conversa. Medição: `tools/banca-voz/ouvido-proprio`, listas `fecha`, `f3` e `numeros`.

Um pedido passa por três leituras, nesta ordem, e todas dão o mesmo `OrbCommand`:
- `Core/OrbGrammar.cs`: a lista de frases exatas e, para brilho, volume e contraste, uma regra (`LevelParts`) que combina verbo, tela e
  qualquer número. É a única coisa que o reconhecedor do Windows ouve: o que não está ali vira a frase mais parecida, com outra ação.
  Mexeu na regra ou na lista? Meça com `tools/banca-voz` (voz sintetizada com ruído, sem microfone). Palavra opcional no fim da frase
  derruba os acertos com ruído; no começo, não. Medido em 29/12/2026, certos antes e depois da regra, com as frases usadas no ajuste: som
  limpo 57% e 98%, ruído de sala 50% e 84%, muito ruído 40% e 61%. Com 30 frases inéditas: 47% e 70% no limpo, 35% e 55% com ruído.
  Voz sintetizada não é a de uma pessoa: serve para comparar, não para prometer.
  O preço: em 360 falas de conversa (`conversa.txt`), acordado, frases soltas viraram ajuste 89 vezes, contra 57 antes. Por isso, na
  escuta depois de uma resposta, essas sobras só valem com certeza alta (`OrbGrammar.Casual`), e chamado com pedido numa fala só, sem
  certeza alta nem voz ensinada, vira pergunta.
- **"Orb" sozinho com o reconhecedor do Windows** (01/01/2027, só voz sintetizada, com a gramática que o app entrega). De perto: 28 de 30 chamados acordam no primeiro, e 20 de 20 com o
  pedido junto, todos com a ação certa; 8 deles perguntam antes ("Foi…?"). Com eco e ruído: 16 de 30, e 16 de 20
  com o pedido junto, 3 deles com a ação errada (os três perguntavam antes). Falsos em 1.852 falas que não chamavam o Orb (conversa e pedidos sem o nome), antes → agora: abre ou age direto, 17 → 17 de perto e
  10 → 12 de longe; pergunta ("Me chamou?", "Foi…?"), 17 → 31 de perto e 49 → 87 de longe. Quase todas as perguntas novas vêm de pedidos ditos sem o nome. Com certeza alta ele age sem perguntar: 8 desses pedidos, contra 5.
  Música ainda acorda os dois. A bancada não passa pelo corte de volume (`Distant`), que no uso real recusa chamados fracos: ver "só o nome … ignorado: longe" no registro.
  Por isso: o nome sozinho vale até 1,5 s, nunca por repetição, e não passa pela voz ensinada. A lição continua com "E aí, Orb": com o nome só, a voz ensinada acordava 8 a 12 vezes em 3 minutos.
- O chamado vai numa regra à parte (`OrbGrammar.CallRules`) com a saída GARBAGE. Conversa comum que o acordava caiu de 44 para 1 em 360
  falas sintetizadas, mas isso **não vale para uma sala de verdade**: em 30/12/2026, aceitando um chamado só de certeza baixa, uma
  conversa o acordou 6 vezes em 6 minutos (5 de certeza baixa, 1 média) e mudou o volume. Por isso certeza baixa só vale repetida em
  8 s (e certeza média, se a fala passou de 2,2 s), e o que vem depois dela vira pergunta ("Foi isto?"). Não afrouxe com base só na bancada. O Diagnóstico anota cada chamado, aceito
  ou não, com a certeza em número e o volume do microfone. Com o pico abaixo de 0,02 (`Faraway`), só certeza alta: na mesma sala, as
  vozes de longe davam um "chamado" a cada 20 s, com pico de 0,006 a 0,017.
- Medido com uma voz de verdade no microfone do notebook (30/12/2026): 12 de 12 chamados reconhecidos, também com a escuta recém-aberta.
  Esse microfone já tira o ruído sozinho (silêncio digital nas pausas), então um segundo ouvido não ajudaria ali. Os chamados da mesma
  pessoa diferem de 2,2 a 3,5 entre si, acima do limite da voz ensinada (2,5): por isso ela só confirma. Um chamado claro numa voz
  "diferente" acorda perguntando "Me chamou?", e a lição que não serve acaba logo. Durante a lição, nenhum chamado é atendido.
- Ainda em aberto: com ruído forte (3 dB) o Windows nem percebe 7 de cada 10 chamados. Limpar o som antes (Wiener com piso 0,3) levou a
  100% na bancada, com ruído constante e voz sintetizada; o reconhecedor do WinRT não aceita som de fora, então exigiria um segundo
  ouvido com o motor OneCore por COM. Só vale a pena se uma gravação real (`tools/gravar-voz`, que só a pessoa liga) confirmar.
- **Ouvido próprio** (`Services/LocalEar.cs`, `OnnxSpeech.cs`, `Core/SpeechText.cs`; em teste, só na montagem Debug com `Modelos/voz-pt`).
  Quando existe, substitui o reconhecedor do Windows e a fala livre: detector de voz (Silero) → nota do chamado → texto livre → `OrbSense`.
  É como fazem os assistentes de celular. O Windows escolhe sempre alguma frase da lista; aqui, o que não é pedido fica só texto.
  O chamado não é procurado no texto ("Orb" não existe em português, e sai "óbvio"): `CallTree` mede quanto o som combina com ele,
  comparado à melhor leitura livre.
  **O chamado é só "Orb"** desde 31/12/2026 (`OrbText.Call`; desde 01/01/2027 também com o reconhecedor do Windows, ver abaixo).
  Vale só no começo de uma fala, depois de 0,7 s de silêncio ou de uma voz bem mais alta que a TV. Procurado em qualquer ponto, como era o "E aí, Orb", o nome curto
  apareceria em "vou tomar banho" e "obrigado". Medido nesse dia com 10 vozes sintetizadas (`tools/banca-voz/nome`), 28 minutos de conversa: o antigo acordou 3 vezes, o novo
  nenhuma. Chamados ouvidos: 49 de 50 de perto e 38 de 50 com eco e ruído fortes (o antigo, 29 de 30). "Orbital", "ordem" e "orquestra", no começo da fala, são os que mais se confundem.
  A bancada antiga acordava bem menos do que a sala de verdade: o que decide é o registro (`orb: chamado`, `quase um chamado`). As palavras dos pedidos ganham um empurrão na leitura (`SpeechHints`).
  Medido em 30/12/2026, voz sintetizada, 89 pedidos e 68 frases de conversa por gravação (6 gravações, do limpo ao muito ruído):
  ações erradas, Windows 3 a 17 e ele 0 a 1 sem o empurrão, 1 a 2 com ele (que em troca acerta mais: de 61-74 para 67-81 com ruído); conversa que virou pedido, Windows 16 a 23 e ele nenhuma. Custa 190 a 220 MB de memória com o modelo aberto.
  Nota abaixo de `IsSure`, ou aceita na repetição, abre com "Me chamou?" e o pedido só é feito com um "sim" ou repetido.
  **Fim do pedido** (`OrbGrammar.Patience`): o silêncio que encerra depende do que já foi dito. "Volume em vinte", 550 ms; "aumenta o volume", 1,1 s;
  "abaixa o brilho para", 2,6 s. Antes era sempre 550 ms, e uma pausa de 0,7 s antes do número fazia 22 de 80 pedidos saírem pela metade (agora 0 a 2).
  **Segunda passada** (`SpeechList`, `SpeechModel.Among`): quando a leitura livre não dá em pedido, procura na lista o que explica o mesmo som. Distância até -3,5 vale; até -8,
  pergunta "Você quis dizer?". Não afrouxe sem medir conversa (`lista` na bancada).
  **Voz de perto** (`SpeechCut`): no pedido, o que fica 10 dB abaixo da voz mais alta conta como silêncio. Sem isso, com a TV ligada o pedido não terminava nunca (0 de 40; agora 35).
  Com a TV quase tão alta quanto a pessoa (-6 dB), ainda falha.
  **Emenda**: com a resposta na tela, o ouvido próprio já escuta o próximo pedido (`OrbService.Join`). Uma fala curta sem sentido nessa hora volta como "Não entendi: ouvi…", uma vez.
  **Modos do microfone**: o Windows tem três (`tools/gravar-voz/ModeMic.cs`): o padrão, usado hoje, o de fala (junta os dois microfones, tira eco) e o cru. Falta medir com a voz do
  usuário: `tools/gravar-voz` grava os três juntos e `gravado <pasta>` na bancada compara. Trocar só se ganhar por vários pedidos.
  A nota mínima (`IsCall`) saiu da voz sintetizada: o Diagnóstico anota, a cada 5 minutos, quantas falas foram conferidas e a nota mais
  alta, para acertá-la com a sala de verdade. Bancada: `tools/banca-voz/ouvido-proprio`.
  **Segunda escuta** (`OrbService.BetterAsync`, 30/12/2026): a lição do [Dump](https://github.com/JovemDupe/dump), que manda tudo a um reconhecedor grande da
  Microsoft e a uma IA. Aqui o PC tenta primeiro; só o que ele não entendeu, e as mensagens ditadas, são ouvidos de novo, com permissão e em até 6 s
  (`BetterLimit`); falhou ou demorou, vale o que o PC ouviu. Do Dump não se copia: escuta na nuvem o tempo todo para achar o chamado, nem ligar sozinho a permissão de fala do Windows.
  **Despedida** (`OrbGrammar.Farewell`): "valeu, era isso" encerra a conversa, só se a frase inteira for despedida. **Rascunho** (`LocalEar.Drafted`, `OrbService.Draft`):
  o que já foi entendido aparece na ilha nas pausas da fala (não palavra a palavra, como no Dump), só depois de um chamado certo.
  **Não ficar surdo**: um erro ao processar o som descarta a fala e responde com texto vazio (`Stumble`), em vez de matar a escuta; microfone que não abre vira aviso (`Lost`);
  o som da abertura anterior é descartado pela geração; sem uso por 15 min, o modelo sai da memória. Testes: `--orb-repairs`.
- `Core/OrbSense.cs`: o sentido. Acha ação, alvo e valor em qualquer ordem, com gíria e números. Vale para o que foi escrito e para o que a IA transcreveu. **Só age se toda palavra tiver explicação**; com sobra, a IA decide ou, sem ela, o Orb pergunta "Você quis dizer…?".
- A IA, se houver uma ligada.

Quem transforma a fala em texto é o `Services/OnlineEar.cs` (o reconhecimento do Edge, pelo WebView2), se a pessoa ligou a fala livre; senão, a IA. Sem nenhum dos dois, só a lista do Windows. Sem o português do Windows, a fala livre atende sozinha (`OrbService.Unaided`), e o chamado depende da voz ensinada.
O reconhecimento só aceita som a 16 kHz: a 48 kHz ele percebe a fala e devolve texto vazio. As opções de microfone falso do Chromium não valem para ele e abrem o microfone real: teste sempre com arquivo, assim, que não abre nada:
`TzOrbity.exe --shot pasta --voice livre fala.wav` transcreve, cronometra e mede a memória. `TZORBITY_FALA=en-US` troca o idioma. Sem arquivo, você lê 12 pedidos e sai o placar.

Frase que alguém disse e ele não entendeu: ponha em `Tests/OrbSenseTests.cs` com a ação certa, veja falhar e só então mexa no vocabulário. Frase que virou ação sem ser pedido vai para `Never`. `dotnet run --project Tests -- --orb` mede tudo em segundos.
Na primeira medição, sem ajuste, ele entendeu 68% do segundo grupo e 87% do terceiro (102 frases inéditas): espere algo perto do último número com frases que nunca viu, e não os 99% do banco já corrigido.

### Mini Orb
Vive encaixado no meio da borda de baixo da pílula, numa bolsa que a ilha faz em volta dele (`MiniDock.Seat`, `MiniOrbActor.Bowl`). A janela é
só dele (`MiniOrbStage`, em `Ui/MiniOrbView.cs`), logo acima da ilha, para chapéu e faíscas não serem cortados pela região dela. Os cliques
atravessam, menos em cima do corpo. Os gestos são contidos (`Held`): nada cobre o horário. Só com a ilha no pé da tela, sem espaço para a
bolsa, ele fica solto ao lado, com a janela por baixo e os passeios de antes.
- `Ui/MiniOrbActor.cs` — o personagem: nasce, vive, entra na ilha. Não conhece janela; recebe uma `MiniScene` por quadro (coordenadas com origem no alto e no meio da pílula). `Pace` diz de quantos quadros ele precisa agora. Sem mouse nem teclado por 3 minutos (10 com música) ele dorme e sai do relógio; volta sozinho quando alguém mexe (`IslandWindow.IdleFor`).
- `Core/Motion/OrbSoul.cs` — energia, alegria, irritação, curiosidade e a escolha dos gestos; `PointerSense` lê o mouse (susto, visita, cócegas, provocação, carinho).
- `Core/Motion/MiniActs.cs` — os gestos, como funções do tempo; `Jelly.cs` o corpo mole; `MiniFace.cs` as expressões — ele não tem boca, como o Orb: tudo se conta com os olhos, a cor e o corpo; `MiniTrack.cs` o contorno da pílula.
- `Ui/MiniOrbBody.cs` e `Ui/MiniSparks.cs` desenham; `Ui/OrbCostume.cs` é a base das skins, que valem também para o Orb grande. Uma skin é o corpo inteiro no lugar da esfera; só os olhos são os do Orb.
- As skins (`OrbCostumes.cs`, `OrbSkinLab.cs`) só existem em Debug com `tmp/orb-skins.local`; a versão publicada não as contém, nem as imagens.
- Trocar a arte de uma skin: as seis ficam em `tools/skins/skins.webp`, em fundo preto. Ajuste centro, raio, contornos e o lugar dos olhos pintados em `recortar.cs` e rode `dotnet run --file tools/skins/recortar.cs -- tools/skins Assets/Skins folha.png` (sem `--file`, o comando compila o app). A folha mostra o recorte sobre claro e escuro. Os olhos pintados são apagados, e as peças e posições (`pecas.txt`) saem prontas; apoio, balanço, cores e onde ficam os olhos vivos (`FaceSpot`) estão em `OrbCostumes.cs`.
- Gesto novo: a pose em `MiniActs`, a duração, os efeitos e a vontade em `OrbSoul`. `dotnet run --project Tests -- --mini-orb` confere trancos, limites e a volta para casa.

## Ambientação e fontes
- Fontes Inter estáticas embutidas (`Fonts/Inter-Regular.ttf`, `Inter-Medium.ttf`, `Inter-SemiBold.ttf`, `Inter-Bold.ttf`, licença OFL em `Fonts/LICENSE-Inter.txt`). A antiga `Manrope.ttf` (variável, com peso sintetizado pelo WPF) foi removida do projeto; não use uma fonte variável para pesos diferentes.
- Sons da Ambientação sintetizados em tempo real; para trocar por gravações, coloque `rain.mp3`, `forest.mp3`, `cafe.mp3`, `office.mp3`, `lofi.mp3`, `fire.mp3`, `stream.mp3` ou `waves.mp3` na pasta `Sounds\` ao lado do executável.

## Linha de comando (scripts e hooks)
    TzOrbity.exe --notify "Título" "Texto"
    TzOrbity.exe --agent claude --state working|needs_input|done|idle --message "..." [--progress 40]
                 [--usage-session 62 --usage-weekly 30]

Controle local (AutoHotkey, Stream Deck, atalhos do Windows, scripts):

    TzOrbity.exe --timer 25m [--pause|--stop]      # 90s, 1h30m, 45 (min)
    TzOrbity.exe --dnd on|off|toggle
    TzOrbity.exe --volume 40|+5|-5     ·   --mute on|off|toggle
    TzOrbity.exe --page media|focus|system|...
    TzOrbity.exe --media play|pause|next|prev|toggle

Tudo vai pelo mesmo pipe nomeado (`Ipc.PipeName`): a segunda instância repassa o comando à
principal e encerra. Nada de HTTP aberto nem porta na rede.

## Mídia em tela cheia

O botão "Tela cheia" da página Mídia (`IslandWindow.OpenStage`, em `Ui/IslandWindow.Stage.cs`) faz a ilha crescer até ocupar o
monitor em que ela está.

- `Ui/MediaStageWindow.cs`: a janela e a passagem. É uma janela **opaca**: transparente, o Windows copiaria a tela inteira pela
  memória a cada quadro. Ela cresce por cima de uma foto da tela, que fica só na memória e é solta quando a passagem acaba. A forma
  sai de `StageMorph` (só contas, testado).
- `Ui/MediaStage.cs`: o que se vê. O disco, a cobrinha e os controles são os mesmos da página (`Ui/Vinyl.cs`), e o disco voa de uma
  para a outra. Teclas: Esc sai, espaço toca ou pausa, setas andam 5 s, N e P trocam de faixa.
- `Ui/LyricScene.cs`: um verso pronto. Divide as palavras em linhas e já as desenha em imagem, em outro fio e um verso à frente. Nada de
  texto nem de traço vetorial na cena: o Windows os refaria a cada quadro (só o nome gigante de fundo custava metade do processador).
- `Services/SongName.cs` e `Services/LyricsFinder.cs`: a busca. O primeiro lê o nome por trás do título do vídeo e confere o que voltou (título e
  artista; letra errada é pior que nenhuma); o segundo pergunta aos serviços. Mudou a leitura do título? Suba `LyricsService.Format`, ou o "não achou" antigo fica 3 dias.
- `Ui/LyricStage.cs`: a cena. Câmera, entrada das letras e fundo com as cores da capa (`LyricTones`); por quadro só mudam posição e
  opacidade, e tudo é função do tempo da música.
- `Core/Motion/LyricBeat.cs`: o tempo. O LRCMux dá o tempo real de cada palavra (`LyricLine.Words`); sem ele, só há o de cada **linha**, e o de cada palavra é uma estimativa pelas sílabas, e
  por isso pode adiantar ou atrasar um pouco dentro do verso.
- `Core/Motion/SongClock.cs`: o tempo da música, liso, corrigido aos poucos pelo que o player conta.
- Por baixo a ilha continua viva: um aviso a traz para a frente e ela volta a ficar atrás. Enquanto está coberta, as barrinhas e o
  Mini Orb dela descansam. Coberta por outra janela, a cena para.

## Monitoramento de agentes de IA (sem dados inventados)

Com a ilha recolhida, quem trabalha aparece numa mini ilha (`Ui/AgentMini.cs`, com o corpo em `Ui/MiniDrop.cs`, o mesmo do download). Ela mostra só
o nome; a tarefa fica na dica do mouse e na seção. O lugar das peças é um só para todas (`Ui/IslandWindow.Sides.cs`): chamada à esquerda, agente ou
download à direita, nunca os dois.
Com dois ou mais agentes, deslizar nela (arrastar ou dois dedos no touchpad) troca quem está em destaque. A regra fica em `AgentCast.Turn`: a escolha vale até a tarefa acabar, e um pedido de permissão ainda passa na frente.
`Ai/AgentCast.cs` decide quem está em cena e por quanto tempo (só contas, testado); `Ui/IslandWindow.Agent.cs` põe na tela.

A seção (`Ui/Pages/AiPage.cs`) mostra cada agente num `Ui/AgentOrb.cs`: ícone, luz e cometa num desenho só, que pede quadros apenas
enquanto algo se move. Claude Code, Codex e OpenCode têm lugar fixo; os outros entram quando estão abertos. A barra de baixo fala do
agente escolhido e cresce para os detalhes. Um pedido de permissão (`Approvals`, em `Ui/ApprovalCard.cs`) aparece num lugar por vez: na barra
se a seção está aberta, senão no cartão. É o mesmo `ApprovalPanel` nos dois, com as mesmas travas.

O app mostra apenas o que consegue **de fato** saber:
- **Processo aberto**: Claude Code, Codex, Cursor, Ollama, LM Studio.
- **Ollama / LM Studio / endpoints próprios**: consulta HTTP local (`/api/ps`, `/v1/models`) — mostra se está online e os modelos carregados.
- **Claude Code**: sem configurar nada, o app lê o **fim** do arquivo de sessão (`~/.claude/projects/<pasta>/<guid>.jsonl`)
  e mostra o que está em andamento (editando, lendo, executando comando), pergunta ou plano aguardando resposta, tarefa
  concluída e o nome do projeto (`Ai/ClaudeSession.cs`). O formato não é documentado e pode mudar. Arquivos de subagentes
  são ignorados. **Pedidos de permissão** não aparecem no arquivo (a ferramenta fica como "em andamento"): só com hooks.
- **Codex**: o mesmo, no fim de `~/.codex/sessions/ano/mês/dia/rollout-*.jsonl` (`Ai/CodexSession.cs`), do aplicativo ou do terminal.
  Também não é documentado. O comando, o pedido e a resposta nunca saem do leitor. As sessões dos ajudantes que ele abre são ignoradas.
  O "trabalhando" do hook cede para a sessão assim que ela aparece (`AgentMonitor.Told`). A janela dele é a do pacote `OpenAI.Codex_…`,
  de um processo chamado `ChatGPT`: o processo `codex` é só o motor (`Services/AppJump.cs`).
  As tarefas do modo Trabalho rodam na nuvem e não gravam sessão nem chamam hook: o começo e o fim vêm do registro do aplicativo,
  `%LOCALAPPDATA%\Packages\OpenAI.Codex_*\LocalCache\Local\Codex\Logs` (`Ai/CodexWork.cs`). Só as horas; o que ele está fazendo não aparece.
- **Estado exato (trabalhando / precisa de você / concluído)**: via **hooks**, que chamam o `--agent` acima.
- **Limites de uso (anéis de sessão/semana)**: não existe API pública e oficial para isso nessas ferramentas, então os anéis
  ficam como "—" até que *você* alimente com `--usage-session/--usage-weekly` a partir de uma fonte que você tenha.
  Com valores recebidos o app alerta em 80% e 95% e avisa quando o limite de sessão renova.

### Exemplos de hooks (confira o formato atual na documentação de cada ferramenta)
**Configurações → Integrações → Conectar um agente** (ou `TzOrbity.exe --connect-claude|codex|cursor`; desfaz com
`--disconnect-...`). Tudo em `Ai/AgentHooks.cs`; o resto do arquivo de cada agente é preservado.

| Agente | Arquivo | Eventos | Permissão |
|---|---|---|---|
| Claude Code | `~/.claude/settings.json` | `Notification`, `Stop` | sim |
| Codex | `~/.codex/hooks.json` (ou `CODEX_HOME`) | `UserPromptSubmit`, `PermissionRequest`, `Stop`, `Interrupt` | sim |
| Cursor | `~/.cursor/hooks.json` | `beforeSubmitPrompt`, `stop` | não existe esse hook |

- **Codex:** só roda um hook depois que a pessoa o aprova (Configurações → Hooks, ou `/hooks`). A ilha lê a aprovação no
  `config.toml` para dizer que falta, e nunca a grava. O `notify` do `config.toml` fica livre: o próprio Codex o usa.
- **Cursor:** roda também os hooks do `~/.claude/settings.json`. Pela variável `CURSOR_VERSION`, `--agent claude` vindo dele vira
  `cursor`, e o segundo aviso do mesmo fim é descartado. O `stop` dele também dispara quando a pessoa interrompe.
- O Gemini CLI tem hooks, mas ficou de fora: a documentação não cobre o Windows, e parte dos usuários migrou para outra ferramenta.

Claude Code: grava em `~/.claude/settings.json` os eventos `Notification` (pedido de permissão) e `Stop`, preserva o
resto do arquivo e guarda a versão anterior em `settings.json.tzorbity.bak`. `UserPromptSubmit` fica de fora: o texto genérico
dele esconderia o andamento lido da sessão (`Ai/AgentHooks.cs`).

## Privacidade
Tudo local em `%AppData%\TzOrbity`. Internet para clima (Open-Meteo), links ICS que você configurar e, se você ligar uma, a IA do Orb (ver `docs/SEGURANCA.md`).
Câmera só enquanto o Mirror está ligado; microfone só enquanto você fala com o Orb, ou sempre, se
ligar "Escutar sempre"; a voz é reconhecida no próprio PC.
Depois de uma resposta falada, ele ouve mais uns 8 s sem o chamado (dá para desligar).
Com a IA ligada, vai para ela uma fala por chamado (e por essa escuta) ou o que foi escrito para o Orb, só quando a lista não entende; nada é gravado em disco.

## Verificação visual (`--shot`)

Renderiza a ilha em PNG no estado pedido, sem animar e sem passar pelo mutex/bandeja/serviços —
útil para conferir layout depois de mexer em UI, inclusive em escala (equivalente a DPI maior):

```bash
TzOrbity.exe --shot shots --state collapsed
TzOrbity.exe --shot shots --state expanded --page media --scale 1.5
TzOrbity.exe --shot shots --state expanded --page home --style classic
TzOrbity.exe --shot shots --state expanded --page home --look liquid   # tema sem mexer nas preferências
TzOrbity.exe --shot shots --state expanded --page home --welcome      # primeira execução: a pergunta sobre a internet
TzOrbity.exe --shot shots --welcome atualizou --live                  # quem atualiza: só a pergunta sobre os avisos
TzOrbity.exe --shot shots --settings --tab diagnostico --scale 1.5      # janela de Configurações, uma página
TzOrbity.exe --shot shots --settings --tab all --scale 1.25             # todas as páginas; repouso.txt diz se algo segue animando
TzOrbity.exe --shot shots --settings --tab aparencia --scroll 620       # página já rolada até a seção de baixo
TzOrbity.exe --shot shots --settings --tab geral --search som           # resultados da busca
TzOrbity.exe --shot shots --settings --tab integracoes --orb-ai groq --scroll 900   # ajustes da IA do Orb: groq, gemini ou custom (sem chave)
TzOrbity.exe --shot shots --settings --tab all --win 940x560            # janela no tamanho mínimo
TzOrbity.exe --shot shots --state collapsed --live-media --live-pomo    # ilha recolhida com faixa de mentira e timer
```

As páginas são `aparencia`, `movimento`, `comportamento`, `recolhida`, `modulos`, `foco`, `midia`, `notificacoes`,
`integracoes`, `orb`, `geral`, `novidades`, `atalhos`, `jogos`, `privacidade` e `diagnostico` (número a partir de 0 também vale).

Saída: `shots\<estado>[-página]@<escala>x.png` (a pasta `shots/` está no `.gitignore`).
Limitação: os serviços não sobem nesse modo, então widgets de sistema aparecem com valores padrão.

### Matriz de DPI (roda sem abrir janela)

```bash
TzOrbity.exe --shot shots --state expanded --page mixer --demo          # seção cheia, com dados de mentira (nada real é lido)
TzOrbity.exe --shot shots --orb [--live]      # olhos e aura do Orb quadro a quadro; --live mede e fotografa na tela, com voz de mentira e sem microfone
TzOrbity.exe --shot shots --waves             # barras do Timer e do Pomodoro enchendo uma por vez, e a água do copo, quadro a quadro
TzOrbity.exe --shot shots --gap               # o ponteiro (simulado) atravessa o vão até a barra: a ilha não fecha, e a espera vale inteira
TzOrbity.exe --shot shots --mini-orb          # Mini Orb: rostos, skins, gestos e caminhos em volta da ilha, em folhas de contato
TzOrbity.exe --shot shots --mini-orb --live --animate          # o de verdade na tela, uns 40 s: nasce, passeia, entra e volta; sai com erro se algo falhar
TzOrbity.exe --shot shots --mini-orb --live --cost --animate   # gasto do Mini Orb parado, com cada skin e dormindo, em % de um núcleo
TzOrbity.exe --shot shots --costs 5 --rounds 3 --scene chamada,tudo   # gasto por situação, na tela, em % de um núcleo; sem --scene mede todas; --who diz quem pede quadros
TzOrbity.exe --shot shots --orb --cost      # gasto do Orb na tela, em % de um núcleo, por thread; não funciona com um jogo em tela cheia
TzOrbity.exe --paint                       # custo de desenhar cada parte sem placa de vídeo, em ms; fora da tela
TzOrbity.exe --shot shots --virada agenda   # fica aberta até a meia-noite real (ou --ate HH:mm) e escreve o que estava na tela antes e depois; também home e focus
# --software em qualquer ferramenta: desenha na tela sem placa de vídeo, como num PC fraco
TzOrbity.exe --shot shots --news --live   # aviso de novidades na tela, clique e bolinhas; sem --live, vale para as fotos com --settings ou --page
TzOrbity.exe --shot shots --banner [--live]   # balão de notificação quadro a quadro; --live mede e fotografa na tela
TzOrbity.exe --shot shots --state expanded --page ai --live-agents      # agentes de IA reais deste PC
TzOrbity.exe --bench 10 --expanded --animate --gate                     # com animações, mesmo desligadas no Windows
TzOrbity.exe --shot shots --state expanded --page media --battery 15    # anel da bateria: 0 a 100, 80+ (carregando) ou none (PC sem bateria)
TzOrbity.exe --shot shots --cycle shots --offscreen --cover --anim elastic --motion expressive --collapse smooth   # abrir, trocar de página e recolher, quadro a quadro
TzOrbity.exe --shot shots --state expanded --page home --tiles diario:timer,sound   # widgets do Início escolhidos (ou trabalho:…), sem gravar
TzOrbity.exe --shot shots --state expanded --page home --edit [galeria]  # Início em edição com o painel de widgets; galeria = com uma vaga
TzOrbity.exe --shot shots --state expanded --page home --edit --kind focus   # o painel já filtrado: media, plan, focus, day ou system
TzOrbity.exe --shot shots --tray                                        # tela real: o painel muda de altura com o filtro (não usa mouse, teclado nem foco)
TzOrbity.exe --shot shots --state expanded --page orb --orb-error idioma    # avisos do Orb: idioma, fala, microfone, preparando ou outro
TzOrbity.exe --shot shots --voice    # carga do reconhecimento de voz sem segurar a ilha, programas instalados na lista de frases e leitura das telas (não abre o microfone)
TzOrbity.exe --shot shots --voice ouvir     # ABRE o microfone por cerca de um minuto: escuta constante, a lição da voz (abre e desiste), renovação (também no meio de um pedido) e fechamento. Não executa nem mostra o que ouvir
TzOrbity.exe --shot shots --voice chamado   # mede o chamado ensinado com as vozes do Windows, em silêncio e sem microfone: acertos, com ruído, e enganos com outras frases
TzOrbity.exe --shot shots --voice leitura   # VOCÊ lê 11 frases que aparecem na tela, com a sua voz e o seu microfone, e sai o placar. Não executa nada. No PowerShell, termine com | Out-Host
TzOrbity.exe --shot shots --voice livre     # VOCÊ lê 12 pedidos do dia a dia e o modelo deste PC transcreve: o que ouviu, o tempo e o placar. Não executa nada. Também com | Out-Host
TzOrbity.exe --shot shots --voice whatsapp "Nome"   # no WhatsApp de verdade, faz tudo menos apertar Enviar e mostra quem ficou na frente. Numa build Debug, com "enviar" no fim, ENVIA "Teste do Orb às …"
TzOrbity.exe --shot shots --voice whatsapp-ilha "Nome"   # só na build Debug: ENVIA quatro mensagens de teste a essa pessoa pelo caminho da ilha (texto, listas, parágrafos) e confere as linhas no campo
TzOrbity.exe --shot shots --voice troca     # ABRE o microfone por uns 45 s, em silêncio: a sessão que substitui outra recebe som como a aberta do zero, e o vigia percebe quando não?
TzOrbity.exe --shot shots --state expanded --page orb --orb-topic 1         # cartão de comandos em outro assunto (0 a 6; com --demo, 7 é a pergunta "Qual Marina?")
TzOrbity.exe --shot shots --voice brilho    # MUDA o brilho das telas por uns 10 s (valor, contínuo e "mais"), lê de volta do aparelho e devolve o original
TzOrbity.exe --shot shots --state expanded --look liquid --behind claro --opacity 85   # vidro sobre fundo claro, escuro ou foto
TzOrbity.exe --shot shots --glass-live                                  # tela real: minimizar a janela de trás não a deixa no vidro
TzOrbity.exe --shot shots --camera                                      # webcam: confere a troca de cada resolução, sem iniciar o vídeo
TzOrbity.exe --shot shots --sections                                    # tela real: Espelho crescendo com quadro sintético (sem ligar a câmera) e ritmo da rolagem
TzOrbity.exe --shot shots --orb-page                                    # tela real: a roda na barra anda um ícone por clique; o Orb se mexe, atende uma sugestão de mentira e adormece (sem mouse, teclado nem microfone)
TzOrbity.Tests.exe --media-live                                         # um player de mentira aparece no Windows por uns 8 s, ainda sem faixa: a ilha espera, sem erro
TzOrbity.Tests.exe --som-real                                           # TOCA um tom baixo por uns 5 s: o Mixer muda e silencia o próprio teste no Windows; e a página da fala livre (WebView2) fecha sem deixar processos
TzOrbity.Tests.exe --teclas                                             # tecla segurada (interruptor, lista, tela cheia) e o tempo da letra em 0,5x, 1,5x e 2x; não mexe no player da pessoa
TzOrbity.exe --shot shots --escape                                      # tela real, MEXE no mouse e aperta Esc por uns 20 s: a volta ao Início de cada seção e de quem é a tecla
TzOrbity.exe --shot shots --seek                                        # tela real, MEXE no mouse por uns 25 s: arrasta a barra de tempo na Mídia e no Início, com um player de mentira (--live: o que estiver aberto no PC, e volta ao ponto)
TzOrbity.exe --shot shots --home-edit                                   # tela real: atalho de edição do Início, Esc e a marca que abre os ajustes
TzOrbity.exe --shot shots --agents-page                # seção Agentes de IA: todos os estados em quatro tamanhos, e o cometa quadro a quadro
TzOrbity.exe --shot shots --agents-page --live         # a mesma na tela, uns 20 s: volta, partículas, repouso e o pedido entre a barra e o cartão
TzOrbity.exe --shot shots --agents-page --live --codex # em texto, por 40 s, o que a ilha lê do Codex da pasta CODEX_HOME (--registro pasta: tarefas da nuvem numa cópia do registro)
TzOrbity.exe --shot shots --agent-mini [--live] [--music]               # mini ilha dos agentes em folhas de contato; --live mostra na tela um agente de mentira do começo ao fim
TzOrbity.exe --shot shots --agent-mini --live --turn                   # dois agentes de mentira e a troca deslizando
TzOrbity.exe --shot shots --mixer-page [--live | --colors]             # Mixer em quatro tamanhos com som de mentira; --live confere as interações; --colors só lê a cor dos ícones reais
TzOrbity.exe --shot shots --lyric-stage                                 # a letra da tela cheia, em várias telas e quadro a quadro, fora da tela
TzOrbity.exe --shot shots --media-stage [--film] [--rest 20] [--notice] [--again 8] [--real]   # tela real por uns 15 s: a ilha vira tela cheia e volta, com música e letra inventadas; --notice manda um aviso por cima, --again repete e mede a memória, --real usa o botão e o Esc e TOMA o teclado por 3 s
TzOrbity.exe --shot shots --hop [--open]                                # tela real: chiclete na troca Clássico/Flutuante
TzOrbity.exe --shot shots --matrix --state expanded     # 4 DPIs x Clássico/Flutuante = 8 PNGs + relatório
```

A matriz usa `IslandWindow.RenderOnly`: a janela é criada fora da tela, sem `Place()`, sem atalhos
globais, sem o halo e sem captura de tela. Nada aparece no desktop, então ela roda em CI
(`.github/workflows/windows.yml`) e pode ser executada enquanto o app está em uso. O relatório é
`dpi-report.txt`; cada linha mostra DIPs, pixels e a fração de pixels desenhados. Se um caso sair em
branco (arquivo criado, imagem vazia) ou com tamanho diferente do esperado, o processo sai com
código 1 — é o que o workflow lê. Por não copiar a tela, o vidro sai sem o fundo capturado: o
PNG serve para conferir geometria, silhueta e contraste, não o desfoque.

### Estabilidade (roda sem abrir janela)

```bash
TzOrbity.exe --soak        # 3 rodadas
TzOrbity.exe --soak 5      # N rodadas (2 a 20)
TzOrbity.exe --soak 2 --defaults --stress --out soak-stress.txt   # Fase 11.2: estresse ampliado
TzOrbity.exe --endurance 1 --defaults --out endurance-1h.txt      # Fase 11.1: corrida longa (horas)
TzOrbity.exe --fault --defaults                                   # Fase 11.3: exceção real (construtor, Shown, Hidden)
```

Repete a volta completa pela ilha - todas as páginas, os estados recolhido/expandido/banner, os dois estilos
e os três temas - em memória (`RenderOnly`) e compara handles GDI/USER, heap gerenciado depois do GC e
erros contra a amostra depois do aquecimento. Crescimento acima da folga (`Core/Soak.cs`: 8 handles, 8 MB)
ou erro novo faz o processo sair com código 1. Relatório em `%AppData%\TzOrbity\soak.txt` e no console.
Roda no CI (`--soak` é offscreen e não toca no `settings.json`). `--stress` acrescenta inversões, avisos,
trocas de aba, mudanças de aparência e suspensão simulada; `--endurance` mede horas com a régua de
`Core/Endurance.cs`; `--fault` injeta exceções no construtor, em `Shown` e em `Hidden` de uma página e confere
o isolamento, o aviso único, o Diagnóstico e que a página volta a abrir. `--stress` e `--fault` também rodam no CI (`--endurance` não roda no CI). Detalhes e
resultados em `docs/PERF.md`.

## Testes

```bash
dotnet run --project Tests
```
Mais rápido: `TzOrbity.Tests.exe --parte 1/3`, `2/3` e `3/3` são processos separados e podem rodar juntos; some os três rodapés.

Runner próprio (sem pacote externo); o total de casos é o número que o `Tests/` imprime no rodapé
(`dotnet run --project Tests -c Release`, total no rodapé): tarefas recorrentes, molas, perfis de intensidade, geometria do notch, cascata
radial, backup (round-trip, zip malicioso, manifest e esquema mais novo), agenda (RRULE/COUNT/EXDATE/
RECURRENCE-ID/TZID), rotação do log, durações da CLI e agrupamento do diagnóstico. Sai com código 0
quando tudo passa. O workflow `.github/workflows/windows.yml` roda build + testes em `windows-latest`
em todo push e pull request.

## Desempenho

```bash
TzOrbity.exe --bench 10              # recolhido
TzOrbity.exe --bench 10 --expanded   # expandido
TzOrbity.exe --bench 18 --defaults --no-media --listen          # ABRE o microfone: custo de "Escutar sempre", com o reconhecimento do Windows à parte
TzOrbity.exe --bench 18 --defaults --no-media --listen trocas   # o mesmo trocando o reconhecedor a cada 5 s: a memória acumula?
```

Imprime CPU do processo, RAM privada e p95 de quadro, e grava em `%AppData%\TzOrbity\bench.txt`.
Baseline medido e guarda de regressão: **docs/PERF.md**. Os três números também aparecem em
Configurações → Diagnóstico.

## Configurações > Seções

`Ui/Settings/SectionsBoard.cs` é a página inteira: a lista numerada, a prévia (`SectionsPreview.cs`) e as ocultas. Todas as
linhas moram num Canvas só, por cima dos cartões, e por isso deslizam de um painel ao outro.

- O arraste é captura do mouse, sem o `DragDrop` do WPF. `Begin`/`DragTo`/`Release`/`Cancel` são os mesmos métodos do mouse, dos
  testes (`Tests/SectionsTests.cs`) e das fotos (`--shot pasta --settings --tab modulos --board arrastar`).
- Durante o arraste só a página muda. A ilha recebe a ordem ao soltar, numa gravação só, porque a barra dela é remontada.
- `Modules.Place` move entre as visíveis sem mexer nas ocultas: é o que faz uma seção voltar à última posição.
- O desfazer guarda ordem e ligadas juntas, e é esvaziado quando a mudança vem de fora da página.

## Configurações > Desempenho e o modo leve

`Core/LightMode.cs` tem a lista do que pesa. A página e o ícone de velocímetro no topo da ilha leem dela: ajuste pesado novo entra
ali e aparece nos dois. O modo leve muda os ajustes de verdade e guarda em `LightOff` o que desligou. O que a pessoa religar com ele
ativo sai dessa lista. No backup, `BackupReview` trata o microfone guardado como ligado. Para medir: `--bench 4 --expanded --light`
ou `--off vidro,ondas`.

## Ordem das listas

- A matemática do índice existe uma vez em `Core/Ordering` (`Resolve`/`Swap`/`MoveTo`); `Modules` e `HomeWidgets`
  são cascas finas sobre ela. Os casos estão em `Tests/Program.cs`, seção "ordem das listas arrastáveis".
- A ordem do Início tem duas representações — `HomeOrder` (a lista de Módulos) e `CardOrder["home"]` (a grade).
  `CardCatalog.ReconcileHome` é o único que escreve a grade a partir da lista: nativos na ordem da lista, visitantes
  (cartões trazidos de outras seções) onde o usuário os deixou. Um id repetido em duas listas (arquivo escrito por
  versão anterior) não muda o resultado: `HostOf` responde pela seção de origem antes de olhar as outras, então a
  leitura não depende da ordem do dicionário. `Settings.Load` chama a reconciliação ao abrir, então um arquivo com as
  duas metades diferentes não chega a virar tela; `HomeWidgets.Commit` chama a cada movimento e
  `CardCatalog.SyncHomeOrder` grava a lista a partir da grade depois de arrastar na ilha. Não escreva em nenhuma das
  duas por fora desses três caminhos.
- O sintoma que originou isso: a grade era reescrita preenchendo cada vão nativo com o próximo da lista **sem olhar
  onde o cartão mora**. Um cartão deixado em outra seção era copiado de volta e passava a estar nas duas listas; aí
  `HostOf` — então só "a primeira lista que contém o id" — respondia conforme a ordem de leitura do dicionário, e a
  mesma instalação mostrava o cartão na grade e fora dela em execuções seguidas, sem ninguém mexer. Os casos estão em
  `Tests/Program.cs`, seção "ordem do Início: lista e grade".

Conferência visual da aba (o harness não simula mouse, então o arraste em si só se confere à mão):

    TzOrbity.exe --shot shots --settings --tab modulos --scale 1       # cartões de módulo e prévia da barra

## Distribuição

Velopack (atual) vs MSIX (Microsoft Store): a análise e a
recomendação estão em **docs/DISTRIBUICAO.md**.

## Acessibilidade dos controles desenhados à mão

WPF não dá nome acessível, foco nem teclado de graça para o que é desenhado no `OnRender` ou montado com `Border`/`StackPanel`:

- Qualquer elemento desenhado à mão (botão com conteúdo composto, `Border` clicável, interruptor, opção de escolha): `FK.Focusable(elemento, nome)` — nome para o leitor de tela, `Focusable`, tab stop e o anel `K.Ring`. Para botões existe o atalho `FK.Accessible(botão, nome)`, que é a mesma chamada.
- Interruptor: `new SwitchToggle().Named("rótulo")`. Ele já traz foco, Espaço/Enter e o `TogglePattern`; o clique também passa pelo mesmo `Toggle()`.
- Opção de escolha (`ChipRow`): nome, foco e Enter/Espaço já ligados por opção.
- Barra deslizante (`PillSlider`): `new PillSlider { ... }.Named("rótulo")`. Já traz foco, setas (2%, Shift = 10%, PageUp/Down, Home/End) e `IRangeValueProvider`; `ReadOnly` a tira da tabulação.
- Qualquer elemento novo que responda ao mouse precisa dos três: `AutomationProperties.SetName`, `Focusable` + `KeyboardNavigation.SetIsTabStop`, e `FocusVisualStyle = K.Ring`; se o controle tiver estado, um `AutomationPeer` (sem ele o elemento nem existe para o leitor de tela).
