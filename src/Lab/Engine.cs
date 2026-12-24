using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using DualSense;

namespace Lab;

/// <summary>Настройка эффекта. Если задан Options, это выбор из списка (значение = номер).</summary>
/// <param name="Low">Что значит левый край ползунка.</param>
/// <param name="High">Что значит правый край.</param>
/// <param name="Eq">Диапазон частот, если это полоса эквалайзера. В панели такие ползунки стоят рядом и показывают звук игры.</param>
/// <param name="Hint">Что почувствуешь или услышишь, если название само этого не объясняет.</param>
public sealed record Param(string Key, string Label, float Min, float Max, float Default, float Step = 1, string Unit = "", string[]? Options = null,
    string Low = "", string High = "", string Hint = "",
    string Eq = "")
{
    public static Param Choice(string key, string label, int def, params string[] options) =>
        new(key, label, 0, options.Length - 1, def, 1, "", options);

    /// <summary>Доля от 0 до 1, в панели показывается в процентах. Подписи краёв обязательны: само число ничего не говорит.</summary>
    public static Param Level(string key, string label, float def, string low, string high, float min = 0, float max = 1, float step = 0.05f, string hint = "") =>
        new(key, label, min, max, def, step, Low: low, High: high, Hint: hint);
}

public enum Kind { Trigger, Rumble, Haptic, Light, Scene }

/// <summary>
/// Эффект из каталога. Start вызывается при запуске и возвращает функцию шага (около 250 раз в секунду).
/// Шаг пишет в run.F то, что должно быть на геймпаде прямо сейчас.
/// </summary>
public sealed record EffectDef(string Id, Kind Kind, string Group, string Name, string Summary, string How,
    Param[] Params, Func<Run, Action> Start)
{
    /// <summary>Для Trigger: на каком курке эффект включается по умолчанию.</summary>
    public string DefaultSide { get; init; } = "R2";
    /// <summary>Какие части геймпада занимает. Эффекты с общей частью вытесняют друг друга.</summary>
    public string[] Uses { get; init; } = [];
    /// <summary>Эффекту нужен звук игры.</summary>
    public bool Hears { get; init; }
}

/// <summary>Изменяемый кадр, который эффекты заполняют за один шаг.</summary>
public sealed class Frame
{
    public TriggerEffect L2 = TriggerEffect.Off, R2 = TriggerEffect.Off;
    public float MotorLeft, MotorRight;
    public bool Rumble;
    public Rgb Light = OutputState.DefaultLight;
    public byte PlayerLeds, MicLed;

    public void Motors(float left, float right) { Rumble = true; MotorLeft = left; MotorRight = right; }

    public OutputState ToState() => new()
    {
        L2 = L2, R2 = R2, RumbleMode = Rumble, MotorLeft = Byte(MotorLeft), MotorRight = Byte(MotorRight),
        Light = Light, PlayerLeds = PlayerLeds, MicLed = MicLed,
    };
    private static byte Byte(float v) => (byte)(Math.Clamp(v, 0, 1) * 255);
}

/// <summary>Один запущенный эффект.</summary>
public sealed class Run(EffectDef def, string side)
{
    public EffectDef Def => def;
    public string Side => side;
    public ConcurrentDictionary<string, float> Values { get; } = new(def.Params.ToDictionary(p => p.Key, p => p.Default));
    public HashSet<string> Uses = [];
    public Action Step = () => { };
    public HapticVoice? Voice;
    /// <summary>Почему эффект сработал в последний раз, для истории вибраций.</summary>
    public volatile string Why = "";
    /// <summary>Выполняется после шагов всех эффектов: короткий отклик поверх того, что уже на курках.</summary>
    public Action? Late;
    /// <summary>Звук игры. Вне программы, например в тестах, тишина.</summary>
    public SoundMonitor Sound = Silent;
    private static readonly SoundMonitor Silent = new(connect: false);
    public volatile InputState In = new();
    /// <summary>Вибрация, которую сейчас шлёт игра, 0-1.</summary>
    public volatile float GameLeft, GameRight;
    public Frame F = new();
    /// <summary>Секунды с запуска и с прошлого шага.</summary>
    public float T, Dt;
    public bool Finished;

    public float this[string key] => Values[key];
    public int Int(string key) => (int)MathF.Round(Values[key]);

    public void Set(IReadOnlyDictionary<string, float>? values)
    {
        if (values is null) return;
        foreach (var p in def.Params)
            if (values.TryGetValue(p.Key, out var v) && float.IsFinite(v)) Values[p.Key] = Math.Clamp(v, p.Min, p.Max);
    }
}

/// <summary>Собирает кадр из включённых эффектов и отправляет его геймпаду, если он изменился.</summary>
public sealed class Engine : IDisposable
{
    [DllImport("winmm.dll")] private static extern uint timeBeginPeriod(uint ms);
    [DllImport("winmm.dll")] private static extern uint timeEndPeriod(uint ms);

