namespace TzOrbity;

/// <summary>
/// OpenCode (2.x) não usa hooks em arquivo de ajustes: carrega plugins de uma pasta. A ilha grava só o seu, que avisa quando
/// ele trabalha e, num pedido de permissão, deixa o pedido normal aparecer e responde por ele se a pessoa clicar na ilha.
/// </summary>
public static class OpenCodePlugin
{
    const string Mark = "// Gerado pelo TzOrbity";
    static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config", "opencode");
    public static string FilePath => Path.Combine(Folder, "plugins", "tzorbity.js");
    public static bool Installed => Directory.Exists(Folder);

    public static bool Connected()
    {
        try { return File.Exists(FilePath) && File.ReadAllText(FilePath).StartsWith(Mark, StringComparison.Ordinal); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>Devolve null se deu certo, ou o motivo para mostrar.</summary>
    public static string? Set(bool on)
    {
        try
        {
            // Um arquivo de mesmo nome que não seja da ilha fica como está.
            if (File.Exists(FilePath) && !Connected()) return "Já existe um tzorbity.js que não é da ilha na pasta de plugins. Nada foi alterado.";
            if (!on) { File.Delete(FilePath); return null; }
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, Source(Environment.ProcessPath!));
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write(e); return "Não foi possível gravar o plugin do OpenCode. Nada foi alterado."; }
    }

    /// <summary>Na desinstalação: o plugin sai se chama o programa desta pasta.</summary>
    internal static void Forget(string root) { if (Connected() && Uninstall.Under(root, Program(File.ReadAllText(FilePath)))) File.Delete(FilePath); }

    /// <summary>O programa que um plugin gravado por <see cref="Source"/> chama.</summary>
    internal static string? Program(string source)
    {
        const string key = "const exe = ";
        int at = source.IndexOf(key, StringComparison.Ordinal);
        if (at < 0) return null;
        int end = source.IndexOf('\n', at);
        try { return JsonSerializer.Deserialize<string>(source[(at + key.Length)..(end < 0 ? source.Length : end)].Trim()); }
        catch (JsonException) { return null; }
    }

    internal static string Source(string exe) => Mark + """
         (desligue em Configurações, Integrações). Alterações aqui são perdidas.
        import { spawn, execFile } from "node:child_process"

        const exe = __EXE__
        const tell = (state) => execFile(exe, ["--agent", "opencode", "--state", state], () => {})

        export default {
          id: "tzorbity",
          async setup(ctx) {
            const asking = new Map()

            const ask = (request) => {
              const child = spawn(exe, ["--approve", "opencode"], { stdio: ["pipe", "pipe", "ignore"] })
              asking.set(request.id, child)
              let out = ""
              child.stdout.on("data", (chunk) => (out += chunk))
              child.stdin.on("error", () => {})
              child.on("error", () => asking.delete(request.id))
              child.on("close", async () => {
                if (asking.get(request.id) !== child) return
                asking.delete(request.id)
                try {
                  const { decision } = JSON.parse(out)
                  if (decision === "once" || decision === "reject")
                    await ctx.permission.reply({ sessionID: request.sessionID, requestID: request.id, decision })
                } catch {}
              })
              child.stdin.end(JSON.stringify(request))
            }

            const listen = async () => {
              for await (const event of ctx.event.subscribe()) {
                const data = event.data ?? event.properties ?? {}
                if (event.type === "permission.asked") ask(data)
                else if (event.type === "permission.replied") {
                  // Respondido no próprio OpenCode: o cartão da ilha sai.
                  const child = asking.get(data.requestID)
                  asking.delete(data.requestID)
                  child?.kill()
                } else if (event.type === "session.execution.started") tell("working")
                else if (event.type === "session.execution.succeeded") tell("done")
                else if (event.type === "session.execution.failed" || event.type === "session.execution.interrupted") tell("idle")
              }
            }
            listen().catch(() => {})
          },
        }

        """.Replace("__EXE__", JsonSerializer.Serialize(exe));
}
