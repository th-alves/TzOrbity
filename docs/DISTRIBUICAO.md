# Distribuição: Velopack ou MSIX?

Esta é uma **escolha de arquitetura**, não uma tarefa. As duas opções disputam o mesmo papel — quem
instala, quem atualiza e qual identidade o Windows enxerga — e não podem coexistir no mesmo app.

## O que cada uma dá

| | Velopack (hoje) | MSIX |
|---|---|---|
| Instalação sem admin | sim (`%LocalAppData%`) | sim |
| Atualização automática | sim (`UpdateManager` + GitHub Releases) | sim (App Installer / Store), mas **fora** do controle do app |
| Identidade de pacote no Windows | **não** | **sim** |
| `UserNotificationListener` (avisos do Windows, WhatsApp) | sim, por consulta (medido em 25/12/2026) | sim, também por evento |
| Assinatura de código | opcional (SmartScreen reclama) | **obrigatória** para instalar fora da Store |
| Captura de áudio/tela, DDC/CI, WMI | sem restrição | capacidades declaradas; algumas exigem revisão |
| `--notify`, `--timer`, IPC por pipe | sim | sim (o executável continua sendo um processo) |
| Complexidade de release | baixa (`release.cmd`) | média (manifesto, `signtool`, empacotamento) |

## O ponto de conflito

> **Correção de 25/12/2026:** ler avisos de outros apps **não** exige pacote. Sem identidade, o Windows 11 devolve o
> acesso como permitido e aceita a consulta; só o evento de mudança falha. O app passou a consultar. O que segue sobre os
> avisos é a análise antiga: esse motivo para migrar deixou de existir.

O Velopack **é** o dono do
update hoje. Manter os dois significa dois atualizadores escrevendo na mesma instalação — não é
suportado. Portanto:

- **Continuar no Velopack** = o Inbox fica restrito ao próprio app, hooks e `--notify`. O WhatsApp nunca
  aparece. É o estado atual, documentado na interface.
- **Migrar para MSIX** = o Inbox do Windows passa a existir de verdade; em troca, o Velopack sai, o
  update passa a depender do pacote (App Installer/Store), e é preciso certificado de assinatura.

## Recomendação

**Ficar no Velopack por enquanto.** O redesign, a paleta de comandos, a API local e a agenda recorrente
são entregas de alto retorno e baixo risco; o Inbox nativo é a única capacidade que justifica o MSIX, e
mexer em distribuição antes de estabilizar a v3.1 troca um canal de atualização que funciona por um
processo de assinatura e empacotamento novo.

**Quando reavaliar**: se o Inbox do Windows virar prioridade de produto (WhatsApp/Teams aparecendo na
ilha), a migração deve ser feita **de uma vez**, não em paralelo:

1. obter um certificado de assinatura de código (EV ou OV) e configurar `signtool`;
2. criar o `Package.appxmanifest` com as capacidades de notificação e startup task;
3. empacotar o publish atual em MSIX e validar instalação/atualização em uma máquina limpa;
4. remover `VelopackApp` do `OnStartup`, o `UpdateService` e as referências `Vpk*` do `.csproj`;
5. publicar o MSIX no GitHub Releases (App Installer) e desativar os releases Velopack antigos.

Até essa decisão, **não investir nos dois lados**.

**Estado em 25/12/2026:** o app sai pelo Velopack (linha 4.13.1); o pacote MSIX é montado por `msix.ps1` e ainda não foi
enviado à Store. Instalação/atualização/rollback em máquina limpa da linha 4.x ainda
não foi validada (ver `docs/VELOPACK.md`).

## Decisão de 23/12/2026: os dois canais

A conta no Partner Center resolveu o que segurava o MSIX: a Store assina o pacote. E o conflito dos dois atualizadores não
existe quando cada cópia tem um só: com identidade de pacote o Velopack não roda (`Packaged.Is`). O GitHub continua no
Velopack e a Store recebe o MSIX de `msix.ps1`. Isto substitui a recomendação acima; os passos estão em `docs/MSIX.md`.

## Antes de publicar

