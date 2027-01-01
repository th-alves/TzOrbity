using System.Security.Cryptography;
using System.Text;
using System.Windows.Forms;
using TzOrbity;
using TzOrbity.Selo;

// dotnet run --project tools/selo -- assinar <versão> [reserva.pem]    escreve releases/selo.win.json
// dotnet run --project tools/selo -- conferir [reserva.pem]           diz se a chave é a nova, a antiga ou outra; não grava nada
// Sem o caminho, uma janela pede o arquivo. A senha também é pedida numa janela, onde dá para colar.
const string KeyName = "TzOrbity - atualizacoes 2", Id = "TzIsland";
string root = Directory.GetCurrentDirectory(), keysFile = Path.Combine(root, "Core", "UpdateKeys.cs");
Console.OutputEncoding = Encoding.UTF8;
try
{
    if (!File.Exists(keysFile)) throw new InvalidOperationException("rode na pasta do projeto.");
    switch (args)
    {
        case ["assinar", var version]: Sign(version, null); return 0;
        case ["assinar", var version, var pem]: Sign(version, pem); return 0;
        case ["conferir"]: return Verify(Pick());
        case ["conferir", var pem]: return Verify(pem);
        default: Console.WriteLine("Uso: assinar <versão> [reserva.pem] | conferir [reserva.pem]"); return 2;
    }
}
catch (Exception e) when (e is InvalidOperationException or ArgumentException or IOException or CryptographicException or UnauthorizedAccessException)
{
    Console.Error.WriteLine("ERRO: " + e.Message);
    return 1;
}

void Sign(string version, string? pem)
{
    string package = $"{Id}-{version}-full.nupkg", path = Path.Combine(root, "releases", package), seal = Path.Combine(root, "releases", UpdateSeal.FileName);
    if (!File.Exists(path)) throw new InvalidOperationException("falta " + path);
    using ECDsa key = pem != null ? Spare(pem) : CngKey.Exists(KeyName) || Console.IsInputRedirected ? Daily() : Spare(Pick());
    string hash;
    using (var file = File.OpenRead(path)) hash = Convert.ToHexString(SHA256.HashData(file));
    string json = UpdateSeal.Make(new(Id, version, package, hash, UpdateSeal.ContentOf(path)), key);
    if (UpdateSeal.Open(json, UpdateKeys.For(version), Id, version) == null) throw new InvalidOperationException($"os apps não aceitam a {version} com esta chave.");
    File.WriteAllText(seal, json);
    Console.WriteLine($"selo da {version}: {hash}");
}

int Verify(string pem)
{
    string full = Path.GetFullPath(pem), home = Path.GetFullPath(root).TrimEnd('\\') + "\\";
    if (full.StartsWith(home, StringComparison.OrdinalIgnoreCase)) Console.WriteLine("AVISO: a chave está dentro da pasta do projeto. Guarde-a fora dela.");
    using var key = Spare(pem);
    string mine = Convert.ToBase64String(key.ExportSubjectPublicKeyInfo());
    bool good = UpdateKeys.Current.Contains(mine);
    Console.WriteLine((good ? "NOVA: é a chave certa para publicar." : UpdateKeys.Old.Contains(mine) ? $"ANTIGA: só vale até a {UpdateKeys.OldUntil}. Não serve para publicar." : "DIFERENTE: a senha abre este arquivo, mas nenhum app o aceita.") + " Nada foi gravado.");
    return good ? 0 : 1;
}

ECDsa Daily() => CngKey.Exists(KeyName) ? new ECDsaCng(CngKey.Open(KeyName))
    : throw new InvalidOperationException("a chave não está nesta conta do Windows. Use a reserva: assinar <versão> <reserva.pem>");

ECDsa Spare(string file)
{
    string text = File.ReadAllText(file), password = Ask("Senha da chave reserva: ");
    if (password.Contains("-----") || password.Length > 0 && text.Contains(password)) throw new InvalidOperationException("isso é o conteúdo do arquivo, e não a senha. A senha é a que você criou junto com a chave.");
    return Senha.Abre(text, password) ?? throw new InvalidOperationException($"o arquivo abriu, mas a senha não é a dele ({password.Length} caracteres recebidos).");
}

static string Ask(string what)
{
    Console.Write(what);
    if (Console.IsInputRedirected) return Console.ReadLine() ?? "";
    // No console, Ctrl+V não cola e nada aparece na tela: quem colava a senha não sabia que ela não entrou.
    Console.WriteLine("(na janela que abriu)");
    return Window(() =>
    {
        using var form = new Form { Text = "TzOrbity", ClientSize = new(440, 132), FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false, StartPosition = FormStartPosition.CenterScreen, TopMost = true, Font = new("Segoe UI", 10) };
        var box = new TextBox { Left = 16, Top = 44, Width = 408, UseSystemPasswordChar = true };
        var show = new CheckBox { Text = "Mostrar", Left = 16, Top = 86, Width = 120 };
        var ok = new Button { Text = "Continuar", Left = 324, Top = 84, Width = 100, Height = 32, DialogResult = DialogResult.OK };
        show.CheckedChanged += (_, _) => box.UseSystemPasswordChar = !show.Checked;
        form.Controls.AddRange([new Label { Text = what.TrimEnd(' ', ':') + " (dá para colar com Ctrl+V)", Left = 16, Top = 14, Width = 408 }, box, show, ok]);
        form.AcceptButton = ok;
        form.Shown += (_, _) => { form.Activate(); box.Focus(); };
        return form.ShowDialog() == DialogResult.OK ? box.Text : null;
    });
}

static string Pick() => Window(() =>
{
    using var owner = new Form { TopMost = true };
    using var dialog = new OpenFileDialog { Title = "Escolha a chave reserva", Filter = "Chave (*.pem)|*.pem|Todos os arquivos|*.*" };
    return dialog.ShowDialog(owner) == DialogResult.OK ? dialog.FileName : null;
});

static string Window(Func<string?> ask)
{
    string? got = null;
    var ui = new Thread(() => { Application.EnableVisualStyles(); got = ask(); });
    ui.SetApartmentState(ApartmentState.STA); ui.Start(); ui.Join();
    return got ?? throw new InvalidOperationException("cancelado. Nada foi feito.");
}
