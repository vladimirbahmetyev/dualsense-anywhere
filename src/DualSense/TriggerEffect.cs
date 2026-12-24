namespace DualSense;

/// <summary>
/// Эффект адаптивного курка: 11 байт, первый задаёт режим, остальные его параметры.
/// Ход курка разбит на 10 зон (0 = отпущен, 9 = дожат). Силы задаются от 0 до 8, где 0 = выключено.
/// Эффект целиком исполняет прошивка геймпада, поэтому он реагирует на палец без задержки.
///
/// Кодировка по TriggerEffectGenerator, (c) 2021-2022 John "Nielk1" Klein, MIT:
/// https://gist.github.com/Nielk1/6d54cc2c00d2201ccb8c2720ad7538db
/// </summary>
public sealed class TriggerEffect : IEquatable<TriggerEffect>
{
    public const int Size = 11;
    public const int Zones = 10;

    private readonly byte[] _bytes = new byte[Size];
    public ReadOnlySpan<byte> Bytes => _bytes;

    private TriggerEffect(byte mode, params byte[] args)
    {
        _bytes[0] = mode;
        args.CopyTo(_bytes, 1);
    }

    /// <summary>Свободный курок.</summary>
    public static readonly TriggerEffect Off = new(0x05);

    /// <summary>Постоянное сопротивление от зоны start до конца хода.</summary>
    public static TriggerEffect Feedback(int start, int strength) =>
        FeedbackZones(Fill(start, strength));

    /// <summary>Своё сопротивление в каждой из 10 зон.</summary>
    public static TriggerEffect FeedbackZones(ReadOnlySpan<int> strengths) =>
        TryPack(strengths, out var z, out var f)
            ? new(0x21, (byte)z, (byte)(z >> 8), (byte)f, (byte)(f >> 8), (byte)(f >> 16), (byte)(f >> 24))
            : Off;

    /// <summary>Сопротивление плавно меняется от start до end.</summary>
    public static TriggerEffect Slope(int start, int end, int from, int to)
    {
        start = Math.Clamp(start, 0, 8);
        end = Math.Clamp(end, start + 1, 9);
        var s = new int[Zones];
        for (int i = start; i < Zones; i++)
            s[i] = i >= end ? to : (int)MathF.Round(from + (to - from) * (float)(i - start) / (end - start));
        return FeedbackZones(s);
    }

    /// <summary>Спуск: упор между start (2-7) и end (до 8), после которого курок проваливается.</summary>
    public static TriggerEffect Weapon(int start, int end, int strength)
    {
        if (strength <= 0) return Off;
        start = Math.Clamp(start, 2, 7);
        end = Math.Clamp(end, start + 1, 8);
        int z = 1 << start | 1 << end;
        return new(0x25, (byte)z, (byte)(z >> 8), (byte)(Math.Min(strength, 8) - 1));
    }

    /// <summary>Вибрация самого курка, начиная с зоны start. При start = 0 работает и на отпущенном курке.</summary>
    public static TriggerEffect Vibration(int start, int amplitude, int hz) =>
        VibrationZones(Fill(start, amplitude), hz);

    /// <summary>Вибрация со своей силой в каждой из 10 зон.</summary>
    public static TriggerEffect VibrationZones(ReadOnlySpan<int> amplitudes, int hz) =>
        hz > 0 && TryPack(amplitudes, out var z, out var f)
            ? new(0x26, (byte)z, (byte)(z >> 8), (byte)f, (byte)(f >> 8), (byte)(f >> 16), (byte)(f >> 24),
                  0, 0, (byte)Math.Min(hz, 255))
            : Off;

    /// <summary>Тетива: натяжение от start до end, затем срыв с отдачей snap. Неофициальный режим прошивки.</summary>
    public static TriggerEffect Bow(int start, int end, int strength, int snap)
    {
        if (strength <= 0 || snap <= 0) return Off;
        int z = Range(start, end, 8);
        int f = Math.Min(strength, 8) - 1 | (Math.Min(snap, 8) - 1) << 3;
        return new(0x22, (byte)z, (byte)(z >> 8), (byte)f, (byte)(f >> 8));
    }

    /// <summary>Двойной удар за цикл. first (0-6) и second (1-7) задают моменты ударов. Неофициальный режим.</summary>
    public static TriggerEffect Galloping(int start, int end, int first, int second, int hz)
    {
        if (hz <= 0) return Off;
        int z = Range(start, end, 9);
        first = Math.Clamp(first, 0, 6);
        second = Math.Clamp(second, first + 1, 7);
        return new(0x23, (byte)z, (byte)(z >> 8), (byte)(second | first << 3), (byte)Math.Min(hz, 255));
    }

    /// <summary>Вибрация, чья сила чередуется между a и b (0-7), period в десятых секунды. Неофициальный режим.</summary>
    public static TriggerEffect Machine(int start, int end, int a, int b, int hz, int period)
    {
        if (hz <= 0) return Off;
        int z = Range(start, end, 9);
        return new(0x27, (byte)z, (byte)(z >> 8), (byte)(Math.Clamp(a, 0, 7) | Math.Clamp(b, 0, 7) << 3),
            (byte)Math.Min(hz, 255), (byte)Math.Clamp(period, 0, 255));
    }

    private static int Range(int start, int end, int maxEnd)
    {
        start = Math.Clamp(start, 0, maxEnd - 1);
        end = Math.Clamp(end, start + 1, maxEnd);
        return 1 << start | 1 << end;
    }

    private static int[] Fill(int start, int strength)
    {
        var s = new int[Zones];
        for (int i = Math.Clamp(start, 0, 9); i < Zones; i++) s[i] = strength;
        return s;
    }

    /// <summary>Маска активных зон (10 бит) и сила каждой зоны минус 1 (по 3 бита).</summary>
    private static bool TryPack(ReadOnlySpan<int> strengths, out int zones, out uint forces)
    {
        zones = 0;
        forces = 0;
        for (int i = 0; i < Zones; i++)
        {
            int s = Math.Clamp(strengths[i], 0, 8);
            if (s == 0) continue;
            zones |= 1 << i;
            forces |= (uint)(s - 1) << 3 * i;
        }
        return zones != 0;
    }

    public bool Equals(TriggerEffect? other) => other is not null && _bytes.AsSpan().SequenceEqual(other._bytes);
    public override bool Equals(object? obj) => Equals(obj as TriggerEffect);
    public override int GetHashCode() { var h = new HashCode(); h.AddBytes(_bytes); return h.ToHashCode(); }
}
