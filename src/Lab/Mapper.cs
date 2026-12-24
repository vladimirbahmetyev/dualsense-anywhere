using System.Diagnostics;
using System.Runtime.InteropServices;
using DualSense;

namespace Lab;

/// <summary>Кнопка или жест в профиле: что это делает в игре и на что переназначено (пусто = как есть).</summary>
public sealed record Control(string Label = "", string Target = "");

/// <summary>
/// Переназначает кнопки и жесты перед отправкой в виртуальный геймпад.
/// Цель это "Pad.Cross" (кнопка геймпада), "Media.Mute" (команда Windows) или "Key.E" (клавиша). Одно нажатие = одно нажатие, без макросов.
/// </summary>
/// <param name="media">Куда уходят команды мультимедиа, для тестов.</param>
public sealed class Mapper(Action<string>? media = null) : IDisposable
{
    private static readonly PadButtons[] Buttons =
    [
        PadButtons.Up, PadButtons.Down, PadButtons.Left, PadButtons.Right, PadButtons.Square, PadButtons.Cross,
        PadButtons.Circle, PadButtons.Triangle, PadButtons.L1, PadButtons.R1, PadButtons.Create, PadButtons.Options,
        PadButtons.L3, PadButtons.R3, PadButtons.PS, PadButtons.Mic,
    ];
    private static readonly string[] Gestures = ["TouchLeft", "TouchRight", "SwipeUp", "SwipeDown", "SwipeLeft", "SwipeRight", "Shake"];

    public static readonly string[] PadTargets =
        [.. Buttons.Where(b => b != PadButtons.Mic).Select(b => "Pad." + b), "Pad.L2", "Pad.R2", "Pad.Touchpad"];

    private static readonly Dictionary<string, ushort> Keys = MakeKeys();
    public static IEnumerable<string> KeyTargets => Keys.Keys.Select(k => "Key." + k);

    public static IEnumerable<string> MediaTargets => MediaCommands.Names.Select(n => "Media." + n);

    public static bool IsKey(string target) => target.StartsWith("Key.");
    public static bool IsControl(string id) => Gestures.Contains(id) || Buttons.Any(b => b.ToString() == id) || id is "L2" or "R2";
    /// <summary>L2 и R2 можно подписать, но не переназначить: их ход нужен эффектам курков.</summary>
    public static bool CanMap(string id, string target) =>
        target == "" || id is not ("L2" or "R2") && (PadTargets.Contains(target) || MediaTargets.Contains(target) || KeyTargets.Contains(target));

    private readonly object _lock = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly Dictionary<string, double> _pulse = [];    // жест → до какого момента он «нажат»
    private readonly Dictionary<string, double> _shown = [];    // жест → до какого момента подсвечен в панели
    private readonly Action<string> _media = media ?? MediaCommands.Send;
    private readonly Dictionary<string, double> _held = [];     // кнопка с командой мультимедиа → когда повторить
    private readonly HashSet<ushort> _down = [], _ignored = [];
    private Dictionary<string, string> _map = [];
    private string _process = "";
    private string? _click;
    private bool _touching, _swiped;
    private float _startX, _startY;
    private double _startTime, _lastSwing, _lastShake = -10;
    private int _swings, _swingSign;

    /// <summary>Что нажато прямо сейчас, вместе с жестами.</summary>
    public string[] Active { get; private set; } = [];

    /// <summary>keys = false запрещает нажимать клавиши (безопасный режим), кнопки остаются как есть.
    /// process ограничивает клавиши: они нажимаются, только когда окно игры на переднем плане.</summary>
    public void Configure(IReadOnlyDictionary<string, Control> controls, string process, bool keys)
    {
        lock (_lock)
        {
            SetKeys([]);
            _pulse.Clear();
            _held.Clear();
            _map = controls.Where(c => c.Value.Target != "" && (keys || !IsKey(c.Value.Target))).ToDictionary(c => c.Key, c => c.Value.Target);
            _process = process;
        }
    }

    public InputState Process(InputState i) { lock (_lock) return Process(i, _clock.Elapsed.TotalSeconds); }

    /// <summary>Геймпад отключился: отпускаем всё.</summary>
    public InputState Release()
    {
        lock (_lock)
        {
            SetKeys([]);
            _pulse.Clear();
            _held.Clear();
            _click = null;
            _touching = false;
            Active = [];
            return new InputState();
        }
    }

    public InputState Process(InputState i, double now)
    {
        var active = new HashSet<string>();
        foreach (var b in Buttons) if (i.Buttons.HasFlag(b)) active.Add(b.ToString());

        // Половина тачпада выбирается в момент нажатия и держится до отпускания.
        if (i.Buttons.HasFlag(PadButtons.Touchpad)) active.Add(_click ??= i.Touching && i.TouchX >= 0.5f ? "TouchRight" : "TouchLeft");
        else _click = null;

        if (Swipe(i, now) is { } swipe) Fire(swipe, now);
        if (Shake(i, now)) Fire("Shake", now);
        foreach (var (g, until) in _pulse) if (now < until) active.Add(g);

        var shown = new HashSet<string>(active);
        foreach (var (g, until) in _shown) if (now < until) shown.Add(g);
        if (i.L2 > 0.1f) shown.Add("L2");
        if (i.R2 > 0.1f) shown.Add("R2");
        Active = [.. shown];

        if (_map.Count == 0) return i;
        var buttons = i.Buttons;
        float l2 = i.L2, r2 = i.R2;
        // Сначала убираем переназначенные кнопки, потом добавляем цели, чтобы можно было поменять две кнопки местами.
        foreach (var source in _map.Keys)
            if (Enum.TryParse<PadButtons>(source, out var bit)) buttons &= ~bit;
        if (_click != null && _map.ContainsKey(_click)) buttons &= ~PadButtons.Touchpad;
        var keys = new HashSet<ushort>();
        foreach (var (source, target) in _map)
        {
            if (!active.Contains(source)) { _held.Remove(source); continue; }
            if (target.StartsWith("Media.")) Media(source, target[6..], now);
            else if (IsKey(target)) { if (Keys.TryGetValue(target[4..], out var vk)) keys.Add(vk); }
            else if (Enum.TryParse<PadButtons>(target[4..], out var bit))
            {
                buttons |= bit;
                if (bit == PadButtons.L2) l2 = 1;
                if (bit == PadButtons.R2) r2 = 1;
            }
        }
        SetKeys(keys);
        return i with { Buttons = buttons, L2 = l2, R2 = r2 };
    }

