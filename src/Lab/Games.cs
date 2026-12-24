using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using DualSense;

namespace Lab;

/// <summary>
/// Плагин игры: файл games/*.json с готовыми настройками. Только данные, без кода.
/// Нажатия клавиш и выключение безопасного режима в формате не предусмотрены: это решает только сам пользователь.
/// </summary>
public sealed record GamePlugin
{
    public sealed record Effect(string Id, string? Side = null, Dictionary<string, float>? Values = null);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(null, allowIntegerValues: false) },
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, // опечатка в поле не должна пройти молча
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <summary>Имя файла без .json.</summary>
    [JsonIgnore] public string Id { get; init; } = "";
    /// <summary>Файл пользователя, а не встроенный в программу.</summary>
    [JsonIgnore] public bool Custom { get; init; }
    public required string Name { get; init; }
    public required string Process { get; init; }
    public string? AntiCheat { get; init; }
    public string? Notes { get; init; }
    public PadType Pad { get; init; } = PadType.Xbox360;
    public List<Effect> Effects { get; init; } = [];
    /// <summary>Что кнопка делает в игре. Чего здесь нет, то в панели показано свободным.</summary>
    public Dictionary<string, string> Controls { get; init; } = [];

    /// <summary>Звуки игры: только числовые отпечатки, самих записей в плагине нет.</summary>
    public List<SoundEvent> Sounds { get; init; } = [];

    /// <summary>Читает и проверяет плагин. Если файл с ошибкой, бросает FormatException с понятным текстом.</summary>
    public static GamePlugin Parse(string id, string json, bool custom = false)
    {
        if (!Regex.IsMatch(id, "^[a-z0-9]+(-[a-z0-9]+)*$")) throw new FormatException("в имени файла можно только a-z, 0-9 и дефис");
        GamePlugin g;
        try { g = JsonSerializer.Deserialize<GamePlugin>(json, Json) ?? throw new FormatException("файл пустой"); }
        catch (JsonException e) { throw new FormatException("ошибка в JSON: " + e.Message); }

        if (string.IsNullOrWhiteSpace(g.Name) || g.Name.Length > 60) throw new FormatException("name: нужно название до 60 символов");
        if (string.IsNullOrWhiteSpace(g.Process) || g.Process.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            throw new FormatException("process: нужно имя процесса без .exe");
        if (g.Effects is null || g.Controls is null || g.Sounds is null) throw new FormatException("effects, controls и sounds не могут быть null");
        foreach (var e in g.Effects)
        {
            if (e?.Id is null || Catalog.Find(e.Id) is not { } def) throw new FormatException($"effects: нет эффекта «{e?.Id}»");
            if (e.Side is not (null or "L2" or "R2" or "both")) throw new FormatException($"{e.Id}: side может быть L2, R2 или both");
            foreach (var (key, v) in e.Values ?? [])
                if (def.Params.FirstOrDefault(p => p.Key == key) is not { } p) throw new FormatException($"{e.Id}: нет настройки «{key}»");
                else if (v < p.Min || v > p.Max) throw new FormatException(FormattableString.Invariant($"{e.Id}: {key} должно быть от {p.Min} до {p.Max}"));
        }
        foreach (var (id2, label) in g.Controls)
            if (!Mapper.IsControl(id2)) throw new FormatException($"controls: нет кнопки «{id2}»");
            else if (string.IsNullOrWhiteSpace(label) || label.Length > 60) throw new FormatException($"controls: {id2}: нужна подпись до 60 символов");
        foreach (var s in g.Sounds)
            if (string.IsNullOrWhiteSpace(s?.Name) || s.Name.Length > 60) throw new FormatException("sounds: нужно название до 60 символов");
            else if (s.Samples is not { Count: > 0 and <= SoundEventRules.MaxSamples } || !s.Samples.All(SoundMatcher.IsValid)) throw new FormatException($"sounds: {s.Name}: отпечаток не читается");
            else if (s.Button is null || s.Button != "" && !SoundEventRules.Buttons.Contains(s.Button)) throw new FormatException($"sounds: {s.Name}: нет кнопки «{s.Button}»");
            else if (s.Strength is < 0 or > 1) throw new FormatException($"sounds: {s.Name}: strength должно быть от 0 до 1");
        if (g.Sounds.DistinctBy(s => s.Name.ToLowerInvariant()).Count() != g.Sounds.Count) throw new FormatException("sounds: названия повторяются");
        return g with { Id = id, Custom = custom };
    }

    public Profile ToProfile() => new(Id, Name, Process, Pad,
        Effects.Select(e => new EffectState(e.Id, e.Side ?? Catalog.Find(e.Id)!.DefaultSide, new(e.Values ?? []))).ToList())
    {
        Controls = Controls.ToDictionary(c => c.Key, c => new Control(c.Value)),
        Sounds = Sounds,
    };
}

/// <summary>Все найденные плагины: встроенные в exe и из папки пользователя. При одинаковом имени файла главнее пользовательский.</summary>
public sealed class GameLibrary
{
    private const string Prefix = "games/";

    public List<GamePlugin> Items { get; } = [];
    public List<string> Errors { get; } = [];
    public string Folder { get; }

    public GameLibrary(string folder)
    {
        Folder = folder;
        var assembly = typeof(GameLibrary).Assembly;
        foreach (var name in assembly.GetManifestResourceNames().Where(n => n.StartsWith(Prefix)).Order())
        {
            using var reader = new StreamReader(assembly.GetManifestResourceStream(name)!);
            Items.Add(GamePlugin.Parse(Path.GetFileNameWithoutExtension(name[Prefix.Length..]), reader.ReadToEnd()));
        }
        try
        {
            if (Directory.Exists(folder)) foreach (var file in Directory.GetFiles(folder, "*.json").Order()) Add(file);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Fail(folder, e); }
    }

    private void Add(string file)
    {
        try
        {
            var game = GamePlugin.Parse(Path.GetFileNameWithoutExtension(file), File.ReadAllText(file), custom: true);
            if (Items.Find(g => g.Id != game.Id && g.Process.Equals(game.Process, StringComparison.OrdinalIgnoreCase)) is { } same)
                throw new FormatException($"эта игра уже есть в плагине {same.Id}");
            int old = Items.FindIndex(g => g.Id == game.Id);
            if (old >= 0) Items[old] = game; else Items.Add(game);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException) { Fail(file, e); }
    }

    private void Fail(string path, Exception e) => Errors.Add($"{Path.GetFileName(path)}: {e.Message}");
}
