using System.Buffers.Binary;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace ZenNitro.Core.Net;

// Защита от перехвата и подмены UDP/53 (NXDOMAIN-спуфинг НСДИ / MSK-IX *.ix.ru):
//   1. Живая диагностика перехвата: UDP/53 с EDNS0+NSID против DoH и TCP/53.
//   2. Зашифрованный DoT (853/TLS) и fallback на TCP/53 (обход UDP/53-перехвата).
//   3. Проверка RCODE=NXDOMAIN и фильтр мусорных/приватных/заглушечных адресов.
//   4. Защита от тихого выбора российских DNS (77.88.8.8 / 77.88.8.1) для зарубежного трафика.
public static class DnsGuard
{
    public sealed record SpoofProbeResult(
        string ResolverIp,
        string Domain,
        bool UdpSpoofed,
        int UdpRcode,
        long UdpMs,
        string UdpNsid,
        int TcpRcode,
        long TcpMs,
        string DohIp,
        long DohMs,
        string Verdict);

    public static readonly string[] CanaryDomains = { "www.youtube.com", "www.whatsapp.com", "www.google.com" };

    public static readonly (string Ip, string Sni)[] DotFallback =
    {
        ("9.9.9.9", "dns.quad9.net"),
        ("149.112.112.112", "dns.quad9.net"),
        ("185.222.222.222", "unfiltered.joindns4.eu"),
        ("94.140.14.14", "dns.adguard-dns.com"),
        ("130.59.31.248", "dns.switch.ch"),
        ("1.1.1.1", "cloudflare-dns.com"),
        ("8.8.8.8", "dns.google"),
    };

    private static readonly string[] SpoofNsidMarkers = { "ix.ru", "nsdi", "msk-ix", "mskix", "spb-ix", "rkn" };

    public static bool IsRuDnsUrl(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return false;
        var l = url.Trim().ToLowerInvariant();
        return l.Contains("77.88.8.8") || l.Contains("77.88.8.1") || l.Contains("dns.yandex");
    }

    public static bool IsUnsafeForeignDnsUrl(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return true;
        var l = url.Trim().ToLowerInvariant();
        if (l == "local" || l.StartsWith("udp://")) return true;
        return IsRuDnsUrl(l);
    }

    public static bool IsSpoofNsid(string nsid)
    {
        if (string.IsNullOrWhiteSpace(nsid)) return false;
        var l = nsid.ToLowerInvariant();
        return SpoofNsidMarkers.Any(m => l.Contains(m, StringComparison.Ordinal));
    }

    public static bool IsSuspiciousAnswer(string ipText)
    {
        if (!IPAddress.TryParse(ipText, out var ip)) return true;
        if (ip.AddressFamily != AddressFamily.InterNetwork) return false;
        var b = ip.GetAddressBytes();
        if (b[0] == 0 || b[0] == 127 || b[0] >= 224) return true;
        if (b[0] == 10) return true;
        if (b[0] == 172 && b[1] >= 16 && b[1] <= 31) return true;
        if (b[0] == 192 && b[1] == 168) return true;
        if (b[0] == 169 && b[1] == 254) return true;
        if (b[0] == 100 && b[1] >= 64 && b[1] <= 127) return true;
        return false;
    }

