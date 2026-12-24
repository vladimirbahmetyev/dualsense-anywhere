using DualSense;

namespace Lab;

/// <summary>Одна вибрация в истории. Peak наибольшая сила 0-1, Seconds сколько длилась, Now ещё идёт, Why причина, если эффект её знает.</summary>
public sealed record FeltEvent(int Seq, string At, string Id, string Side, float Peak, double Seconds, bool Now, string Why);

/// <summary>
/// Помнит, какой эффект и когда заставлял геймпад вибрировать. Нужен, чтобы найти лишнюю вибрацию среди остальных.
/// Толчки с паузой меньше секунды, например шаги, складываются в одну запись.
/// </summary>
public sealed class FeltLog
{
    public const float Least = 0.01f; // слабее рука не чувствует
    private const double Pause = 1;
    private const int Keep = 40;

    private sealed class Entry
    {
        public int Seq; public string At = "", Id = "", Side = "", Why = ""; public float Peak; public double From, Until;
    }

    private readonly object _lock = new();
    private readonly List<Entry> _entries = [];
    private readonly Dictionary<(string Id, string Side), float> _levels = [];
    private int _seq;
    private double _now;

    /// <summary>Шаг времени. Полоски плавно опускаются, иначе короткий толчок не разглядеть.</summary>
    public void Tick(double now)
    {
        lock (_lock)
        {
            float fall = (float)(now - _now) * 2.5f;
            _now = now;
            foreach (var k in _levels.Keys.ToArray())
                if ((_levels[k] -= fall) <= 0) _levels.Remove(k);
        }
    }

    public void Add(string id, string side, float level, string why = "")
    {
        if (!(level >= Least)) return;
        level = Math.Min(level, 1);
        lock (_lock)
        {
            var key = (id, side);
            _levels[key] = Math.Max(_levels.GetValueOrDefault(key), level);
            var e = _entries.FindLast(e => e.Id == id && e.Side == side);
            if (e is null || _now - e.Until > Pause)
            {
                _entries.Add(e = new() { Seq = ++_seq, At = DateTime.Now.ToString("HH:mm:ss"), Id = id, Side = side, From = _now });
                if (_entries.Count > Keep) _entries.RemoveAt(0);
            }
            if (level > e.Peak) (e.Peak, e.Why) = (level, why);
            e.Until = _now;
        }
    }

    public object Levels()
    {
        lock (_lock) return _levels.Select(l => new { l.Key.Id, l.Key.Side, Level = l.Value }).ToArray();
    }

    /// <summary>История, новые сверху.</summary>
    public FeltEvent[] Events()
    {
        lock (_lock)
            return _entries.Select(e => new FeltEvent(e.Seq, e.At, e.Id, e.Side, MathF.Round(e.Peak, 2), Math.Round(e.Until - e.From, 1), _now - e.Until <= Pause, e.Why))
                .Reverse().ToArray();
    }

    /// <summary>
    /// Дрожит ли курок сам, когда нажат на pull (0-1), и насколько сильно. Сопротивление и спуск это не вибрация.
    /// Повторяет zoneForces из панели.
    /// </summary>
    public static float Buzz(TriggerEffect e, float pull)
    {
        var b = e.Bytes;
        if (b[0] is not (0x23 or 0x26 or 0x27)) return 0;
        int mask = b[1] | b[2] << 8, zone = Math.Clamp((int)(pull * TriggerEffect.Zones), 0, TriggerEffect.Zones - 1);
        if (b[0] == 0x26)
        {
            uint f = b[3] | (uint)b[4] << 8 | (uint)b[5] << 16 | (uint)b[6] << 24;
            return (mask >> zone & 1) == 0 ? 0 : ((f >> 3 * zone & 7) + 1) / 8f;
        }
        if (zone < System.Numerics.BitOperations.TrailingZeroCount(mask) || zone > System.Numerics.BitOperations.Log2((uint)mask)) return 0;
        return b[0] == 0x23 ? 1 : Math.Max(b[3] & 7, b[3] >> 3 & 7) / 7f;
    }
}
