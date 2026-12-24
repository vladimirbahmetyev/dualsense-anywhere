using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Lab;

namespace Tests;

public class PhoneTests
{
    [Fact]
    public void Error_correction_matches_a_published_example() =>
        // HELLO WORLD, версия 1-M: известный пример из описаний стандарта.
        Assert.Equal(new byte[] { 196, 35, 39, 119, 235, 215, 231, 226, 93, 23 },
            QrCode.ErrorCorrection([32, 91, 11, 120, 209, 114, 220, 77, 67, 64, 236, 17, 236, 17, 236, 17], 10));

    [Fact]
    public void Longest_link_fits_the_qr_code() =>
        Assert.True($"http://255.255.255.255:{PhoneAccess.Port}/?key={new string('x', 22)}".Length <= QrCode.MaxBytes);

    [Theory]
    [InlineData("192.168.1.7", "192.168.1.200", 24, true)]
    [InlineData("192.168.2.7", "192.168.1.200", 24, false)]
    [InlineData("192.168.0.7", "192.168.1.200", 23, true)]
    [InlineData("8.8.8.8", "192.168.1.200", 24, false)]
    public void Only_the_same_network_gets_in(string peer, string host, int prefix, bool expected) =>
        Assert.Equal(expected, PhoneAccess.SameNetwork(IPAddress.Parse(peer), IPAddress.Parse(host), prefix));

    [Theory]
    [InlineData("192.168.1.2", true)]
    [InlineData("172.20.0.1", true)]
    [InlineData("172.32.0.1", false)]
    [InlineData("25.4.4.4", false)] // Hamachi
    public void Only_home_addresses_are_used(string address, bool expected) => Assert.Equal(expected, PhoneAccess.IsPrivate(IPAddress.Parse(address)));

    [Fact]
    public async Task Phone_needs_the_link_and_cannot_manage_the_computer()
    {
        var probe = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0); // свободный порт
        probe.Start();
        int port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        var folder = Directory.CreateTempSubdirectory().FullName;
        using var engine = new Engine(connect: false);
        using var profiles = new ProfileManager(engine, folder);
        var library = new RecordingLibrary(profiles);
        string? refuse = "нет";
        using var phone = new PhoneAccess(profiles, url => WebPanel.Build(engine, profiles, library, url, remote: true), () => IPAddress.Loopback, () => refuse, port: port);
        using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { BaseAddress = new($"http://127.0.0.1:{port}") };

        Assert.Equal("нет", phone.Set(true)); // отказ в разрешении ничего не включает
        Assert.Null(profiles.PhoneKey);
        refuse = null;
        Assert.Null(phone.Set(true));
        var key = profiles.PhoneKey!;
        Assert.Contains(key, JsonSerializer.Serialize(phone.Info()));

        Assert.Equal(HttpStatusCode.Unauthorized, (await http.GetAsync("/")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await http.GetAsync("/?key=wrong")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await http.PostAsJsonAsync("/api/stop", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await http.GetAsync("/?key=" + key)).StatusCode); // печенька сохраняется в клиенте
        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync("/")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await http.PostAsJsonAsync("/api/stop", new { })).StatusCode);
        var info = await http.GetStringAsync("/api/phone");
        Assert.Equal("{\"remote\":true}", info); // ключ телефону не отдаём
        foreach (var path in new[] { "/api/phone", "/api/games/folder", "/api/sound/open" })
            Assert.False((await http.PostAsync(path, new StringContent("{\"on\":false}", Encoding.UTF8, "application/json"))).IsSuccessStatusCode);
        using var foreign = new HttpRequestMessage(HttpMethod.Get, "/") { Headers = { Host = "evil.example" } };
        Assert.Equal(HttpStatusCode.BadRequest, (await http.SendAsync(foreign)).StatusCode);

        Assert.Null(phone.Set(false));
        await Assert.ThrowsAsync<HttpRequestException>(() => http.GetAsync("/"));
        Assert.Null(phone.Set(true)); // новая ссылка, старая больше не подходит
        Assert.NotEqual(key, profiles.PhoneKey);
        Assert.Equal(HttpStatusCode.Unauthorized, (await http.GetAsync("/")).StatusCode);
    }
}
