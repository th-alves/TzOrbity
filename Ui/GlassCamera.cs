using System.Buffers;
using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace TzOrbity;

/// <summary>
/// Fotografa a tela deixando de fora as janelas da ilha, pela lupa do Windows. O outro jeito é tirar a ilha de todas as capturas
/// durante a foto, e aí ela pisca em gravações e na tela compartilhada. A lupa é uma janela que nunca aparece, numa thread própria:
/// a foto leva uns 10 ms e não passa pela interface.
/// Só com um monitor: com mais de um, a lupa pode derrubar o programa, e uma queda dessas não se segura com catch.
/// </summary>
internal static class GlassCamera
{
    /// <summary>As ferramentas desligam para conferir o outro jeito.</summary>
    internal static bool Off;
    const int MaxFails = 3;
    /// <summary>Medido: umas 4 fotos em mil saem inteiras pretas, até duas seguidas. Só acredita no preto que continua.</summary>
    const int BlackTries = 5, BlackWait = 40;
    static bool _dark;       // a última foto aceita era preta de verdade: não precisa conferir de novo

    static readonly object Gate = new();
    static Dispatcher? _thread;
    static int _fails;

    // Daqui para baixo, só a thread da lupa mexe.
    static IntPtr _host, _lens;
    static int _w, _h;
    static IntPtr[] _skip = Array.Empty<IntPtr>();
    static readonly Scaling Callback = Receive;        // o Windows guarda o ponteiro: precisa viver tanto quanto a lupa
    static Frame? _shot;

    sealed class Frame
    {
        public required byte[] Pixels;
        public required int Stride, Width, Height;     // do destino, em meia resolução
        public required int Left, Top;                 // onde a parte visível começa no destino
        public bool Done, Lit;                         // Lit = há algum ponto que não é preto
    }

    static bool OneScreen => GetSystemMetrics(80) == 1;       // SM_CMONITORS

    internal static bool Ready => !Off && Volatile.Read(ref _fails) < MaxFails && OneScreen;

    /// <summary>A mesma foto em meia resolução de <c>GrabHalf</c>, sem as janelas de <paramref name="skip"/>. Null = não deu; vale o outro jeito.</summary>
    internal static async Task<(BitmapSource? image, byte[] stamp)?> TakeAsync(int x, int y, int wpx, int hpx, IntPtr[] skip, byte[]? previous)
    {
        try
        {
            for (int i = 1; ; i++)
            {
                var (taken, black) = await Worker().InvokeAsync(() => Take(x, y, wpx, hpx, skip, previous), DispatcherPriority.Normal).Task.WaitAsync(TimeSpan.FromSeconds(2));
                if (taken == null) break;
                if (black && !_dark && i < BlackTries) { await Task.Delay(BlackWait); continue; }
                _dark = black;
                Volatile.Write(ref _fails, 0);
                return taken;
            }
        }
        catch (Exception e) { Log.Write(e); }
        if (Interlocked.Increment(ref _fails) == MaxFails) Log.Write("vidro: a lupa do Windows não respondeu; a ilha pode piscar em gravações");
        return null;
    }

    static Dispatcher Worker()
    {
        lock (Gate)
        {
            if (_thread != null) return _thread;
            using var ready = new ManualResetEventSlim();
            // Com fila de mensagens: uma janela que não responde seguraria os avisos que o Windows manda a todas.
            var t = new Thread(() => { _thread = Dispatcher.CurrentDispatcher; ready.Set(); Dispatcher.Run(); }) { IsBackground = true, Name = "vidro" };
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
            ready.Wait();
            return _thread!;
        }
    }

    static ((BitmapSource? image, byte[] stamp)? Photo, bool Black) Take(int x, int y, int wpx, int hpx, IntPtr[] skip, byte[]? previous)
    {
        if (!OneScreen) return default;
        int w2 = Math.Max(1, wpx / 2), h2 = Math.Max(1, hpx / 2);
        // Fora do monitor não há o que fotografar: fica preto, como na cópia comum. Só pares, para o meio pixel cair no lugar.
        if (Part(x, w2, GetSystemMetrics(0)) is not { } across || Part(y, h2, GetSystemMetrics(1)) is not { } down) return default;
        if (!Prepare(across.Count * 2, down.Count * 2, skip)) return default;

        int stride = w2 * 4;
        var px = ArrayPool<byte>.Shared.Rent(stride * h2);
        try
        {
            Array.Clear(px, 0, stride * h2);
            var shot = _shot = new Frame { Pixels = px, Stride = stride, Width = across.Count, Height = down.Count, Left = across.Skip, Top = down.Skip };
            int left = x + across.Skip * 2, top = y + down.Skip * 2;
            bool asked = MagSetWindowSource(_lens, new Native.RECT { Left = left, Top = top, Right = left + across.Count * 2, Bottom = top + down.Count * 2 });
            // "Deu certo" sem ter entregado a imagem também é falha.
            return asked && shot.Done ? (IslandWindow.PrepareGlass(px, w2, h2, previous), !shot.Lit) : default;
        }
        finally { _shot = null; ArrayPool<byte>.Shared.Return(px); }
    }

