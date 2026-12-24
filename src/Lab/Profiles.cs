using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using DualSense;

namespace Lab;

public sealed record EffectState(string Id, string Side, Dictionary<string, float> Values);

/// <summary>Набор эффектов и геймпад под одну игру. Process это имя процесса без .exe, пусто = без привязки.</summary>
public sealed record Profile(string Id, string Name, string Process, PadType Pad, List<EffectState> Effects)
{
    /// <summary>
    /// Безопасный режим: программа только изображает геймпад. Всё, что может насторожить античит, запрещено:
    /// нажатия клавиш, а в будущем и чтение памяти игры. Новые рискованные функции проверяют этот флаг.
    /// </summary>
    public bool Safe { get; init; } = true;

    /// <summary>Подписи и переназначения по имени кнопки или жеста. Чего здесь нет, то в игре не используется.</summary>
    public Dictionary<string, Control> Controls { get; init; } = [];

    /// <summary>Выученные звуки игры.</summary>
    public List<SoundEvent> Sounds { get; init; } = [];
}

/// <summary>То, что программа помнит между запусками.</summary>
public sealed record Settings
{
    public PadType Pad { get; init; } = PadType.Xbox360;
    public bool AutoSwitch { get; init; } = true;
    /// <summary>Свои профили и изменённые копии плагинов (у копии тот же Id). Нетронутые плагины сюда не попадают.</summary>
    public List<Profile> Profiles { get; init; } = [];
    /// <summary>Выключенные плагины игр.</summary>
    public List<string> GamesOff { get; init; } = [];
    /// <summary>Ключ из ссылки для телефона. null = доступ с телефона выключен.</summary>
    public string? PhoneKey { get; init; }
}

