using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace Lab;

/// <summary>
/// Панель для телефона в домашней сети. По умолчанию выключена. Это отдельный сервер на адресе домашней сети:
/// он пускает только по секретной ссылке и только устройства из той же подсети.
/// </summary>
public sealed class PhoneAccess : IDisposable
{
    public const int Port = 5179;
    private const string Cookie = "dualsense-lab";

    private readonly object _lock = new();
    private readonly ProfileManager _profiles;
    private readonly Func<string, WebApplication> _build;
    private readonly Func<IPAddress?> _address;
    private readonly Func<string?> _allow;
    private readonly int _port;
    private readonly System.Threading.Timer _timer;
    private WebApplication? _app;
    private IPAddress? _bound;
    private string _error = "";
    private bool _disposed;

    /// <param name="build">Собирает панель для телефона по адресу.</param>
    /// <param name="address">Адрес компьютера в домашней сети.</param>
    /// <param name="allow">Открывает порт в брандмауэре, возвращает ошибку или null.</param>
    public PhoneAccess(ProfileManager profiles, Func<string, WebApplication> build, Func<IPAddress?>? address = null, Func<string?>? allow = null, int port = Port)
    {
        (_profiles, _build, _address, _allow, _port) = (profiles, build, address ?? HomeAddress, allow ?? Firewall.Allow, port);
        // Роутер может выдать другой адрес, а сеть появиться позже программы.
        _timer = new(_ => Refresh(), null, 0, 5000);
    }

    public object Info()
    {
        lock (_lock)
        {
            var url = _app != null && _profiles.PhoneKey is { } key ? $"http://{_bound}:{_port}/?key={key}" : null;
            return new { remote = false, on = _profiles.PhoneKey != null, url, qr = url is null ? null : QrCode.SvgPath(url), size = QrCode.Size, error = _error };
        }
    }

    /// <summary>Каждое включение создаёт новую ссылку, поэтому выключить и включить значит отвязать все телефоны.</summary>
    public string? Set(bool on)
    {
        if (on == (_profiles.PhoneKey != null)) return null;
        if (on && _allow() is { } refused) return refused; // ждёт ответа человека, поэтому без блокировки
        var key = on ? Convert.ToBase64String(RandomNumberGenerator.GetBytes(16)).TrimEnd('=').Replace('+', '-').Replace('/', '_') : null;
        var error = _profiles.SetPhoneKey(key);
        Refresh();
        return error;
    }

    public void Refresh()
    {
        lock (_lock)
        {
            if (_disposed) return;
            var wanted = _profiles.PhoneKey is null ? null : _address();
            _error = _profiles.PhoneKey != null && wanted is null ? "Компьютер не подключён к домашней сети" : "";
            if (_app != null && Equals(wanted, _bound)) return;
            Stop();
            if (wanted is null) return;
            var app = _build($"http://{wanted}:{_port}");
            try
            {
                app.StartAsync().GetAwaiter().GetResult();
                (_app, _bound) = (app, wanted);
            }
            catch (Exception e) when (e is IOException or SocketException)
            {
                _error = $"Не удалось открыть порт {_port}: {e.Message}";
                app.DisposeAsync().AsTask().Wait(2000);
            }
        }
    }

    private void Stop()
    {
        if (_app is null) return;
        var app = _app;
        (_app, _bound) = (null, null);
        Task.Run(async () => { await app.StopAsync(); await app.DisposeAsync(); }).Wait(3000);
    }

    /// <summary>Проверка каждого запроса с телефона.</summary>
    public static async Task Guard(HttpContext http, Func<Task> next, string? key, IPAddress host)
    {
        http.Response.Headers.CacheControl = "no-store";
        http.Response.Headers["Referrer-Policy"] = "no-referrer"; // ссылка содержит ключ
        if (http.Connection.RemoteIpAddress is not { } peer || !SameNetwork(peer, host)) { http.Response.StatusCode = 403; return; }
        if (http.Request.Path == "/" && Matches(http.Request.Query["key"], key))
        {
            http.Response.Cookies.Append(Cookie, key!, new CookieOptions { HttpOnly = true, SameSite = SameSiteMode.Lax, MaxAge = TimeSpan.FromDays(365) });
            http.Response.Redirect("/"); // ключ не остаётся в адресной строке
            return;
        }
        if (Matches(http.Request.Cookies[Cookie], key)) { await next(); return; }
        http.Response.StatusCode = 401;
        http.Response.ContentType = "text/html; charset=utf-8";
        await http.Response.WriteAsync("<!DOCTYPE html><html lang=\"ru\"><meta name=\"viewport\" content=\"width=device-width\"><title>DualSense Lab</title>"
            + "<body style=\"font:17px/1.5 system-ui;margin:32px 20px\">Открой панель на компьютере, раздел «Телефон», и наведи камеру на QR-код. Старая ссылка больше не действует.");
    }

    private static bool Matches(string? given, string? key) => !string.IsNullOrEmpty(given) && !string.IsNullOrEmpty(key)
        && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(given), Encoding.UTF8.GetBytes(key));

    private static bool SameNetwork(IPAddress peer, IPAddress host)
    {
        if (peer.IsIPv4MappedToIPv6) peer = peer.MapToIPv4();
        var own = NetworkInterface.GetAllNetworkInterfaces().SelectMany(n => n.GetIPProperties().UnicastAddresses).FirstOrDefault(a => a.Address.Equals(host));
        return own != null && SameNetwork(peer, host, own.PrefixLength);
    }

    public static bool SameNetwork(IPAddress a, IPAddress b, int prefix)
    {
        byte[] x = a.GetAddressBytes(), y = b.GetAddressBytes();
        if (x.Length != y.Length) return false;
        for (int i = 0; i < prefix; i++) if (((x[i / 8] ^ y[i / 8]) >> (7 - i % 8) & 1) != 0) return false;
        return true;
    }

    /// <summary>Адреса домашних сетей: 10.x, 172.16-31.x, 192.168.x. Hamachi и интернет сюда не попадают.</summary>
    public static bool IsPrivate(IPAddress a) => a.AddressFamily == AddressFamily.InterNetwork && a.GetAddressBytes() is var b
        && (b[0] == 10 || b[0] == 172 && b[1] is >= 16 and < 32 || b[0] == 192 && b[1] == 168);

    /// <summary>Адрес на проводе или Wi-Fi с выходом на роутер. Виртуальные сети и VPN пропускаем.</summary>
    private static IPAddress? HomeAddress()
    {
        string[] skip = ["virtual", "vpn", "hyper-v", "tap-", "wireguard", "wintun", "tunnel"];
        return NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.NetworkInterfaceType is NetworkInterfaceType.Ethernet or NetworkInterfaceType.GigabitEthernet or NetworkInterfaceType.Wireless80211)
            .Where(n => n.OperationalStatus == OperationalStatus.Up && !skip.Any(s => n.Description.Contains(s, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(n => n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 ? 1 : 0)
            .Select(n => n.GetIPProperties())
            .Where(p => p.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any)))
            .SelectMany(p => p.UnicastAddresses).Select(a => a.Address).FirstOrDefault(IsPrivate);
    }

    public void Dispose()
    {
        _timer.Dispose();
        lock (_lock) { _disposed = true; Stop(); }
    }
}