    private readonly object _lock = new();
    private readonly List<Run> _runs = [];
    private readonly Thread _thread;
    private volatile bool _stopping;
    private bool _force = true, _voicesChanged;

    public DualSenseDevice Device { get; }
    public HapticsPlayer Haptics { get; } = new();
    public VirtualPad Pad { get; } = new();
    public Mapper Mapper { get; } = new();
    public SoundMonitor Sound { get; }
    /// <summary>Какой эффект сейчас вибрирует и что вибрировало недавно.</summary>
    public FeltLog Felt { get; } = new();
    public OutputState Output { get; private set; } = new();

    /// <param name="connect">false = не трогать геймпад и звук, для тестов.</param>
    public Engine(bool connect = true)
    {
        Device = new(connect);
        Sound = new(connect);
        Device.InputReceived += i =>
        {
            Pad.Submit(Device.Connected ? Mapper.Process(i) : Mapper.Release());
            Sound.Input(i);
        };
        _thread = new Thread(Loop) { IsBackground = true, Name = "Effects" };
        if (connect) _thread.Start();
    }

    /// <summary>Запускает эффект. Возвращает текст ошибки или null.</summary>
    public string? Start(string id, string? side, IReadOnlyDictionary<string, float>? values)
    {
        if (Catalog.Find(id) is not { } def) return "Нет такого эффекта: " + id;
        if (def.Kind == Kind.Haptic && !Haptics.Available) return Haptics.Status;
        lock (_lock) Add(def, side, values);
        return null;
    }

    /// <summary>
    /// Заменяет всё включённое набором из профиля. Точная хаптика включается, даже если её устройства
    /// сейчас нет: она заработает, как только оно появится.
    /// </summary>
    public void Apply(IEnumerable<EffectState> effects)
    {
        lock (_lock)
        {
            _runs.Clear();
            _force = _voicesChanged = true;
            foreach (var e in effects)
                if (Catalog.Find(e.Id) is { } def) Add(def, e.Side, e.Values);
        }
    }

    public List<EffectState> Snapshot()
    {
        lock (_lock) return _runs.Select(r => new EffectState(r.Def.Id, r.Side, new(r.Values))).ToList();
    }

    private void Add(EffectDef def, string? side, IReadOnlyDictionary<string, float>? values)
    {
        side = side is "L2" or "R2" or "both" ? side : def.DefaultSide;

        var run = new Run(def, side) { Sound = Sound };
        run.Set(values);
        run.Uses = def.Kind switch
        {
            Kind.Trigger => side == "both" ? ["L2", "R2"] : [side],
            Kind.Rumble => ["motors", .. def.Uses],
            Kind.Haptic => ["haptics", .. def.Uses],
            _ => [.. def.Uses],
        };
        run.Step = def.Start(run);
        // Курки независимы: один и тот же эффект может стоять на обоих с разными настройками.
        // Если эффект занимал оба курка, а новый берёт один, на другом он остаётся.
        if (def.Kind == Kind.Trigger && side != "both") Split(side);
        _runs.RemoveAll(r => r.Def.Id == def.Id && def.Kind != Kind.Trigger || Conflict(r, run));
        _runs.Add(run);
        _force = _voicesChanged = true;
    }

    /// <summary>Делит эффект, который стоит на обоих курках, на два одинаковых и убирает тот, что на курке side.</summary>
    private void Split(string side)
    {
        if (_runs.FindIndex(r => r.Def.Kind == Kind.Trigger && r.Side == "both") is var i && i < 0) return;
        var both = _runs[i];
        var rest = new Run(both.Def, side == "L2" ? "R2" : "L2") { Sound = Sound };
        rest.Set(both.Values);
        rest.Uses = [rest.Side];
        rest.Step = rest.Def.Start(rest);
        _runs[i] = rest;
    }

    /// <summary>Точную хаптику можно накладывать, но с обычной вибрацией она несовместима: моторы одни и те же.</summary>
    private static bool Conflict(Run a, Run b) =>
        a.Uses.Any(u => u != "haptics" && b.Uses.Contains(u))
        || a.Uses.Contains("haptics") && b.Uses.Contains("motors")
        || a.Uses.Contains("motors") && b.Uses.Contains("haptics");

    /// <param name="side">Для эффекта курка: L2 или R2, если менять нужно только один. Остальным эффектам не важно.</param>
    public void Update(string id, IReadOnlyDictionary<string, float> values, string? side = null)
    {
        lock (_lock)
            foreach (var r in _runs.Where(r => r.Def.Id == id && (r.Def.Kind != Kind.Trigger || side is not ("L2" or "R2") || r.Side == side))) r.Set(values);
    }

