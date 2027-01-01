using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Principal;

namespace TzOrbity;

/// <summary>
/// Aberta por um programa que é administrador (um gerenciador de arquivos elevado, um instalador), a ilha herda isso: o Windows
/// recusa o reconhecimento de voz (0x800455A0), não deixa arrastar arquivos até ela, e tudo o que ela abre também vira
/// administrador. Ela não precisa de nada disso, então se reabre com os direitos comuns da pessoa, os da área de trabalho.
/// </summary>
internal static class Elevation
{
    /// <summary>Vai na linha de comando da cópia reaberta: ela nunca tenta de novo, aconteça o que acontecer.</summary>
    internal const string Mark = "--sem-admin";

    /// <summary>Por que não deu para reabrir; null = não foi preciso ou deu certo. Quem abre registra depois de escolher a pasta de dados.</summary>
    internal static string? Problem { get; private set; }

    /// <param name="split">A conta tem as duas formas, a comum e a de administrador. Sem isso (UAC desligado) não há para onde voltar.</param>
    internal static bool Wanted(bool elevated, bool split, IEnumerable<string> args) => elevated && split && !args.Contains(Mark);

    internal static bool Wanted(IEnumerable<string> args) => Wanted(Environment.IsPrivilegedProcess, Split(), args);

    /// <summary>true = a cópia comum já está abrindo e esta deve sair.</summary>
    internal static bool Reopen(string[] args)
    {
        try
        {
            if (Environment.ProcessPath is not { Length: > 0 } exe) return false;
            using var me = WindowsIdentity.GetCurrent();
            // A janela da área de trabalho primeiro; com outro programa no lugar dela, um Explorer desta sessão.
            GetWindowThreadProcessId(GetShellWindow(), out int shell);
            int session = Process.GetCurrentProcess().SessionId;
            var from = Process.GetProcessesByName("explorer").Where(p => p.SessionId == session).Select(p => p.Id).Prepend(shell).Where(id => id != 0).Distinct();
            foreach (int id in from)
            {
                if (Borrow(id, me.User) is not { } token) continue;
                try { Start(token, exe, args); return true; }
                finally { CloseHandle(token); }
            }
            Problem = "aberta como administrador, e não há uma área de trabalho comum de onde reabrir";
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException or UnauthorizedAccessException) { Problem = "aberta como administrador, e não reabriu sem ele: " + e.Message; }
        return false;
    }

    /// <summary>A linha de comando com cada argumento entre aspas, do jeito que o Windows a separa de volta.</summary>
    internal static string Line(string exe, IEnumerable<string> args) => string.Join(' ', args.Prepend(Mark).Prepend(exe).Select(Quote));

    static string Quote(string text)
    {
        var line = new System.Text.StringBuilder("\"");
        int slashes = 0;
        foreach (char c in text)
        {
            if (c == '\\') { slashes++; continue; }
            // Antes de aspas, cada barra conta em dobro.
            line.Append('\\', c == '"' ? slashes * 2 + 1 : slashes).Append(c);
            slashes = 0;
        }
        return line.Append('\\', slashes * 2).Append('"').ToString();
    }

    /// <summary>Os direitos daquele processo, se for da mesma pessoa e não for administrador.</summary>
    static IntPtr? Borrow(int process, SecurityIdentifier? user)
    {
        IntPtr handle = OpenProcess(QueryLimited, false, process);
        if (handle == IntPtr.Zero) return null;
        try
        {
            if (!OpenProcessToken(handle, TokenQuery | TokenDuplicate | TokenAssignPrimary, out var token)) return null;
            try
            {
                using var owner = new WindowsIdentity(token);
                // Com a senha de outra pessoa ("executar como"), a área de trabalho não é de quem abriu.
                if (owner.User != user || Info(token, Elevated) != 0) return null;
                return DuplicateTokenEx(token, AllAccess, IntPtr.Zero, 2, 1, out var copy) ? copy : null;
            }
            finally { CloseHandle(token); }
        }
        finally { CloseHandle(handle); }
    }

    static void Start(IntPtr token, string exe, string[] args)
    {
        var info = new StartupInfo { Size = Marshal.SizeOf<StartupInfo>() };
        var line = new System.Text.StringBuilder(Line(exe, args));
        if (!CreateProcessWithTokenW(token, 0, exe, line, 0, IntPtr.Zero, Environment.SystemDirectory, ref info, out var started)) throw new Win32Exception();
        CloseHandle(started.Thread);
        CloseHandle(started.Process);
    }

    // TokenElevationType: 2 = a metade de administrador de uma conta que tem as duas.
    static bool Split()
    {
        using var me = WindowsIdentity.GetCurrent();
        return Info(me.Token, ElevationType) == 2;
    }

    static int Info(IntPtr token, int what) => GetTokenInformation(token, what, out int value, sizeof(int), out _) ? value : -1;

    const int QueryLimited = 0x1000, ElevationType = 18, Elevated = 20;
    const uint TokenAssignPrimary = 1, TokenDuplicate = 2, TokenQuery = 8, AllAccess = 0x02000000;   // MAXIMUM_ALLOWED

    [StructLayout(LayoutKind.Sequential)]
    struct StartupInfo
    {
        public int Size;
        public IntPtr Reserved, Desktop, Title;
        public int X, Y, Width, Height, Columns, Rows, Fill, Flags;
        public short Show, Reserved2;
        public IntPtr Reserved3, Input, Output, Error;
    }
    [StructLayout(LayoutKind.Sequential)] struct ProcessInfo { public IntPtr Process, Thread; public int Id, ThreadId; }

    [DllImport("user32.dll")] static extern IntPtr GetShellWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, out int process);
    [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr OpenProcess(int access, bool inherit, int process);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
    [DllImport("advapi32.dll", SetLastError = true)] static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);
    [DllImport("advapi32.dll", SetLastError = true)] static extern bool GetTokenInformation(IntPtr token, int what, out int value, int size, out int needed);
    [DllImport("advapi32.dll", SetLastError = true)] static extern bool DuplicateTokenEx(IntPtr token, uint access, IntPtr security, int level, int type, out IntPtr copy);
    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool CreateProcessWithTokenW(IntPtr token, int logon, string application, System.Text.StringBuilder line, uint flags, IntPtr environment,
        string directory, ref StartupInfo startup, out ProcessInfo started);
}
