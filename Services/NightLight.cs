using Microsoft.Win32;

namespace TzOrbity;

/// <summary>
/// Luz noturna do Windows. Não existe função pública para ela: o estado é um registro que a Microsoft não documenta. Só é
/// alterado quando tem exatamente o formato conhecido; em qualquer outro caso, quem chama abre a tela do Windows.
/// </summary>
static class NightLight
{
    const string Where = @"Software\Microsoft\Windows\CurrentVersion\CloudStore\Store\DefaultAccount\Current\default$windows.data.bluelightreduction.bluelightreductionstate\windows.data.bluelightreduction.bluelightreductionstate";
    const int OffSize = 41, OnSize = 43;

    /// <summary>Ligada, desligada ou nulo quando o formato não é o conhecido (nunca usada, ou outro Windows).</summary>
    internal static bool? State(byte[]? data) => data switch
    {
        { Length: OnSize } when Known(data, 0x15) && data[23] == 0x10 && data[24] == 0 => true,
        { Length: OffSize } when Known(data, 0x13) => false,
        _ => null
    };

    static bool Known(byte[] d, byte size) => d[0] == 0x43 && d[1] == 0x42 && d[2] == 1 && d[3] == 0 && d[18] == size && d[19] == 0x43 && d[20] == 0x42 && d[21] == 1 && d[22] == 0;

    /// <summary>O mesmo registro com a luz trocada; nulo se o formato não é o conhecido.</summary>
    internal static byte[]? Flip(byte[] d)
    {
        if (State(d) is not bool on) return null;
        // O trecho "10 00" depois do segundo cabeçalho é o que diz "ligada".
        byte[] next = on ? d.Take(23).Concat(d.Skip(25)).ToArray() : d.Take(23).Concat(new byte[] { 0x10, 0 }).Concat(d.Skip(23)).ToArray();
        next[18] = on ? (byte)0x13 : (byte)0x15;
        // A hora da mudança: sem ela maior, o Windows ignora o registro.
        for (int i = 10; i < 15; i++) if (next[i] != 0xFF) { next[i]++; break; }
        return next;
    }

    public static bool? On
    {
        get
        {
            if (Demo.On) return false;
            try { using var k = Registry.CurrentUser.OpenSubKey(Where); return State(k?.GetValue("Data") as byte[]); }
            catch (Exception e) { Log.Write(e); return null; }
        }
    }

    public static bool Toggle()
    {
        if (Settings.Ephemeral) return false;
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(Where, true);
            if (k?.GetValue("Data") is not byte[] now || Flip(now) is not { } next) return false;
            k.SetValue("Data", next, RegistryValueKind.Binary);
            return true;
        }
        catch (Exception e) { Log.Write(e); return false; }
    }
}