/// <summary>Хранит профили, включает их вручную и сам, когда появляется процесс игры.</summary>
public sealed class ProfileManager : IDisposable
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };

    private readonly object _lock = new();
    private readonly Engine _engine;
    private readonly string _file;
    public string DataFolder { get; }
    private readonly Timer _timer;
    private readonly GameLibrary _games;
    private Settings _settings;
    private string? _active, _game;

    /// <summary>Растёт при каждом изменении списка, чтобы панель знала, когда его перечитать.</summary>
    public int Revision { get; private set; }

    public ProfileManager(Engine engine, string? folder = null)
    {
        _engine = engine;
        folder ??= AppInfo.DataFolder;
        DataFolder = folder;
        _file = Path.Combine(folder, "settings.json");
        _games = new GameLibrary(Path.Combine(folder, "games"));
        foreach (var error in _games.Errors) Log.Write("Плагин не загружен. " + error);
        _settings = Load();
        _engine.Pad.Select(_settings.Pad);
        _timer = new Timer(_ => Watch(), null, 1000, 2000);
    }

    public string? ActiveId => _active;
    public string? ActiveName { get { lock (_lock) return Find(_active)?.Name; } }
    public Profile[] Items { get { lock (_lock) return [.. All()]; } }

    public string? PhoneKey => _settings.PhoneKey;
    public string? SetPhoneKey(string? key) { lock (_lock) return Store(_settings with { PhoneKey = key }); }

    public string GamesFolder => _games.Folder;

    public object List()
    {
        lock (_lock) return new
        {
            auto = _settings.AutoSwitch,
            profiles = All().ToArray(),
            games = _games.Items.Select(g => new
            {
                g.Id, g.Name, g.Process, g.AntiCheat, g.Notes, g.Custom,
                on = !_settings.GamesOff.Contains(g.Id), changed = _settings.Profiles.Exists(p => p.Id == g.Id),
            }).ToArray(),
            gameErrors = _games.Errors,
        };
    }

    /// <summary>Сначала включённые плагины (с правками пользователя, если они есть), потом свои профили.</summary>
    private IEnumerable<Profile> All() =>
        _games.Items.Where(g => !_settings.GamesOff.Contains(g.Id)).Select(g => _settings.Profiles.Find(p => p.Id == g.Id) ?? g.ToProfile())
            .Concat(_settings.Profiles.Where(p => !IsGame(p.Id)));

    private bool IsGame(string id) => _games.Items.Exists(g => g.Id == id);

    /// <summary>Выключенный плагин не виден в профилях и не включается с игрой. Правки в нём сохраняются.</summary>
    public string? SetGame(string id, bool on)
    {
        lock (_lock)
        {
            if (!IsGame(id)) return "Нет такого плагина";
            if (on && _games.Items.Find(g => g.Id == id) is { } game)
            {
                var process = (_settings.Profiles.Find(p => p.Id == id) ?? game.ToProfile()).Process;
                if (Taken(id, process) is { } error) return error;
            }
            var off = _settings.GamesOff.Where(x => x != id).ToList();
            if (!on) off.Add(id);
            return Forget(id, _settings with { GamesOff = off }, still: on);
        }
    }

    /// <summary>Выбрасывает правки пользователя и возвращает настройки плагина.</summary>
    public string? ResetGame(string id)
    {
        lock (_lock)
        {
            if (_games.Items.Find(g => g.Id == id) is not { } game) return "Нет такого плагина";
            if (Taken(id, game.Process) is { } taken) return taken;
            var error = Store(_settings with { Profiles = _settings.Profiles.Where(p => p.Id != id).ToList() });
            return error ?? (_active == id ? Activate(id) : null);
        }
    }

    private string? Taken(string id, string process) =>
        process != "" && All().FirstOrDefault(p => p.Id != id && Same(p.Process, process)) is { } p ? $"Эта игра уже привязана к профилю «{p.Name}»" : null;

    /// <summary>Сохраняет настройки, а если включённый профиль из них пропал, отпускает его. Эффекты остаются, их можно сохранить в другой профиль.</summary>
    private string? Forget(string id, Settings next, bool still = false)
    {
        var error = Store(next);
        if (error is null && !still && _active == id) { _active = null; Remap(); }
        return error;
    }

    public object State()
    {
        lock (_lock)
        {
            var active = Find(_active);
            return new { active = _active, game = _game, rev = Revision, dirty = active != null && !Matches(active) };
        }
    }

    public string? Activate(string? id)
    {
        lock (_lock)
        {
            if (id is null) { _active = null; _engine.Stop(); Remap(); return null; }
            if (Find(id) is not { } p) return "Нет такого профиля";
            _engine.Apply(p.Effects);
            _active = id;
            Remap();
            return _engine.Pad.Select(p.Pad) ? null : _engine.Pad.Status;
        }
    }

    /// <summary>Новый профиль из того, что включено сейчас.</summary>
    public string? Create(string? name)
    {
        lock (_lock)
        {
            if (Clean(name) is not { } n) return "Введи название профиля";
            var p = new Profile(Guid.NewGuid().ToString("N")[..8], n, "", _engine.Pad.Type, _engine.Snapshot());
            if (Store(_settings with { Profiles = [.. _settings.Profiles, p] }) is { } error) return error;
            _active = p.Id;
            Remap();
            return null;
        }
    }

    /// <summary>Записывает в профиль то, что включено сейчас.</summary>
    public string? Save(string id) => Replace(id, p => p with { Pad = _engine.Pad.Type, Effects = _engine.Snapshot() });

    public string? Edit(string id, string? name, string? process)
    {
        if (Clean(name) is not { } n) return "Название не может быть пустым";
        var exe = (process ?? "").Trim();
        if (exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) exe = exe[..^4];
        lock (_lock)
        {
            return Taken(id, exe) ?? Replace(id, p => p with { Name = n, Process = exe });
        }
    }

    public string? Delete(string id)
    {
        lock (_lock)
        {
            if (IsGame(id)) return "Это плагин игры: его можно выключить в разделе «Поддерживаемые игры»";
            return Forget(id, _settings with { Profiles = _settings.Profiles.Where(p => p.Id != id).ToList() });
        }
    }

    public string? SetControl(string id, string control, string? label, string? target)
    {
        label = Clean(label) ?? "";
        target ??= "";
        if (!Mapper.IsControl(control) || !Mapper.CanMap(control, target)) return "Так переназначить нельзя";
        if (Mapper.IsKey(target) && Find(id)?.Safe == true) return "Клавиши недоступны в безопасном режиме";
        return Replace(id, p =>
        {
            var next = new Dictionary<string, Control>(p.Controls);
            if (label == "" && target == "") next.Remove(control); else next[control] = new(label, target);
            return p with { Controls = next };
        });
    }

    /// <summary>Запоминает звук. Если такой уже есть, добавляет ему ещё один пример: так он узнаётся увереннее.</summary>
    public string? Learn(string id, string? name, string button, Reaction reaction, string print)
    {
        if (Clean(name) is not { } n) return "Назови звук";
        if (button != "" && !SoundEventRules.Buttons.Contains(button)) return "Нет такой кнопки";
        return Replace(id, p =>
        {
            var next = p.Sounds.ToList();
            int at = next.FindIndex(s => Same(s.Name, n));
            if (at < 0) next.Add(new(n, [print], button, reaction));
            else next[at] = next[at] with { Samples = [.. next[at].Samples.TakeLast(SoundEventRules.MaxSamples - 1), print] };
            return p with { Sounds = next };
        });
    }

    public string? EditSound(string id, string name, string button, Reaction reaction, float strength) =>
        button != "" && !SoundEventRules.Buttons.Contains(button) || !float.IsFinite(strength) ? "Так настроить нельзя"
        : Replace(id, p => p with { Sounds = p.Sounds.Select(s => s.Name == name ? s with { Button = button, Reaction = reaction, Strength = Math.Clamp(strength, 0, 1) } : s).ToList() });

    public string? ForgetSound(string id, string name) => Replace(id, p => p with { Sounds = p.Sounds.Where(s => s.Name != name).ToList() });

    public string? SetSafe(string id, bool on) => Replace(id, p => p with { Safe = on });

    private void Remap()
    {
        var p = Find(_active);
        _engine.Sound.Configure(p?.Process ?? "", p?.Sounds ?? []);
        _engine.Mapper.Configure(p?.Controls ?? [], p?.Process ?? "", p is { Safe: false });
    }

    public string? SetAuto(bool on) { lock (_lock) return Store(_settings with { AutoSwitch = on }); }

    /// <summary>Геймпад, выбранный вручную, запоминается как обычный. Внутри профиля его хранит сам профиль.</summary>
    public string? SelectPad(PadType type)
    {
        lock (_lock)
        {
            if (!_engine.Pad.Select(type)) return _engine.Pad.Status;
            return _active is null ? Store(_settings with { Pad = type }) : null;
        }
    }

    /// <summary>Открытые окна, чтобы выбрать игру из списка.</summary>
    public static object[] Windows()
    {
        var found = new List<(string Name, string Title)>();
        foreach (var p in Process.GetProcesses())
            using (p)
                try { if (p.MainWindowTitle is { Length: > 0 } t) found.Add((p.ProcessName, t)); }
                catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        return found.DistinctBy(x => x.Name).OrderBy(x => x.Title).Select(x => (object)new { name = x.Name, title = x.Title }).ToArray();
    }

    private void Watch()
    {
        if (!Monitor.TryEnter(_lock)) return;
        try
        {
            if (!_settings.AutoSwitch) { _game = null; return; }
            var running = All().FirstOrDefault(p => p.Process != "" && IsRunning(p.Process));
            if (running?.Id == _game) return;
            var closed = _game;
            _game = running?.Id;
            if (running != null)
            {
                Log.Write($"Игра запущена, включаю профиль «{running.Name}»");
                if (Activate(running.Id) is { } error) Log.Write(error);
            }
            // Несохранённые правки не выбрасываем: профиль останется включённым.
            else if (_active == closed && Find(closed) is { } p && Matches(p)) Activate(null);
        }
        finally { Monitor.Exit(_lock); }
    }

    private static bool IsRunning(string name)
    {
        var found = Process.GetProcessesByName(name);
        foreach (var p in found) p.Dispose();
        return found.Length > 0;
    }

    private bool Matches(Profile p)
    {
        var now = _engine.Snapshot();
        return p.Pad == _engine.Pad.Type && now.Count == p.Effects.Count && p.Effects.All(e =>
            now.Find(n => n.Id == e.Id && (n.Side == e.Side || Catalog.Find(e.Id)?.Kind != Kind.Trigger)) is { } n
            // Чего нет в профиле, то осталось по умолчанию.
            && n.Values.All(v => Math.Abs(v.Value - e.Values.GetValueOrDefault(v.Key, Catalog.Find(e.Id)!.Params.First(x => x.Key == v.Key).Default)) < 0.001f));
    }

    private Profile? Find(string? id) => All().FirstOrDefault(p => p.Id == id);
    private static bool Same(string a, string b) => a.Equals(b, StringComparison.OrdinalIgnoreCase);
    private static string? Clean(string? name) => string.IsNullOrWhiteSpace(name) ? null : name.Trim()[..Math.Min(name.Trim().Length, 60)];

    private string? Replace(string id, Func<Profile, Profile> change)
    {
        lock (_lock)
        {
            if (Find(id) is not { } old) return "Нет такого профиля";
            var next = _settings.Profiles.ToList();
            int at = next.FindIndex(p => p.Id == id);
            if (at >= 0) next[at] = change(old); else next.Add(change(old)); // первая правка плагина: заводим его копию
            var error = Store(_settings with { Profiles = next });
            if (error is null && id == _active) Remap();
            return error;
        }
    }

    private Settings Load()
    {
        if (!File.Exists(_file)) return new();
        try { return JsonSerializer.Deserialize<Settings>(File.ReadAllText(_file), Json) ?? new(); }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            // Не затираем повреждённый файл: в нём могли быть профили.
            try { File.Copy(_file, _file + ".bad", true); } catch (IOException) { }
            Log.Write($"Настройки не прочитались, копия в {_file}.bad: {e.Message}");
            return new();
        }
    }

    private string? Store(Settings next)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            File.WriteAllText(_file + ".tmp", JsonSerializer.Serialize(next, Json));
            File.Move(_file + ".tmp", _file, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return "Не удалось сохранить: " + e.Message; }
        _settings = next;
        Revision++;
        return null;
    }

    public void Dispose() => _timer.Dispose();
}