Lista viva do que é só do ambiente de testes ou ainda não foi conferido. Revisar a cada versão.

### Some sozinho na versão pública (build Release)

`release.ps1` e `msix.ps1` param se `tools/verificar-publicacao.ps1` achar no programa algum item de `tools/somente-teste.txt`.

| O quê | Onde aparece no teste |
|---|---|
| "Skins do Orb · Teste local" e as peças das skins | Configurações > Orb (só Debug com `tmp/orb-skins.local`) |
| "Aprovar pela ilha: Codex" (ainda sem teste no Codex) | Configurações > Integrações |
| Ouvido próprio do Orb (`Modelos/voz-pt`, 90 MB; `OnnxSpeech`) | Orb: entende o chamado e a fala livre sem internet |
| Voz do Orb (`Modelos/fala-orb`, 139 MB; `OnnxVoice`) | Orb > Voz do Orb: ele responde em voz alta |
| Data e hora da build ("build de ...") | Geral > Sobre e Atualizações |
| "Modo desenvolvimento (sem instalação Velopack)" | Geral > Atualizações |
| Quadros longos, desempenho, assinaturas de erro e detalhes dos serviços | Diagnóstico (o relatório copiado continua completo) |

Antes de distribuir o ouvido ou a voz do Orb, refazer os `.ort` com a opção `portatil` (`tools/banca-voz/mapear`): os de hoje servem para o processador deste PC.

Ao criar algo que só vale para teste: cercar com `#if DEBUG` e acrescentar o texto a `tools/somente-teste.txt`.

### Testar antes de publicar (decidido em 29/12/2026)

Nada daqui vai ao público sem teste real. A lista que trava a publicação é `tools/pendente-de-teste.txt`: apagar cada linha só depois que o teste passar.

Roteiro: ligar a chave em Configurações > Integrações, abrir uma sessão nova do agente, pedir algo inofensivo que exija permissão, e conferir uma vez **Permitir** e uma vez **Recusar**.

Testado em 29/12/2026: Aprovar pela ilha no Claude Code (Permitir e Recusar). No OpenCode: cartão, Permitir, Recusar e aviso de conclusão.

Limpeza ao desinstalar (`Core/Uninstall.cs`): testada com `--veloapp-uninstall` numa cópia do programa, com a ilha fechada à força. Os avisos do Windows voltaram e as ligações da outra cópia ficaram. Conferida também desinstalando uma instalação de verdade no Windows Sandbox.

O Codex ficou para depois: a chave só existe no ambiente de testes (`#if DEBUG`). Para liberar, testar, tirar o `#if DEBUG` e a linha de `tools/somente-teste.txt`.

Para liberar o ouvido próprio (30/12/2026): passar no uso de verdade; pôr a segunda escuta ("Deixar a IA ouvir o que o Orb não entender", e a Fala livre só para o que o PC não entendeu) em `docs/privacidade.html`; tirar as condições de Debug do `TzOrbity.csproj` e a linha de `tools/somente-teste.txt`; decidir se os 90 MB vão no instalador ou
são baixados por quem quiser; e resolver a licença do modelo: o autor (TelegramMessenger/TinyASR) passou de GPL-3.0 para Apache 2.0 em 29/12/2026, mas a cópia em ONNX que usamos
(csukuangfj/sherpa-onnx-tiny-asr-zipformer-pt-int8) foi feita antes e ainda diz GPL-3.0, embora os pesos sejam os mesmos (SHA-256 `d1e1800a…`). Refazer a conversão a partir da versão Apache, com os avisos de licença do modelo, do Silero e do ONNX Runtime.

Para liberar a voz do Orb (30/12/2026): aprovar no uso de verdade, inclusive o eco do alto-falante; depende do ouvido próprio, porque só ele pode ser tapado enquanto o Orb fala; decidir como os 139 MB chegam a quem quiser;
e cumprir a licença do modelo (Supertonic 3, OpenRAIL-M: levar a licença junto e repassar as restrições de uso; o código é MIT). O pacote usado é o `sherpa-onnx-supertonic-3-tts-int8-2026-05-11` (SHA-256 `82fa96f9…`).

