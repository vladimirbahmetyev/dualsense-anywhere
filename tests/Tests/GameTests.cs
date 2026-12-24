using DualSense;
using Lab;

namespace Tests;

public sealed class GameTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "dualsense-lab-" + Guid.NewGuid().ToString("N"));
    private string Games => Directory.CreateDirectory(Path.Combine(_folder, "games")).FullName;

    public void Dispose() { if (Directory.Exists(_folder)) Directory.Delete(_folder, true); }

    private const string Good = """{ "name": "Test", "process": "test-game", "effects": [{ "id": "game-hits", "values": { "punch": 0.5 } }], "controls": { "R1": "Удар" } }""";

    /// <summary>Встроенные плагины проверяются при загрузке: ошибка в любом файле games роняет этот тест.</summary>
    [Fact]
    public void Built_in_games_are_valid_and_do_not_share_a_process()
    {
        var games = new GameLibrary(Games).Items;
        Assert.Contains(games, g => g.Id == "silver-palace");
        Assert.Equal(games.Count, games.Select(g => g.Process.ToLowerInvariant()).Distinct().Count());
        Assert.All(games, g => Assert.True(g.ToProfile().Safe));
    }

    [Fact]
    public void Plugin_becomes_a_profile()
    {
        var p = GamePlugin.Parse("test", Good).ToProfile();
        Assert.Equal(("test", "Test", "test-game", PadType.Xbox360, true), (p.Id, p.Name, p.Process, p.Pad, p.Safe));
        Assert.Equal(0.5f, Assert.Single(p.Effects).Values["punch"]);
        Assert.Equal(new Control("Удар"), p.Controls["R1"]);
    }

    [Theory]
    [InlineData("test", """{ "name": "A" }""")]
    [InlineData("test", """{ "name": "A", "process": "a.exe" }""")]
    [InlineData("test", """{ "name": "A", "process": "a", "safe": false }""")]
    [InlineData("test", """{ "name": "A", "process": "a", "pad": "Wii" }""")]
    [InlineData("test", """{ "name": "A", "process": "a", "effects": null }""")]
    [InlineData("test", """{ "name": "A", "process": "a", "effects": [null] }""")]
    [InlineData("test", """{ "name": "A", "process": "a", "effects": [{ "id": "nope" }] }""")]
    [InlineData("test", """{ "name": "A", "process": "a", "effects": [{ "id": "game-hits", "values": { "nope": 1 } }] }""")]
    [InlineData("test", """{ "name": "A", "process": "a", "effects": [{ "id": "game-hits", "values": { "punch": 9 } }] }""")]
    [InlineData("test", """{ "name": "A", "process": "a", "controls": { "R9": "Удар" } }""")]
    [InlineData("test", "не json")]
    [InlineData("Bad name", Good)]
    public void Broken_plugin_is_rejected(string id, string json) => Assert.Throws<FormatException>(() => GamePlugin.Parse(id, json));

    [Fact]
    public void User_folder_adds_and_overrides_and_reports_broken_files()
    {
        int builtIn = new GameLibrary(Games).Items.Count;
        File.WriteAllText(Path.Combine(Games, "test.json"), Good);
        File.WriteAllText(Path.Combine(Games, "same-process.json"), Good);
        File.WriteAllText(Path.Combine(Games, "silver-palace.json"), Good.Replace("test-game", "other"));
        File.WriteAllText(Path.Combine(Games, "broken.json"), "{");
        var lib = new GameLibrary(Games);
        Assert.Equal(builtIn + 1, lib.Items.Count);
        Assert.Equal("other", lib.Items.Single(g => g.Id == "silver-palace").Process);
        Assert.Equal(2, lib.Errors.Count);
    }

    [Fact]
    public void Edits_of_a_plugin_can_be_reset_and_survive_a_restart()
    {
        File.WriteAllText(Path.Combine(Games, "test.json"), Good);
        // Без настоящего и виртуального геймпада: тесты можно запускать при открытой игре.
        File.WriteAllText(Path.Combine(_folder, "settings.json"), """{ "Pad": "Off", "AutoSwitch": false }""");
        using var engine = new Engine(connect: false);
        Profile? Get(ProfileManager m) => m.Items.FirstOrDefault(p => p.Id == "test");
        using (var m = new ProfileManager(engine, _folder))
        {
            Assert.Equal("Удар", Get(m)!.Controls["R1"].Label);
            Assert.Null(m.SetControl("test", "R1", "Блок", ""));
            Assert.NotNull(m.Delete("test"));
            Assert.Null(m.SetGame("test", false));
            Assert.Null(Get(m));
        }
        using (var m = new ProfileManager(engine, _folder))
        {
            Assert.Null(Get(m));
            Assert.Null(m.SetGame("test", true));
            Assert.Equal("Блок", Get(m)!.Controls["R1"].Label);
            Assert.Null(m.ResetGame("test"));
            Assert.Equal("Удар", Get(m)!.Controls["R1"].Label);
            Assert.DoesNotContain("test", File.ReadAllText(Path.Combine(_folder, "settings.json")));
        }
    }
}
