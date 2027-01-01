using System.IO;
using System.Text.Json;

namespace TzOrbity;

/// <summary>
/// Percebe que o pedido já foi respondido no próprio Claude Code, que não avisa o hook nem o encerra: sem isto o cartão ficava
/// na ilha até o prazo, pedindo o que já estava decidido. Quem conta é o registro da conversa, onde o resultado da ferramenta
/// entra logo depois da resposta. Só lê; na dúvida não conclui nada, e o cartão espera o prazo como antes.
/// </summary>
internal sealed class AnsweredElsewhere
{
    const int Tail = 4 << 20;
    readonly string _path, _tool, _id;
    readonly JsonElement _input;
    readonly Dictionary<string, bool> _open = new();      // chamadas desta ferramenta ainda sem resultado → a entrada é a do pedido
    readonly HashSet<string> _done = new();
    readonly HashSet<string> _early = new();              // chamadas iguais à do pedido, com resultado de depois dele
    readonly DateTime _since = DateTime.UtcNow.AddSeconds(-2);     // o hook leva um instante para abrir
    int _seen;
    readonly MemoryStream _rest = new();
    long _at = -1;
    string? _mine;

    AnsweredElsewhere(string path, string tool, string id, JsonElement input) => (_path, _tool, _id, _input) = (path, tool, id, input);

    internal static AnsweredElsewhere? For(string agent, string json)
    {
        if (agent != "claude") return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            string Get(string name) => root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
            string path = Get("transcript_path"), tool = Get("tool_name");
            if (tool.Length == 0 || !path.EndsWith(".jsonl", StringComparison.OrdinalIgnoreCase) || !File.Exists(path)) return null;
            return root.TryGetProperty("tool_input", out var input) && input.ValueKind == JsonValueKind.Object
                ? new(path, tool, Get("tool_use_id"), input.Clone()) : null;
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Lê o que entrou no registro desde a última vez. Verdadeiro = o pedido já tem resultado.</summary>
    internal bool Check()
    {
        try
        {
            using var file = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            bool cut = false;
            if (_at < 0) { _at = Math.Max(0, file.Length - Tail); cut = _at > 0; }
            if (file.Length < _at) return false;
            file.Position = _at;
            var chunk = new byte[1 << 16];
            for (int n; (n = file.Read(chunk)) > 0; _at += n)
                for (int from = 0; from < n;)
                {
                    int end = Array.IndexOf(chunk, (byte)'\n', from, n - from);
                    _rest.Write(chunk, from, (end < 0 ? n : end) - from);
                    if (end < 0) break;
                    if (!cut) Line(_rest.GetBuffer().AsMemory(0, (int)_rest.Length));       // a primeira depois do corte vem pela metade
                    cut = false;
                    _rest.SetLength(0);
                    from = end + 1;
                }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }

        if (_id.Length > 0) return _done.Contains(_id);
        if (_mine == null)
        {
            // Duas chamadas iguais em aberto, ou nenhuma parecida: não dá para saber qual é a do cartão.
            var same = _open.Where(o => o.Value).Select(o => o.Key).ToList();
            _mine = same.Count == 1 ? same[0] : same.Count == 0 && _open.Count == 1 ? _open.Keys.First() : null;
        }
        if (_mine != null) return _done.Contains(_mine);
        // A resposta chegou ao registro antes da primeira leitura. Confere mais duas vezes: a chamada nova ainda pode aparecer nele.
        _seen = _open.Count == 0 && _early.Count == 1 ? _seen + 1 : 0;
        return _seen >= 3;
    }

    void Line(ReadOnlyMemory<byte> line)
    {
        if (line.Span.IndexOf("\"tool_use"u8) < 0) return;
        try
        {
            using var doc = JsonDocument.Parse(line);
            if (doc.RootElement.ValueKind != JsonValueKind.Object || !doc.RootElement.TryGetProperty("message", out var message) || message.ValueKind != JsonValueKind.Object
                || !message.TryGetProperty("content", out var content) || content.ValueKind != JsonValueKind.Array) return;
            foreach (var block in content.EnumerateArray())
            {
                if (block.ValueKind != JsonValueKind.Object) continue;
                string Get(string name) => block.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
                if (Get("type") == "tool_result") 
                {
                    string id = Get("tool_use_id");
                    _done.Add(id);
                    if (_open.Remove(id, out bool same) && same && doc.RootElement.TryGetProperty("timestamp", out var at) && at.ValueKind == JsonValueKind.String
                        && at.TryGetDateTimeOffset(out var when) && when.UtcDateTime >= _since) _early.Add(id);
                }
                else if (Get("type") == "tool_use" && Get("name") == _tool && Get("id") is { Length: > 0 } use && !_done.Contains(use))
                    _open[use] = block.TryGetProperty("input", out var input) && Matches(input);
            }
        }
        catch (JsonException) { }
    }

    /// <summary>O pedido pode trazer campos a mais que o registro; os do registro têm de ser os mesmos.</summary>
    bool Matches(JsonElement input) => input.ValueKind == JsonValueKind.Object
        && input.EnumerateObject().All(p => _input.TryGetProperty(p.Name, out var v) && JsonElement.DeepEquals(v, p.Value));
}
