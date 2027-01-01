using System.Net.NetworkInformation;
using System.Net.Sockets;
using Microsoft.Win32;
using Windows.Devices.Radios;
using Windows.Networking.Connectivity;

namespace TzOrbity;

/// <summary>Um adaptador de rede de verdade (os de máquina virtual e VPN ficam de fora).</summary>
public sealed record NetLink(string Id, bool Wireless, bool Up, long Speed, string Ip);

/// <summary>O que a seção Sistema mostra no lugar da rede.</summary>
public enum NetKind { Wifi, Ethernet, Both }

/// <summary>Rede: rádio Wi-Fi (ligar/desligar), cabo, qual está em uso e quanto passa por cada um.</summary>
public sealed class NetworkService
{
    Radio? _wifi;

    /// <summary>true = ligado, false = desligado, null = este PC não tem rádio Wi-Fi (ou o acesso foi negado).</summary>
    public bool? WifiOn;
    public bool Connected;
    public string Ssid = "";
    public int Bars;                     // 0…5
    /// <summary>Os adaptadores do PC: no máximo um por cabo e um sem fio, o melhor de cada.</summary>
    public NetLink? Wired, Wireless;
    /// <summary>Adaptador por onde a internet passa agora.</summary>
    public string InUse = "";

    public NetKind Kind => KindOf(WifiOn, Wired, Wireless);

    /// <summary>Cabo ligado manda; com o Wi-Fi conectado também, são os dois. Sem cabo, o Wi-Fi, a não ser que o PC não tenha.</summary>
    internal static NetKind KindOf(bool? wifi, NetLink? wired, NetLink? wireless)
    {
        bool air = wireless is { Up: true };
        if (wired is { Up: true }) return air ? NetKind.Both : NetKind.Ethernet;
        return wifi != null || wireless != null || wired == null ? NetKind.Wifi : NetKind.Ethernet;
    }

    public async Task RefreshAsync()
    {
        if (Demo.On) return;
        try
        {
            await Radio.RequestAccessAsync();
            var radios = await Radio.GetRadiosAsync();
            _wifi = radios.FirstOrDefault(r => r.Kind == RadioKind.WiFi);
            WifiOn = _wifi == null ? null : _wifi.State == RadioState.On;
        }
        catch (Exception e) { Log.Write(e); WifiOn = null; }

        try
        {
            var p = NetworkInformation.GetInternetConnectionProfile();
            Connected = p != null;
            Bars = 0; Ssid = ""; InUse = "";
            if (p != null)
            {
                InUse = p.NetworkAdapter?.NetworkAdapterId.ToString("B") ?? "";
                // Com o cabo em uso, o nome do Wi-Fi vem do perfil dele, e não do da internet.
                var air = p.IsWlanConnectionProfile ? p : NetworkInformation.GetConnectionProfiles().FirstOrDefault(x => x.IsWlanConnectionProfile && x.GetNetworkConnectivityLevel() != NetworkConnectivityLevel.None);
                Ssid = air != null ? air.WlanConnectionProfileDetails.GetConnectedSsid() ?? air.ProfileName : p.ProfileName;
                var bars = (air ?? p).GetSignalBars();
                Bars = bars.HasValue ? bars.Value : (air != null ? 3 : 5);
            }
        }
        catch (Exception e) { Log.Write(e); Connected = false; Ssid = ""; Bars = 0; }

        var links = await Task.Run(ReadLinks);
        NetLink? Best(bool wireless) => links.Where(l => l.Wireless == wireless).OrderByDescending(l => l.Up)
            .ThenByDescending(l => l.Id.Equals(InUse, StringComparison.OrdinalIgnoreCase)).ThenByDescending(l => l.Speed).FirstOrDefault();
        (Wired, Wireless) = (Best(false), Best(true));
    }

