using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;

namespace ZenNitro.Core.Net;

// «Физическая сеть» на Windows: привязка сокета к интерфейсу провайдера через
// IP_UNICAST_IF. Пока туннель поднят, обычный сокет уходит в TUN, и пинг до
// ноды «1 мс» врёт дважды — так меряем мимо туннеля, честно.
public static class Physical
{
    public static readonly string[] TunNames = { "ZenTun", "ZenTun2", "ZenTun3", "ZenTun4" };
    public static string TunName { get; set; } = TunNames[0];
    public const string AwgName = "ZenTunAWG";

    private const int IP_UNICAST_IF = 31;
    private const int IPV6_UNICAST_IF = 31;

    [DllImport("iphlpapi.dll")]
    private static extern int GetBestInterface(uint dwDestAddr, out uint pdwBestIfIndex);

    private static volatile int _cached = -1;
    private static volatile int _preferred = -1;
    private static long _preferredUntil;

    private static bool IsOurs(NetworkInterface n) =>
        n.Name.StartsWith("ZenTun", StringComparison.OrdinalIgnoreCase) ||
        n.Name.StartsWith("ZenNitro", StringComparison.OrdinalIgnoreCase) ||
        n.Description.Contains("wintun", StringComparison.OrdinalIgnoreCase) ||
        n.Description.Contains("sing-tun", StringComparison.OrdinalIgnoreCase) ||
        n.Description.Contains("AmneziaWG", StringComparison.OrdinalIgnoreCase) ||
        n.Description.Contains("WireGuard", StringComparison.OrdinalIgnoreCase);

    public static bool IsVirtual(NetworkInterface n) =>
        IsOurs(n) || (int)n.NetworkInterfaceType == 53 ||
        n.Description.Contains("TUN", StringComparison.OrdinalIgnoreCase) ||
        n.Description.Contains("TAP-", StringComparison.OrdinalIgnoreCase) ||
        n.Description.Contains("VPN", StringComparison.OrdinalIgnoreCase) ||
        n.Name.Contains("VPN", StringComparison.OrdinalIgnoreCase);