    public static async Task<List<SpoofProbeResult>> DetectUdpSpoofingAsync(CancellationToken ct = default)
    {
        var results = new List<SpoofProbeResult>();
        var targets = new[] { "8.8.8.8", "1.1.1.1" };
        foreach (var resolver in targets)
        {
            var domain = CanaryDomains[0];
            var (udpCode, udpMs, _, nsid) = await QueryUdpWithNsidAsync(resolver, domain, ct);
            var (tcpCode, tcpMs, tcpIp) = await QueryTcpDnsAsync(resolver, domain, ct);

            var dohSw = Environment.TickCount64;
            var dohAns = await Resolver.QueryAsync("https://9.9.9.9/dns-query", domain, 1, ct);
            var dohMs = Environment.TickCount64 - dohSw;
            var dohIp = dohAns?.ip ?? "";

            var spoofByNsid = IsSpoofNsid(nsid);
            var spoofByNxdomain = udpCode == 3 && (tcpCode == 0 || dohIp.Length > 0);
            var spoofByFastFake = udpCode == 3 && udpMs is >= 0 and <= 5 && tcpMs > udpMs * 3;
            var spoofed = spoofByNsid || spoofByNxdomain || spoofByFastFake;

            string verdict;
            if (spoofed)
            {
                var reasons = new List<string>();
                if (spoofByNsid) reasons.Add($"NSID={nsid}");
                if (spoofByNxdomain) reasons.Add($"UDP=NXDOMAIN при живом TCP/DoH ({tcpIp}|{dohIp})");
                if (spoofByFastFake) reasons.Add($"быстрый NXDOMAIN ({udpMs} мс против TCP {tcpMs} мс)");
                verdict = "ПЕРЕХВАТ UDP/53: " + string.Join("; ", reasons);
            }
            else if (udpCode < 0)
            {
                verdict = "UDP/53 не ответил (таймаут/блок)";
            }
            else
            {
                verdict = $"чисто (UDP rcode={udpCode}, {udpMs} мс; TCP rcode={tcpCode}, {tcpMs} мс)";
            }

            results.Add(new SpoofProbeResult(resolver, domain, spoofed, udpCode, udpMs, nsid, tcpCode, tcpMs, dohIp, dohMs, verdict));
        }
        return results;
    }

