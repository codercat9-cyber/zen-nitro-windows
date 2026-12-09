using System.Text;
using System.Text.RegularExpressions;

namespace ZenNitro.Core.Net;

// СТРАНА ГЛАЗАМИ GOOGLE — по IPv4 и по IPv6 выхода (3.9.9, порт Android
// LocalProbe.googleExit). У Google своя база адресов, и она расходится с
// Cloudflare: 08.12.2026 «нода для нейросетей» — ChatGPT и Claude пускали
// (Европа), а Gemini молчал: для Google её IPv4 — Россия ("en-RU"), а IPv6
// того же сервера — Польша ("en-PL").
public static class GoogleGeo
{
    // Где Gemini не работает: Google сам не пускает туда свои нейросети.
    public static readonly HashSet<string> Blocked = new() { "RU", "BY", "CN", "HK", "MO", "IR", "KP", "SY", "CU" };

    // Главная Google без cookie сама называет страну адреса: <html lang="en-RU">.
    private static readonly Regex LangCc = new("<html[^>]*\\blang=\"[a-zA-Z]{2,3}-([A-Z]{2})\"", RegexOptions.Compiled);
    public static string? LangCountry(string head) { var m = LangCc.Match(head); return m.Success ? m.Groups[1].Value : null; }

    // Страница Gemini: "vXmutd":"%.@.\"RU\",\"ZZ\",… — страна, какой выход видит Gemini.
    private static readonly Regex GeminiCc = new("\"vXmutd\":\"%\\.@\\.\\\\\"([A-Z]{2})\\\\\"", RegexOptions.Compiled);
    public static string? GeminiCountry(string page) { var m = GeminiCc.Match(page); return m.Success ? m.Groups[1].Value : null; }

    // Google через IPv6: по IPv6 Google видит не запретную страну, а по IPv4 — запретную (или IPv4 молчит).
    public static bool WantGoogle6(string? v4, string? v6) =>
        !string.IsNullOrEmpty(v6) && !Blocked.Contains(v6) && (string.IsNullOrEmpty(v4) || Blocked.Contains(v4));

    private const string Ua = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36";

    // Читаем страницу, пока find не найдёт своё (или limit байт).
    public static async Task<string?> ScanAsync(HttpClient http, string url, int limit, Func<string, string?> find, CancellationToken ct = default)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.TryAddWithoutValidation("User-Agent", Ua);
            req.Headers.TryAddWithoutValidation("Accept-Language", "en-US,en;q=0.9");
            using var r = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
            if (!r.IsSuccessStatusCode) return null;
            await using var s = await r.Content.ReadAsStreamAsync(ct);
            var buf = new byte[16 * 1024];
            var total = 0;
            var carry = "";
            while (total < limit)
            {
                var n = await s.ReadAsync(buf, ct);
                if (n <= 0) break;
                total += n;
                // Искомое — ASCII; хвост прошлого куска — на стык.
                var text = carry + Encoding.UTF8.GetString(buf, 0, n);
                var hit = find(text);
                if (hit != null) return hit;
                carry = text.Length > 4096 ? text[^4096..] : text;
            }
            return null;
        }
        catch { return null; }
    }

    // Как Google видит выход по IPv4 и по IPv6. Замерные адреса режим
    // «Google через IPv6» не трогает (SingBoxConfig.GoogleProbe); сервер сам
    // выходит на ipv4.google.com по IPv4 и на ipv6.google.com по IPv6.
    public static async Task<(string? v4, string? v6)> ExitAsync(HttpClient http)
    {
        var a = ScanAsync(http, "https://ipv4.google.com/?hl=en", 16 * 1024, LangCountry);
        var b = ScanAsync(http, "https://ipv6.google.com/?hl=en", 16 * 1024, LangCountry);
        await Task.WhenAll(a, b);
        return (a.Result, b.Result);
    }

    // Страна для Gemini по ТЕКУЩЕМУ пути (с учётом режима).
    public static async Task<string?> GeminiNowAsync(HttpClient http) =>
        await ScanAsync(http, "https://gemini.google.com/app?hl=en", 600 * 1024, GeminiCountry)
        ?? await ScanAsync(http, "https://www.google.com/?hl=en", 16 * 1024, LangCountry);
}