    private static IEnumerable<NetworkInterface> Candidates() =>
        NetworkInterface.GetAllNetworkInterfaces().Where(n =>
            n.OperationalStatus == OperationalStatus.Up &&
            n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) &&
            !IsOurs(n) &&
            n.GetIPProperties().GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any)));

    private static int Idx(NetworkInterface n) => n.GetIPProperties().GetIPv4Properties()?.Index ?? -1;

    // Все физические интерфейсы с IPv4-шлюзом — для NetCheck (параллельная проверка).
    public sealed record Adapter(int Index, string Name, string Ip, string Gateway, string Description, NetworkInterfaceType Type);

    public static List<Adapter> AllPhysicals()
    {
        var list = new List<Adapter>();
        try
        {
            foreach (var n in Candidates().Where(n => !IsVirtual(n)))
            {
                var idx = Idx(n);
                if (idx <= 0) continue;
                var props = n.GetIPProperties();
                var ip = props.UnicastAddresses.FirstOrDefault(a => a.Address.AddressFamily == AddressFamily.InterNetwork)?.Address.ToString() ?? "";
                var gw = props.GatewayAddresses.FirstOrDefault(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any))?.Address.ToString() ?? "";
                list.Add(new Adapter(idx, n.Name, ip, gw, n.Description, n.NetworkInterfaceType));
            }
        }
        catch { }
        return list;
    }

    // Автопоиск адреса телефона при раздаче по USB-модему (RNDIS / Android USB Ethernet).
    public static string? FindPhoneGateway()
    {
        try
        {
            var all = AllPhysicals();
            var usb = all.FirstOrDefault(a =>
                a.Description.Contains("NDIS", StringComparison.OrdinalIgnoreCase) ||
                a.Description.Contains("Android", StringComparison.OrdinalIgnoreCase) ||
                a.Description.Contains("USB", StringComparison.OrdinalIgnoreCase) ||
                a.Gateway.StartsWith("192.168.42.") || a.Gateway.StartsWith("192.168.43.") || a.Gateway.StartsWith("172.20.10."));
            if (usb != null && usb.Gateway.Length > 0) return usb.Gateway;
            return all.FirstOrDefault(a => a.Gateway.Length > 0)?.Gateway;
        }
        catch { return null; }
    }

    // NetCheck нашёл живой физический интерфейс, пока дефолтный маршрут молчал —
    // запоминаем его на 5 минут.
    public static void PreferIfIndex(int idx)
    {
        if (idx <= 0) return;
        _preferred = idx;
        _cached = idx;
        _preferredUntil = Environment.TickCount64 + 300_000L;
    }

    // Индекс IPv4-интерфейса провайдера.
    public static int IfIndex()
    {
        try
        {
            var cands = Candidates().ToList();
            var real = cands.Where(n => !IsVirtual(n)).ToList();
            if (_preferred > 0 && Environment.TickCount64 < _preferredUntil && real.Any(n => Idx(n) == _preferred))
                return _preferred;
            if (GetBestInterface(BitConverter.ToUInt32(IPAddress.Parse("1.1.1.1").GetAddressBytes(), 0), out var best) == 0 &&
                real.Any(n => Idx(n) == (int)best))
                return _cached = (int)best;
            if (_cached > 0 && real.Any(n => Idx(n) == _cached)) return _cached;
            var pick = real.OrderBy(n => n.NetworkInterfaceType == NetworkInterfaceType.Ethernet ? 0 : 1).FirstOrDefault()
                       ?? cands.FirstOrDefault();
            var idx = pick == null ? -1 : Idx(pick);
            if (idx > 0) _cached = idx;
            return idx;
        }
        catch { return _cached; }
    }

    public static List<string> ForeignVpn()
    {
        try
        {
            if (GetBestInterface(BitConverter.ToUInt32(IPAddress.Parse("1.1.1.1").GetAddressBytes(), 0), out var best) != 0) return new();
            return NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up && Idx(n) == (int)best && IsVirtual(n) && !IsOurs(n))
                .Select(n => n.Description).ToList();
        }
        catch { return new(); }
    }

    public static NetworkInterface? Nic()
    {
        var idx = IfIndex();
        return idx <= 0 ? null : Candidates().FirstOrDefault(n => n.GetIPProperties().GetIPv4Properties()?.Index == idx);
    }

    public static string Describe()
    {
        var n = Nic();
        if (n == null) return "сеть не найдена";
        var kind = n.NetworkInterfaceType switch
        {
            NetworkInterfaceType.Wireless80211 => "Wi-Fi",
            NetworkInterfaceType.Ethernet or NetworkInterfaceType.GigabitEthernet or NetworkInterfaceType.FastEthernetT => "Ethernet",
            NetworkInterfaceType.Ppp => "модем",
            _ when IsVirtual(n) => "виртуальный (чужой VPN)",
            _ => n.NetworkInterfaceType.ToString()
        };
        var ip = n.GetIPProperties().UnicastAddresses.FirstOrDefault(a => a.Address.AddressFamily == AddressFamily.InterNetwork)?.Address;
        return $"{kind} «{n.Name}» {ip}";
    }

    public static bool Online() => Candidates().Any();

    public static string Kind() => Nic()?.NetworkInterfaceType switch
    {
        NetworkInterfaceType.Wireless80211 => "Wi-Fi",
        NetworkInterfaceType.Ethernet or NetworkInterfaceType.GigabitEthernet or NetworkInterfaceType.FastEthernetT => "Ethernet",
        null => "",
        _ => "other"
    };

    public static bool Ipv6DisabledInSystem()
    {
        try
        {
            using var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\Tcpip6\Parameters");
            return k?.GetValue("DisabledComponents") is int v && (v & 0xFF) == 0xFF;
        }
        catch { return false; }
    }

    public static void BindTo(Socket s, int idx)
    {
        if (idx <= 0) return;
        try
        {
            if (s.AddressFamily == AddressFamily.InterNetwork)
                s.SetSocketOption(SocketOptionLevel.IP, (SocketOptionName)IP_UNICAST_IF, IPAddress.HostToNetworkOrder(idx));
            else if (s.AddressFamily == AddressFamily.InterNetworkV6)
                s.SetSocketOption(SocketOptionLevel.IPv6, (SocketOptionName)IPV6_UNICAST_IF, idx);
        }
        catch { }
    }

    public static void Bind(Socket s) => BindTo(s, IfIndex());

    public static Socket Tcp(AddressFamily af = AddressFamily.InterNetwork)
    {
        var s = new Socket(af, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        Bind(s);
        return s;
    }

    public static Socket Udp(AddressFamily af = AddressFamily.InterNetwork)
    {
        var s = new Socket(af, SocketType.Dgram, ProtocolType.Udp);
        Bind(s);
        return s;
    }

    public static async Task<Socket> ConnectOnAsync(int ifIndex, IPEndPoint ep, int timeoutMs, CancellationToken ct = default)
    {
        var s = new Socket(ep.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        if (ifIndex > 0) BindTo(s, ifIndex);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeoutMs);
        try
        {
            await s.ConnectAsync(ep, cts.Token);
            return s;
        }
        catch
        {
            s.Dispose();
            throw;
        }
    }

    public static Task<Socket> ConnectAsync(IPEndPoint ep, int timeoutMs, CancellationToken ct = default) =>
        ConnectOnAsync(IfIndex(), ep, timeoutMs, ct);

    public static bool IsIp(string s) => IPAddress.TryParse(s.Trim('[', ']'), out _);

    public static NetworkInterface? FindByName(string name) =>
        NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(n => n.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
}