    private void Media(string source, string command, double now)
    {
        bool first = !_held.TryGetValue(source, out double next);
        if (!first && (now < next || !MediaCommands.Repeats(command))) return;
        _held[source] = now + (first ? 0.4 : 0.1);
        _media(command);
        // Один шаг Windows это 2%: от короткого жеста его почти не слышно.
        if (first && MediaCommands.Repeats(command)) _media(command);
    }

    private void Fire(string gesture, double now)
    {
        _pulse[gesture] = now + 0.12; // жест превращается в короткое нажатие
        _shown[gesture] = now + 0.6;
    }

    private string? Swipe(InputState i, double now)
    {
        if (!i.Touching) { _touching = false; return null; }
        if (!_touching)
        {
            (_touching, _swiped, _startX, _startY, _startTime) = (true, false, i.TouchX, i.TouchY, now);
            return null;
        }
        if (_swiped || _click != null || now - _startTime > 0.4) return null;
        float dx = i.TouchX - _startX, dy = i.TouchY - _startY;
        // Тачпад почти вдвое шире, чем выше, поэтому пороги в долях разные.
        if (Math.Abs(dx) < 0.22f && Math.Abs(dy) < 0.35f) return null;
        _swiped = true;
        return Math.Abs(dx) * 1.78f > Math.Abs(dy) ? dx > 0 ? "SwipeRight" : "SwipeLeft" : dy > 0 ? "SwipeDown" : "SwipeUp";
    }

    /// <summary>Встряхивание: четыре резких рывка влево-вправо подряд.</summary>
    private bool Shake(InputState i, double now)
    {
        if (now - _lastSwing > 0.35) (_swings, _swingSign) = (0, 0);
        if (Math.Abs(i.AccelX) < 1.8f || Math.Sign(i.AccelX) == _swingSign) return false;
        _swingSign = Math.Sign(i.AccelX);
        _lastSwing = now;
        if (++_swings < 4 || now - _lastShake < 1) return false;
        _swings = 0;
        _lastShake = now;
        return true;
    }

    private void SetKeys(HashSet<ushort> wanted)
    {
        foreach (var vk in _down.Where(k => !wanted.Contains(k)).ToArray()) { Send(vk, false); _down.Remove(vk); }
        _ignored.IntersectWith(wanted);
        foreach (var vk in wanted)
        {
            if (_down.Contains(vk) || _ignored.Contains(vk)) continue;
            if (GameInFront()) { Send(vk, true); _down.Add(vk); }
            else _ignored.Add(vk);
        }
    }

    private bool GameInFront()
    {
        if (_process == "") return true;
        GetWindowThreadProcessId(GetForegroundWindow(), out uint pid);
        try
        {
            using var p = System.Diagnostics.Process.GetProcessById((int)pid);
            return p.ProcessName.Equals(_process, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException) { return false; }
    }

    private static Dictionary<string, ushort> MakeKeys()
    {
        var k = new Dictionary<string, ushort>();
        for (char c = 'A'; c <= 'Z'; c++) k[c.ToString()] = c;
        for (char c = '0'; c <= '9'; c++) k[c.ToString()] = c;
        for (int f = 1; f <= 12; f++) k["F" + f] = (ushort)(0x6F + f);
        (string, ushort)[] rest = [("Space", 0x20), ("Tab", 0x09), ("Enter", 0x0D), ("Esc", 0x1B), ("Backspace", 0x08),
            ("Shift", 0xA0), ("Ctrl", 0xA2), ("Alt", 0xA4), ("ArrowUp", 0x26), ("ArrowDown", 0x28), ("ArrowLeft", 0x25), ("ArrowRight", 0x27)];
        foreach (var (name, vk) in rest) k[name] = vk;
        return k;
    }

    private static void Send(ushort vk, bool down)
    {
        uint flags = 0x8 /* скан-код: его читают игры */ | (down ? 0u : 0x2) | (vk is >= 0x25 and <= 0x28 ? 0x1u : 0);
        var input = new Input { Type = 1, Scan = (ushort)MapVirtualKey(vk, 0), Flags = flags };
        SendInput(1, [input], Marshal.SizeOf<Input>());
    }

    public void Dispose() => Release();

    // INPUT с вариантом KEYBDINPUT, раскладка для x64.
    [StructLayout(LayoutKind.Explicit, Size = 40)]
    private struct Input
    {
        [FieldOffset(0)] public uint Type;
        [FieldOffset(8)] public ushort Vk;
        [FieldOffset(10)] public ushort Scan;
        [FieldOffset(12)] public uint Flags;
    }
    [DllImport("user32.dll")] private static extern uint SendInput(uint count, Input[] inputs, int size);
    [DllImport("user32.dll")] private static extern uint MapVirtualKey(uint code, uint type);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);
}