    public static async Task<(string ip, int ttl)?> QueryDotAsync(
        string resolverIp, string sni, string host, ushort qtype = 1, int timeoutMs = 4000, CancellationToken ct = default)
    {
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(timeoutMs);
            using var tcp = new TcpClient(AddressFamily.InterNetwork);
            await tcp.ConnectAsync(IPAddress.Parse(resolverIp), 853, cts.Token);
            using var ssl = new SslStream(tcp.GetStream(), false);
            await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = sni }, cts.Token);

            var q = BuildQuery(host, qtype, includeNsid: false);
            var lenBuf = new byte[2];
            BinaryPrimitives.WriteUInt16BigEndian(lenBuf, (ushort)q.Length);
            await ssl.WriteAsync(lenBuf, cts.Token);
            await ssl.WriteAsync(q, cts.Token);
            await ssl.FlushAsync(cts.Token);

            if (!await ReadExactAsync(ssl, lenBuf, cts.Token)) return null;
            var respLen = BinaryPrimitives.ReadUInt16BigEndian(lenBuf);
            if (respLen < 12 || respLen > 65535) return null;
            var resp = new byte[respLen];
            if (!await ReadExactAsync(ssl, resp, cts.Token)) return null;

            var parsed = ParseResponse(resp, qtype);
            if (parsed.rcode == 0 && parsed.ip != null && !IsSuspiciousAnswer(parsed.ip))
                return (parsed.ip, parsed.ttl);
            return null;
        }
        catch { return null; }
    }

    public static async Task<(int rcode, long ms, string? ip)> QueryTcpDnsAsync(
        string resolverIp, string host, CancellationToken ct = default, ushort qtype = 1, int timeoutMs = 3500)
    {
        var t0 = Environment.TickCount64;
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(timeoutMs);
            using var tcp = new TcpClient(AddressFamily.InterNetwork);
            await tcp.ConnectAsync(IPAddress.Parse(resolverIp), 53, cts.Token);
            var stream = tcp.GetStream();

            var q = BuildQuery(host, qtype, includeNsid: false);
            var lenBuf = new byte[2];
            BinaryPrimitives.WriteUInt16BigEndian(lenBuf, (ushort)q.Length);
            await stream.WriteAsync(lenBuf, cts.Token);
            await stream.WriteAsync(q, cts.Token);
            await stream.FlushAsync(cts.Token);

            if (!await ReadExactAsync(stream, lenBuf, cts.Token)) return (-1, Environment.TickCount64 - t0, null);
            var respLen = BinaryPrimitives.ReadUInt16BigEndian(lenBuf);
            if (respLen < 12 || respLen > 65535) return (-1, Environment.TickCount64 - t0, null);
            var resp = new byte[respLen];
            if (!await ReadExactAsync(stream, resp, cts.Token)) return (-1, Environment.TickCount64 - t0, null);

            var parsed = ParseResponse(resp, qtype);
            return (parsed.rcode, Environment.TickCount64 - t0, parsed.ip);
        }
        catch
        {
            return (-1, Environment.TickCount64 - t0, null);
        }
    }

    public static async Task<(int rcode, long ms, string? ip, string nsid)> QueryUdpWithNsidAsync(
        string resolverIp, string host, CancellationToken ct = default, ushort qtype = 1, int timeoutMs = 2000)
    {
        var t0 = Environment.TickCount64;
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(timeoutMs);
            using var udp = new UdpClient(AddressFamily.InterNetwork);
            var q = BuildQuery(host, qtype, includeNsid: true);
            var ep = new IPEndPoint(IPAddress.Parse(resolverIp), 53);
            await udp.SendAsync(q, ep, cts.Token);
            var res = await udp.ReceiveAsync(cts.Token);
            var parsed = ParseResponse(res.Buffer, qtype);
            return (parsed.rcode, Environment.TickCount64 - t0, parsed.ip, parsed.nsid);
        }
        catch
        {
            return (-1, Environment.TickCount64 - t0, null, "");
        }
    }

    public static async Task<(string ip, int ttl, string via)?> ResolveEncryptedOrTcpFallbackAsync(
        string host, CancellationToken ct = default)
    {
        foreach (var (ip, sni) in DotFallback)
        {
            if (ip is "1.1.1.1" or "8.8.8.8") continue;
            var r = await QueryDotAsync(ip, sni, host, 1, 3500, ct);
            if (r != null) return (r.Value.ip, r.Value.ttl, $"DoT {ip}");
        }
        foreach (var ip in new[] { "9.9.9.9", "185.222.222.222", "1.1.1.1", "8.8.8.8" })
        {
            var (rcode, _, ans) = await QueryTcpDnsAsync(ip, host, ct);
            if (rcode == 0 && ans != null && !IsSuspiciousAnswer(ans))
                return (ans, 120, $"TCP/53 {ip}");
        }
        return null;
    }

    private static async Task<bool> ReadExactAsync(Stream s, byte[] buf, CancellationToken ct)
    {
        var off = 0;
        while (off < buf.Length)
        {
            var n = await s.ReadAsync(buf.AsMemory(off, buf.Length - off), ct);
            if (n <= 0) return false;
            off += n;
        }
        return true;
    }

    private static byte[] BuildQuery(string host, ushort qtype, bool includeNsid)
    {
        var ms = new MemoryStream();
        Span<byte> hdr = stackalloc byte[12];
        hdr.Clear();
        var txid = (ushort)RandomNumberGenerator.GetInt32(1, 65535);
        BinaryPrimitives.WriteUInt16BigEndian(hdr, txid);
        hdr[2] = 0x01;
        BinaryPrimitives.WriteUInt16BigEndian(hdr[4..], 1);
        if (includeNsid) BinaryPrimitives.WriteUInt16BigEndian(hdr[10..], 1);
        ms.Write(hdr);

        foreach (var label in host.TrimEnd('.').Split('.'))
        {
            if (label.Length == 0) continue;
            var ascii = new System.Globalization.IdnMapping().GetAscii(label);
            var b = Encoding.ASCII.GetBytes(ascii);
            ms.WriteByte((byte)b.Length);
            ms.Write(b);
        }
        ms.WriteByte(0);
        Span<byte> qtail = stackalloc byte[4];
        BinaryPrimitives.WriteUInt16BigEndian(qtail, qtype);
        BinaryPrimitives.WriteUInt16BigEndian(qtail[2..], 1);
        ms.Write(qtail);

        if (includeNsid)
            ms.Write(new byte[] { 0x00, 0x00, 0x29, 0x04, 0xD0, 0x00, 0x00, 0x00, 0x00, 0x00, 0x04, 0x00, 0x03, 0x00, 0x00 });
        return ms.ToArray();
    }

    private static int SkipName(byte[] m, int p)
    {
        while (p < m.Length)
        {
            var len = m[p];
            if (len == 0) return p + 1;
            if ((len & 0xC0) == 0xC0) return p + 2;
            p += len + 1;
        }
        return p;
    }

    private static (int rcode, string? ip, int ttl, string nsid) ParseResponse(byte[] m, ushort want)
    {
        if (m.Length < 12) return (-1, null, 0, "");
        var rcode = m[3] & 0x0F;
        int qd = BinaryPrimitives.ReadUInt16BigEndian(m.AsSpan(4));
        int an = BinaryPrimitives.ReadUInt16BigEndian(m.AsSpan(6));
        int ns = BinaryPrimitives.ReadUInt16BigEndian(m.AsSpan(8));
        int ar = BinaryPrimitives.ReadUInt16BigEndian(m.AsSpan(10));

        var p = 12;
        for (var i = 0; i < qd; i++) p = SkipName(m, p) + 4;

        string? ip = null;
        var ttl = 0;
        for (var i = 0; i < an && p + 10 <= m.Length; i++)
        {
            p = SkipName(m, p);
            if (p + 10 > m.Length) break;
            var type = BinaryPrimitives.ReadUInt16BigEndian(m.AsSpan(p));
            var rttl = (int)BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(p + 4));
            var rdlen = BinaryPrimitives.ReadUInt16BigEndian(m.AsSpan(p + 8));
            p += 10;
            if (p + rdlen > m.Length) break;
            if (ip == null && type == want && ((want == 1 && rdlen == 4) || (want == 28 && rdlen == 16)))
            {
                ip = new IPAddress(m.AsSpan(p, rdlen)).ToString();
                ttl = rttl;
            }
            p += rdlen;
        }

        for (var i = 0; i < ns && p + 10 <= m.Length; i++)
        {
            p = SkipName(m, p);
            if (p + 10 > m.Length) break;
            var rdlen = BinaryPrimitives.ReadUInt16BigEndian(m.AsSpan(p + 8));
            p += 10 + rdlen;
        }

        var nsid = "";
        for (var i = 0; i < ar && p + 10 <= m.Length; i++)
        {
            p = SkipName(m, p);
            if (p + 10 > m.Length) break;
            var type = BinaryPrimitives.ReadUInt16BigEndian(m.AsSpan(p));
            var rdlen = BinaryPrimitives.ReadUInt16BigEndian(m.AsSpan(p + 8));
            p += 10;
            if (p + rdlen > m.Length) break;
            if (type == 41)
            {
                var optEnd = p + rdlen;
                var q = p;
                while (q + 4 <= optEnd)
                {
                    var code = BinaryPrimitives.ReadUInt16BigEndian(m.AsSpan(q));
                    var len = BinaryPrimitives.ReadUInt16BigEndian(m.AsSpan(q + 2));
                    q += 4;
                    if (q + len > optEnd) break;
                    if (code == 3 && len > 0)
                    {
                        var slice = m.AsSpan(q, len);
                        var ascii = Encoding.ASCII.GetString(slice);
                        nsid = ascii.All(c => c >= 0x20 && c <= 0x7E) ? ascii : Convert.ToHexString(slice);
                    }
                    q += len;
                }
            }
            p += rdlen;
        }
        return (rcode, ip, ttl, nsid);
    }
}