    /// <summary>De <paramref name="half"/> pontos em meia resolução a partir de <paramref name="from"/>, quantos pular e quantos cabem na tela.</summary>
    internal static (int Skip, int Count)? Part(int from, int half, int screen)
    {
        int skip = from < 0 ? (-from + 1) / 2 : 0;
        int count = Math.Min(half, (screen - from) / 2) - skip;
        return count > 0 ? (skip, count) : null;
    }

    static bool Prepare(int w, int h, IntPtr[] skip)
    {
        if (_lens == IntPtr.Zero)
        {
            if (!MagInitialize()) return false;
            _host = CreateWindowEx(0x080800A0, "Static", "TzOrbity: vidro", 0x80000000, 0, 0, w, h, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);   // nunca mostrada
            if (_host != IntPtr.Zero) _lens = CreateWindowEx(0, "Magnifier", "", 0x40000000, 0, 0, w, h, _host, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
            if (_lens == IntPtr.Zero || !MagSetImageScalingCallback(_lens, Callback)) { Close(); return false; }
            (_w, _h) = (w, h);
        }
        if ((_w, _h) != (w, h))
        {
            const uint quiet = 0x0002 | 0x0004 | 0x0010;       // NOMOVE, NOZORDER, NOACTIVATE
            if (!SetWindowPos(_host, IntPtr.Zero, 0, 0, w, h, quiet) || !SetWindowPos(_lens, IntPtr.Zero, 0, 0, w, h, quiet)) return false;
            (_w, _h) = (w, h);
        }
        if (_skip.AsSpan().SequenceEqual(skip)) return true;
        _skip = Array.Empty<IntPtr>();
        if (!MagSetWindowFilterList(_lens, 0, skip.Length, skip)) return false;
        _skip = skip;
        return true;
    }

    static void Close()
    {
        if (_host != IntPtr.Zero) DestroyWindow(_host);
        _host = _lens = IntPtr.Zero;
        _skip = Array.Empty<IntPtr>();
        MagUninitialize();
    }

    /// <summary>O Windows entrega a imagem inteira; cada quadrado de 2×2 vira um ponto. Exceção aqui derrubaria o app: nada sai daqui.</summary>
    static bool Receive(IntPtr lens, IntPtr source, Header from, IntPtr target, Header to, Native.RECT whole, Native.RECT visible, IntPtr dirty)
    {
        byte[]? pair = null;
        try
        {
            if (_shot is not { } shot || source == IntPtr.Zero || from.Width != shot.Width * 2 || from.Height != shot.Height * 2 || from.Stride < from.Width * 4) return true;
            int row = shot.Width * 8, light = 0;
            pair = ArrayPool<byte>.Shared.Rent(row * 2);
            for (int y = 0; y < shot.Height; y++)
            {
                var at = source + (nint)from.Offset + (nint)(y * 2L * from.Stride);
                Marshal.Copy(at, pair, 0, row);
                Marshal.Copy(at + (nint)from.Stride, pair, row, row);
                int o = (shot.Top + y) * shot.Stride + shot.Left * 4;
                for (int i = 0; i < row; i += 8, o += 4)
                {
                    for (int c = 0; c < 3; c++) light |= shot.Pixels[o + c] = (byte)((pair[i + c] + pair[i + 4 + c] + pair[row + i + c] + pair[row + i + 4 + c] + 2) >> 2);
                    shot.Pixels[o + 3] = 255;
                }
            }
            shot.Lit = light != 0;
            shot.Done = true;
        }
        catch { }
        finally { if (pair != null) ArrayPool<byte>.Shared.Return(pair); }
        return true;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Header { public uint Width, Height; public Guid Format; public uint Stride, Offset; public nuint Size; }

    delegate bool Scaling(IntPtr lens, IntPtr source, Header from, IntPtr target, Header to, Native.RECT whole, Native.RECT visible, IntPtr dirty);

    const string Magnifier = "Magnification.dll";
    [DllImport(Magnifier), DefaultDllImportSearchPaths(DllImportSearchPath.System32)] static extern bool MagInitialize();
    [DllImport(Magnifier), DefaultDllImportSearchPaths(DllImportSearchPath.System32)] static extern bool MagUninitialize();
    [DllImport(Magnifier), DefaultDllImportSearchPaths(DllImportSearchPath.System32)] static extern bool MagSetWindowSource(IntPtr lens, Native.RECT area);
    [DllImport(Magnifier), DefaultDllImportSearchPaths(DllImportSearchPath.System32)] static extern bool MagSetWindowFilterList(IntPtr lens, uint mode, int count, IntPtr[] windows);
    [DllImport(Magnifier), DefaultDllImportSearchPaths(DllImportSearchPath.System32)] static extern bool MagSetImageScalingCallback(IntPtr lens, Scaling callback);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateWindowEx(uint ex, string kind, string name, uint style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr module, IntPtr extra);
    [DllImport("user32.dll")] static extern bool DestroyWindow(IntPtr window);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int w, int h, uint flags);
    [DllImport("user32.dll")] static extern int GetSystemMetrics(int index);
}