    static List<NetLink> ReadLinks()
    {
        var list = new List<NetLink>();
        try
        {
            foreach (var n in NetworkInterface.GetAllNetworkInterfaces())
            {
                bool wireless = n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211;
                if (!wireless && n.NetworkInterfaceType is not (NetworkInterfaceType.Ethernet or NetworkInterfaceType.GigabitEthernet or NetworkInterfaceType.FastEthernetT or NetworkInterfaceType.FastEthernetFx)) continue;
                if (!Real(Plug(n.Id))) continue;
                bool up = n.OperationalStatus == OperationalStatus.Up;
                string ip = up ? n.GetIPProperties().UnicastAddresses.FirstOrDefault(a => a.Address.AddressFamily == AddressFamily.InterNetwork)?.Address.ToString() ?? "" : "";
                list.Add(new NetLink(n.Id, wireless, up, up ? n.Speed : 0, ip));
            }
        }
        catch (Exception e) { Log.Write(e); }
        return list;
    }

    /// <summary>Onde o adaptador está encaixado ("PCI\VEN_10EC…", "USB\VID…"). Os inventados por programas começam com "ROOT\" ou "SWD\".</summary>
    static string Plug(string id)
    {
        using var k = Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Control\Network\{{4D36E972-E325-11CE-BFC1-08002BE10318}}\{id}\Connection");
        return k?.GetValue("PnpInstanceID") as string ?? "";
    }

    internal static bool Real(string plug) => plug.Length > 0 && !plug.StartsWith(@"ROOT\", StringComparison.OrdinalIgnoreCase)
        && !plug.StartsWith(@"SWD\", StringComparison.OrdinalIgnoreCase) && !plug.StartsWith(@"BTH\", StringComparison.OrdinalIgnoreCase);

    /// <summary>Bytes recebidos e enviados pelo adaptador desde que ligou; nulo se ele sumiu.</summary>
    public static (long Down, long Up)? Count(string id)
    {
        try
        {
            var n = NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(x => x.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
            if (n == null) return null;
            var s = n.GetIPStatistics();
            return (s.BytesReceived, s.BytesSent);
        }
        catch (Exception e) when (e is NetworkInformationException or PlatformNotSupportedException) { return null; }
    }

    public async Task<bool> SetWifiAsync(bool on)
    {
        try
        {
            if (_wifi == null) return false;
            var r = await _wifi.SetStateAsync(on ? RadioState.On : RadioState.Off);
            WifiOn = _wifi.State == RadioState.On;
            return r == RadioAccessStatus.Allowed;
        }
        catch (Exception e) { Log.Write(e); return false; }
    }
}

/// <summary>As velocidades do último minuto, em bits por segundo, a partir dos contadores do adaptador.</summary>
public sealed class NetMeter
{
    public const int Room = 60;
    readonly List<(double Down, double Up)> _past = new();
    (long Down, long Up, long At)? _last;

    public IReadOnlyList<(double Down, double Up)> Past => _past;
    public (double Down, double Up) Now => _past.Count == 0 ? (0, 0) : _past[^1];

    public void Reset() { _past.Clear(); _last = null; }

    /// <param name="at">Relógio em ms. O contador volta a zero quando o adaptador reinicia: essa volta não vira velocidade.</param>
    public void Add(long down, long up, long at)
    {
        if (_last is { } l)
        {
            double sec = (at - l.At) / 1000.0;
            if (sec < .2) return;
            bool back = down < l.Down || up < l.Up;
            _past.Add(back ? (0, 0) : ((down - l.Down) * 8 / sec, (up - l.Up) * 8 / sec));
            if (_past.Count > Room) _past.RemoveAt(0);
        }
        _last = (down, up, at);
    }

    /// <summary>"0 kb/s", "850 kb/s", "12,4 Mb/s", "1 Gb/s".</summary>
    public static string Text(double bits)
    {
        var (v, unit) = bits >= 1e9 ? (bits / 1e9, "Gb/s") : bits >= 1e6 ? (bits / 1e6, "Mb/s") : (Math.Round(bits / 1e3), "kb/s");
        return (v >= 100 ? Math.Round(v) : Math.Round(v, 1)).ToString("0.#", AyaKit.Pt) + " " + unit;
    }
}
