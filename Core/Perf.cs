using System.Runtime.InteropServices;

namespace TzOrbity;

/// <summary>
/// Medição de custo em repouso (Etapa 24): CPU médio do processo, memória em uso e reservada, pico, alocação por segundo,
/// handles GDI/USER e p95 de quadro. Antes, "não medido" era a resposta para toda decisão de desempenho —
/// inclusive o teto de quadros que custou fluidez. Aqui os números ficam disponíveis para o Diagnóstico e
/// para o modo <c>--bench N</c>, que mede sem depender de alguém olhando a tela.
/// </summary>
public static class Perf
{
    static readonly Process P = Process.GetCurrentProcess();
    static TimeSpan _cpuAt;
    static long _at;
    static bool _hasInterval;
    static long _allocAt;
    static bool _primed;

    /// <summary>CPU do processo (0–100, média do intervalo entre duas amostras).</summary>
    public static double CpuPercent { get; private set; }
    /// <summary>Memória física só deste processo (MB): a coluna Memória do Gerenciador de Tarefas. 0 = este Windows não informa.</summary>
    public static double InUseMb { get; private set; }
    /// <summary>Memória privada reservada (MB): conta também o que está parado e o que o Windows já tirou da memória física.</summary>
    public static double RamMb { get; private set; }
    /// <summary>Pico de memória privada desde a abertura (MB): o custo transitório que a RAM de repouso esconde.</summary>
    public static double PeakRamMb { get; private set; }
    /// <summary>Memória gerenciada alocada por segundo no intervalo (MB/s): mede pressão de GC, não uso.</summary>
    public static double AllocMbPerSec { get; private set; }
    /// <summary>Objetos GDI do processo: um vazamento de região/pincel aparece aqui antes de aparecer na CPU.</summary>
    public static int GdiHandles { get; private set; }
    /// <summary>Objetos USER (janelas, menus, ícones) do processo.</summary>
    public static int UserHandles { get; private set; }
    public static double P95 => MotionStats.Percentile(0.95);

    /// <summary>Marca o início do intervalo de CPU e de alocação. Chame antes de dormir um tempo.</summary>
    public static void Prime()
    {
        try
        {
            P.Refresh();
            _cpuAt = P.TotalProcessorTime;
            _at = Stopwatch.GetTimestamp();
            _hasInterval = false;
            _allocAt = GC.GetTotalAllocatedBytes(false);
            Read();
            _primed = true;
        }
        catch { }
    }

    /// <summary>Fecha o intervalo e atualiza as medidas. Custa menos que um refresh de WMI.</summary>
    public static void Sample()
    {
        if (!_primed) { Prime(); return; }
        try
        {
            P.Refresh();
            var now = Stopwatch.GetTimestamp();
            double s = Stopwatch.GetElapsedTime(_at, now).TotalSeconds;
            if (s > 0.2)
            {
                var cpu = P.TotalProcessorTime;
                double used = (cpu - _cpuAt).TotalSeconds;
                CpuPercent = Math.Clamp(used / s / Math.Max(1, Environment.ProcessorCount) * 100, 0, 100);
                long alloc = GC.GetTotalAllocatedBytes(false);
                AllocMbPerSec = (alloc - _allocAt) / s / 1048576.0;
                _allocAt = alloc;
                _cpuAt = cpu;
                _at = now;
                _hasInterval = true;
            }
            Read();
        }
        catch { }
    }

    /// <summary>Leituras instantâneas do processo já atualizado: RAM, pico e handles.</summary>
    static void Read()
    {
        RamMb = P.PrivateMemorySize64 / 1048576.0;
        var memory = new MemoryCounters { Size = (uint)Marshal.SizeOf<MemoryCounters>() };
        InUseMb = GetProcessMemoryInfo(P.Handle, ref memory, memory.Size) ? memory.PrivateWorkingSet / 1048576.0 : 0;
        PeakRamMb = P.PeakPagedMemorySize64 / 1048576.0;
        GdiHandles = (int)GetGuiResources(P.Handle, 0);
        UserHandles = (int)GetGuiResources(P.Handle, 1);
    }

    public static string Line(bool withMemory = true)
    {
        Sample();
        string cpu = _hasInterval ? $"{CpuPercent:0.0}%" : "n/d";
        string memory = (InUseMb > 0 ? $"{InUseMb:0} MB em uso, " : "") + (RamMb > 0 ? $"{RamMb:0} MB reservados" : "n/d");
        string frame = MotionStats.Frames > 0 ? $"{P95:0.0} ms" : "n/d";
        return $"CPU {cpu} · " + (withMemory ? $"memória {memory} · " : "") + $"p95 {frame}";
    }

    /// <summary>
    /// Saída de console para <c>--bench</c>: o app é WinExe, então sem isso o Console.WriteLine
    /// não aparece quando ele é chamado de um terminal.
    /// </summary>
    public static void AttachConsole()
    {
        try
        {
            if (!AttachConsoleNative(-1)) return;
            var w = new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true };
            Console.SetOut(w);
        }
        catch { /* sem console: o bench.txt continua sendo gravado */ }
    }

    /// <summary>GR_GDIOBJECTS = 0, GR_USEROBJECTS = 1.</summary>
    [DllImport("user32.dll")] static extern uint GetGuiResources(IntPtr process, uint flags);

    /// <summary>PROCESS_MEMORY_COUNTERS_EX2: só o Windows 10 22H2 em diante preenche os dois últimos campos.</summary>
    [StructLayout(LayoutKind.Sequential)]
    struct MemoryCounters
    {
        public uint Size, PageFaults;
        public nuint PeakWorkingSet, WorkingSet, PeakPagedPool, PagedPool, PeakNonPagedPool, NonPagedPool, Pagefile, PeakPagefile, Private, PrivateWorkingSet;
        public ulong SharedCommit;
    }
    [DllImport("psapi.dll")] static extern bool GetProcessMemoryInfo(IntPtr process, ref MemoryCounters counters, uint size);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool AttachConsoleNative(int processId);
}