Falta antes de publicar:

- Instalar, atualizar e desinstalar numa conta sem administrador e em outro PC de verdade. Ensaio de 29/12/2026, com uma cópia da
  4.16.0 instalada neste PC sob outro id e um pacote 4.17.0 montado à mão: o `Update.exe` aplicou, a ilha reabriu sozinha, notas, tarefas e
  ajustes ficaram iguais, e a desinstalação com a ilha aberta não deixou arquivos, devolveu os balões do Windows e tirou o início com o Windows.
  A troca levou 22 s, 19 deles com o Windows liberando o programa novo para abrir; nesse tempo nada aparece na tela. Não provou: o Setup, o pacote do
  `vpk`, o delta, a busca pelo GitHub com selo, a pergunta de "Só a ilha avisa" na tela, máquina limpa e conta comum.
- Uma versão de teste maior que a publicada volta sozinha para a do GitHub (o app entende que ela foi retirada). Nos ensaios, desligar a verificação.
- (Fora da lista que trava, com o ok do usuário em 29/12/2026.) Windows limpo, testado em 29/12/2026 no Windows Sandbox (Windows 11, `tmp/sandbox/ensaio.wsb` e `ensaio2.wsb`), com a 4.16.0 pública e uma
  4.17.0 de teste montada pelo `vpk`: instalador das duas, atualização por delta (43 MB; o pacote cheio tem 108), nota intacta, busca e download no GitHub
  com selo, "Atualizar agora" pelo botão (voltou aberta em 6 s), pergunta dos avisos no convite e no Início, apresentação da primeira vez e desinstalação sem
  sobras. Nesse teste o GitHub só tinha a 4.16.0: o caminho pelo botão foi o de volta (4.17.0 -> 4.16.0), e o de ida foi aplicado com o `Update.exe`.
  Não coberto: a 4.16.0 achando sozinha a versão nova no GitHub (só depois de publicar), conta sem administrador e outro PC de verdade.
  A tela do Sandbox congela se a janela dele for minimizada: aí as fotos e os cliques não valem.
- `release.ps1` exige um clone git com o commit no `main`; esta pasta não é um. O `vpk` 1.2.161 já está em `tools/`.
- O publish leva `Microsoft.Web.WebView2.Core.xml` (documentação, 0,7 MB), que não serve para quem usa o app.
- Microsoft Store: a pasta do programa muda a cada versão, então a ligação dos agentes para depois de atualizar, e o registro é particular do pacote, então "Só a ilha avisa" não deve valer. Não testado.
- "Só a ilha avisa" vem desligado e a ilha pergunta uma vez, no Início (decidido em 29/12/2026). Conferir a pergunta numa atualização real da 4.16.0.
- Publicar `docs/privacidade.html` junto com a versão.
- Letras: decidir se o LRCMux vai para o público. Ele é gratuito e de código aberto, mas pega as letras do Deezer, do KuGou e do YouTube Music sem acordo com eles. Para tirar: os dois botões "Mais letras" e `LyricsMoreEnabled` sempre falso.
- Vidro com a ilha aberta: com um monitor a foto do fundo sai pela lupa do Windows (`GlassCamera`) e a ilha não pisca em gravações. Com dois ou mais ela ainda sai da captura por até 0,1 s, mas a cada 3 s e não a cada 0,5 s. Com dois monitores, não testado. Conferir: `--shot pasta --glass-live` (e `--glass-old` para o outro jeito).
- Voz do Orb, 0x800455A0: resolvido em 29/12/2026. O Windows recusa o reconhecimento de voz a um programa aberto como administrador (medido com um
  programa mínimo). A ilha herdava isso de quem a abria, como um gerenciador de arquivos elevado. Agora ela se reabre com os direitos comuns
  (`Core/Elevation.cs`) e, quando não dá (UAC desligado), diz o motivo. Não testado: conta com o UAC desligado.
- A 4.17.0 está escrita em `Core/Changelog.cs` com a data de 02/01/2027: acertar para o dia em que for publicada.