    /// <summary>Останавливает эффект, а без id останавливает все. side убирает эффект курка только с одной стороны.</summary>
    public void Stop(string? id = null, string? side = null)
    {
        lock (_lock)
        {
            bool one = side is "L2" or "R2" && id != null && Catalog.Find(id)?.Kind == Kind.Trigger;
            if (one && _runs.Exists(r => r.Def.Id == id && r.Side == "both")) Split(side!);
            else _runs.RemoveAll(r => id is null || r.Def.Id == id && (!one || r.Side == side));
            _force = _voicesChanged = true;
        }
    }

    private void Loop()
    {
        timeBeginPeriod(1);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        double last = 0, lastSend = 0, lastAudioCheck = -10;
        int session = -1;
        while (!_stopping)
        {
            Thread.Sleep(4);
            double now = clock.Elapsed.TotalSeconds;
            float dt = (float)Math.Min(now - last, 0.1);
            last = now;

            if (now - lastAudioCheck > 2)
            {
                Haptics.Refresh();
                lastAudioCheck = now;
                lock (_lock) _voicesChanged = true; // если аудио падало, активные волны запустятся снова
            }

            Sound.Recorder?.Rumble(Pad.RumbleLeft, Pad.RumbleRight);
            var frame = new Frame();
            bool force, any;
            HapticVoice[]? voices = null;
            Felt.Tick(now);
            lock (_lock)
            {
                foreach (var r in _runs)
                {
                    r.In = Device.Input;
                    r.GameLeft = Pad.RumbleLeft / 255f;
                    r.GameRight = Pad.RumbleRight / 255f;
                    r.F = frame;
                    r.Dt = dt;
                    Watch(r, r.Step);
                    r.T += dt;
                    if (r.Voice is { Done: true }) r.Finished = true;
                }
                foreach (var r in _runs) if (r.Late != null) Watch(r, r.Late);
                if (_runs.RemoveAll(r => r.Finished) > 0) _voicesChanged = true;
                Sound.Wanted = _runs.Any(r => r.Def.Hears);
                Sound.Hooves = _runs.Any(r => r.Def.Id == "sound-hooves");
                Sound.Rains = _runs.Any(r => r.Def.Id == "sound-rain");
                if (_voicesChanged) voices = _runs.Where(r => r.Voice != null).Select(r => r.Voice!).ToArray();
                // Вибрация от игры. Точную хаптику она не перебивает: моторы одни и те же.
                if ((Pad.RumbleLeft | Pad.RumbleRight) != 0 && !(Haptics.Available && _runs.Any(r => r.Uses.Contains("haptics"))))
                {
                    frame.Motors(Math.Max(frame.MotorLeft, Pad.RumbleLeft / 255f), Math.Max(frame.MotorRight, Pad.RumbleRight / 255f));
                    Felt.Add("game", "", Math.Max(Pad.RumbleLeft, Pad.RumbleRight) / 255f);
                }
                force = _force;
                any = _runs.Count > 0;
                _force = _voicesChanged = false;
            }
            if (voices != null) Haptics.SetVoices(voices);

            var state = frame.ToState();
            // Моторы сначала останавливаем в режиме вибрации, а следующим отчётом отдаём их аудио.
            bool releasing = Output.RumbleMode && !state.RumbleMode;
            if (releasing) state = state with { RumbleMode = true, MotorLeft = 0, MotorRight = 0 };
            if (releasing && Output is { MotorLeft: 0, MotorRight: 0 }) state = state with { RumbleMode = false };

            // Раз в секунду повторяем состояние: Steam и другие программы могли его перезаписать.
            bool changed = state != Output || force || session != Device.Session || any && now - lastSend > 1;
            Output = state;
            if (changed && Device.Connected)
            {
                session = Device.Session;
                Device.Send(state);
                lastSend = now;
            }
        }
        Haptics.SetVoices([]);
        Device.Send(new OutputState { RumbleMode = true });
        Device.Send(new OutputState());
        timeEndPeriod(1);
    }

    /// <summary>Выполняет шаг эффекта и смотрит, что он сам добавил в кадр: моторы, дрожь курков, волну.</summary>
    private void Watch(Run r, Action step)
    {
        var f = r.F;
        var (left, right, l2, r2) = (f.MotorLeft, f.MotorRight, f.L2, f.R2);
        step();
        if (f.MotorLeft != left || f.MotorRight != right) Felt.Add(r.Def.Id, "", Math.Max(f.MotorLeft, f.MotorRight));
        if (!ReferenceEquals(f.L2, l2)) Felt.Add(r.Def.Id, "L2", FeltLog.Buzz(f.L2, r.In.L2));
        if (!ReferenceEquals(f.R2, r2)) Felt.Add(r.Def.Id, "R2", FeltLog.Buzz(f.R2, r.In.R2));
        if (r.Voice != null) Felt.Add(r.Def.Id, "", r.Voice.TakePeak(), r.Why);
    }

    public void Dispose()
    {
        if (_stopping) return;
        _stopping = true;
        if (_thread.IsAlive) _thread.Join(1000);
        Sound.Dispose();
        Haptics.Dispose();
        Device.Dispose();
        Mapper.Dispose();
        Pad.Dispose();
    }
}
