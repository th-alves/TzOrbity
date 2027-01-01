using System.Runtime.InteropServices;

namespace TzOrbity;

/// <summary>
/// Um tique regular de uns 16,7 ms. Os timers do .NET andam na grade de 15,6 ms do Windows: pedindo 16, vêm 16 ou 31. Este usa o timer de
/// alta resolução do Windows 10 1803 em diante, sem mudar a grade do sistema, e a linha de execução dorme quando ninguém o usa.
/// </summary>
sealed class FineClock(Action tick)
{
    readonly AutoResetEvent _wake = new(false);
    Thread? _thread;
    IntPtr _timer;
    volatile bool _on;
    long _period;      // em unidades de 100 ns

    /// <summary>Falso = este Windows não tem o timer; quem chama usa o comum.</summary>
    public bool Start(double ms)
    {
        if (_timer == IntPtr.Zero && (_timer = CreateWaitableTimerExW(IntPtr.Zero, null, 2, 0x1F0003)) == IntPtr.Zero) return false;
        Interlocked.Exchange(ref _period, (long)(Math.Clamp(ms, 4, 100) * 10_000));
        if (_on) return true;
        _on = true;
        if (_thread == null) { _thread = new Thread(Run) { IsBackground = true, Name = "compasso" }; _thread.Start(); }
        _wake.Set();
        return true;
    }

    public void Stop() => _on = false;

    void Run()
    {
        while (true)
        {
            _wake.WaitOne();
            long next = Stopwatch.GetTimestamp();
            while (_on)
            {
                // Pelo horário marcado, não pelo fim do tique anterior: o atraso de um não empurra os outros.
                long now = Stopwatch.GetTimestamp(), step = Interlocked.Read(ref _period) * Stopwatch.Frequency / 10_000_000;
                next = next + step < now ? now + step : next + step;
                long due = -Math.Max(1, (next - now) * 10_000_000 / Stopwatch.Frequency);
                if (!SetWaitableTimer(_timer, ref due, 0, IntPtr.Zero, IntPtr.Zero, false) || WaitForSingleObject(_timer, 1000) != 0) Thread.Sleep(16);
                if (_on) tick();
            }
        }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr CreateWaitableTimerExW(IntPtr attributes, string? name, uint flags, uint access);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool SetWaitableTimer(IntPtr timer, ref long due, int period, IntPtr done, IntPtr arg, bool resume);
    [DllImport("kernel32.dll")] static extern uint WaitForSingleObject(IntPtr handle, uint ms);
}
