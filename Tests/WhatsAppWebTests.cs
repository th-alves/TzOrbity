using System.Diagnostics;
using System.IO;
using System.Windows.Automation;

namespace TzOrbity.Tests;

static partial class Program
{
    /// <summary>
    /// O mesmo último passo, mas numa página de verdade: o WhatsApp é uma página do Edge por dentro, e uma página travada responde aos
    /// leitores de tela de outro jeito que uma janela do Windows. Abre o Edge fora da vista, com um perfil temporário e sem internet.
    /// </summary>
    static void WhatsAppWebTests()
    {
        Console.WriteLine("whatsapp: o Enviar numa página de verdade");
        string edge = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), @"Microsoft\Edge\Application\msedge.exe");
        if (!File.Exists(edge)) { Console.WriteLine("  sem o Edge neste PC: não conferido"); return; }
        Task.WaitAll(new[] { (0, false), (3500, false), (6000, true), (9000, true), (0, true) }.Select((c, i) => Task.Run(() =>
        {
            // O toque trava a página por este tempo; só depois ela envia, esvazia o campo e troca o Enviar pelo microfone.
            var (freeze, rich) = c;
            bool lost = i == 4;
            var (end, sent, voice) = Web(edge, freeze, rich, lost);
            Check(lost ? "página que perde o primeiro toque: ele é repetido, uma mensagem só" : $"página travada {freeze / 1000.0:0.0} s depois do toque: uma mensagem só", end == WhatsAppSearch.Handed.Sent && sent == 1 && voice == 0, $"{end}, enviadas {sent}, microfone {voice}");
        })).ToArray());
    }

    static (WhatsAppSearch.Handed End, int Sent, int Voice) Web(string edge, int freeze, bool rich, bool lost)
    {
        string dir = TempDir(); Directory.CreateDirectory(dir);
        string name = "tz" + Guid.NewGuid().ToString("N")[..8], file = Path.Combine(dir, "p.html");
        File.WriteAllText(file, $$"""
            <!doctype html><meta charset=utf-8><title>{{name}} 0 0</title><div style=display:flex><button aria-label=Anexar>+</button>
            {{(rich ? "<div id=t contenteditable role=textbox aria-label=\"Digite uma mensagem para Yuri\" style=\"width:200px\"><p><span>Chego já</span></p></div>" : "<textarea id=t aria-label=\"Digite uma mensagem para Yuri\">Chego já</textarea>")}}<button id=b aria-label=Enviar>&gt;</button></div>
            <script>let sent=0,voice=0,skip={{(lost ? 1 : 0)}};const text=()=>t.value??t.innerText.trim();const say=()=>document.title='{{name}} '+sent+' '+voice;
            b.onclick=()=>{ if(skip-->0)return; if(!text()){voice++;say();return}
              const end=performance.now()+{{freeze}}; while(performance.now()<end);
              sent++; if(t.value)t.value='';else t.innerHTML='<p><br></p>'; b.setAttribute('aria-label','Mensagem de voz'); say(); };</script>
            """);
        using var p = Process.Start(new ProcessStartInfo(edge, $"--app=\"file:///{file.Replace('\\', '/')}\" --user-data-dir=\"{dir}\\perfil\" --no-first-run --force-renderer-accessibility --window-position=-20000,-20000 --window-size=600,300 --disable-features=CalculateNativeWinOcclusion --disable-backgrounding-occluded-windows --disable-renderer-backgrounding --disable-background-networking --disable-sync") { UseShellExecute = false })!;
        try
        {
            AutomationElement? found = null;
            string Title() { try { return found?.Current.Name ?? ""; } catch { return ""; } }
            for (int i = 0; i < 150 && found == null; i++)
            {
                Thread.Sleep(100);
                try { found = AutomationElement.RootElement.FindAll(TreeScope.Children, Condition.TrueCondition).Cast<AutomationElement>().FirstOrDefault(w => { try { return w.Current.Name.Contains(name); } catch { return false; } }); } catch { }
            }
            if (found == null) return (WhatsAppSearch.Handed.Lost, -1, -1);
            var end = WhatsAppSearch.DeliverAsync(() => found, "Yuri", "Chego já", false, TimeSpan.FromSeconds(15), () => { }, CancellationToken.None).GetAwaiter().GetResult();
            Thread.Sleep(freeze + 1500);      // um toque a mais ficaria na fila da página travada
            var n = System.Text.RegularExpressions.Regex.Match(Title(), name + @" (\d+) (\d+)");
            return (end, n.Success ? int.Parse(n.Groups[1].Value) : -1, n.Success ? int.Parse(n.Groups[2].Value) : -1);
        }
        finally
        {
            try { p.Kill(true); p.WaitForExit(5000); } catch { }
            for (int i = 0; i < 20 && Directory.Exists(dir); i++) { try { Directory.Delete(dir, true); } catch { Thread.Sleep(250); } }
        }
    }
}
