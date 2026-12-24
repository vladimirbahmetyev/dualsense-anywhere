namespace DualSense;

public readonly record struct Rgb(byte R, byte G, byte B);

/// <summary>Всё, что можно отправить геймпаду по HID, в одном снимке.</summary>
public sealed record OutputState
{
    public TriggerEffect L2 { get; init; } = TriggerEffect.Off;
    public TriggerEffect R2 { get; init; } = TriggerEffect.Off;

    /// <summary>
    /// true = моторами управляют MotorLeft и MotorRight (режим совместимости с DualShock 4).
    /// false = моторы отданы аудиоканалам 3-4. Одновременно оба режима не работают.
    /// </summary>
    public bool RumbleMode { get; init; }
    public byte MotorLeft { get; init; }
    public byte MotorRight { get; init; }

    public Rgb Light { get; init; } = DefaultLight;
    /// <summary>5 белых светодиодов под тачпадом, по биту на каждый.</summary>
    public byte PlayerLeds { get; init; }
    /// <summary>Подсветка кнопки микрофона: 0 выкл, 1 горит, 2 пульсирует.</summary>
    public byte MicLed { get; init; }

    public static readonly Rgb DefaultLight = new(0, 0, 64);

    /// <summary>
    /// USB output report 0x02. Раскладка по drivers/hid/hid-playstation.c из ядра Linux,
    /// положение блоков курков (в ядре это reserved2) по открытому реверс-инжинирингу.
    /// </summary>
    public byte[] ToUsbReport(int length = 48)
    {
        var r = new byte[Math.Max(length, 48)];
        r[0] = 0x02;
        // Флаги говорят, какие поля применить. Остальные поля геймпад игнорирует.
        r[1] = 0x04 | 0x08;                     // курки R2 и L2
        if (RumbleMode) r[1] |= 0x01 | 0x02;    // моторы в режиме обычной вибрации
        r[2] = 0x01 | 0x04 | 0x10;              // LED микрофона, лайтбар, LED игрока
        r[3] = MotorRight;
        r[4] = MotorLeft;
        r[9] = MicLed;
        R2.Bytes.CopyTo(r.AsSpan(11));
        L2.Bytes.CopyTo(r.AsSpan(22));
        r[39] = 0x02;                           // разрешить lightbar_setup
        r[42] = 0x02;                           // погасить стартовую синюю анимацию
        r[44] = PlayerLeds;
        r[45] = Light.R;
        r[46] = Light.G;
        r[47] = Light.B;
        return r;
    }
}

[Flags]
public enum PadButtons
{
    Up = 1, Down = 2, Left = 4, Right = 8, Square = 0x10, Cross = 0x20, Circle = 0x40, Triangle = 0x80,
    L1 = 0x100, R1 = 0x200, L2 = 0x400, R2 = 0x800, Create = 0x1000, Options = 0x2000, L3 = 0x4000, R3 = 0x8000,
    PS = 0x10000, Touchpad = 0x20000, Mic = 0x40000,
}

/// <summary>USB input report 0x01: всё, что нужно играм и эффектам.</summary>
public sealed record InputState
{
    public PadButtons Buttons { get; init; }
    /// <summary>Стики от -1 до 1.</summary>
    public float LeftX { get; init; }
    public float LeftY { get; init; }
    public float RightX { get; init; }
    public float RightY { get; init; }
    /// <summary>Нажатие курков от 0 до 1.</summary>
    public float L2 { get; init; }
    public float R2 { get; init; }
    /// <summary>Ответ прошивки: в какой фазе эффект курка (0 = ещё не дошли до зоны эффекта).</summary>
    public int L2Phase { get; init; }
    public int R2Phase { get; init; }
    /// <summary>Ускорение по оси X (влево-вправо), примерно в g.</summary>
    public float AccelX { get; init; }
    /// <summary>Первый палец на тачпаде, координаты от 0 до 1 от левого верхнего угла.</summary>
    public bool Touching { get; init; }
    public float TouchX { get; init; }
    public float TouchY { get; init; }

    public static InputState? Parse(ReadOnlySpan<byte> r)
    {
        if (r.Length < 55 || r[0] != 0x01) return null;
        static float Axis(byte b) => Math.Clamp((b - 128) / 127f, -1, 1);
        return new InputState
        {
            // Крестовина приходит числом 0-7 по часовой стрелке, 8 = отпущена. Дальше биты кнопок подряд.
            Buttons = Hat(r[8] & 0x0F) | (PadButtons)(r[8] & 0xF0 | r[9] << 8 | (r[10] & 0x07) << 16),
            LeftX = Axis(r[1]), LeftY = Axis(r[2]), RightX = Axis(r[3]), RightY = Axis(r[4]),
            L2 = r[5] / 255f, R2 = r[6] / 255f,
            AccelX = BitConverter.ToInt16(r[22..]) / 8192f,
            Touching = (r[33] & 0x80) == 0,
            TouchX = (r[34] | (r[35] & 0x0F) << 8) / 1920f, TouchY = (r[35] >> 4 | r[36] << 4) / 1080f,
            R2Phase = r[42] >> 4, L2Phase = r[43] >> 4,
        };
    }

    private static PadButtons Hat(int v) => v switch
    {
        0 => PadButtons.Up,
        1 => PadButtons.Up | PadButtons.Right,
        2 => PadButtons.Right,
        3 => PadButtons.Down | PadButtons.Right,
        4 => PadButtons.Down,
        5 => PadButtons.Down | PadButtons.Left,
        6 => PadButtons.Left,
        7 => PadButtons.Up | PadButtons.Left,
        _ => 0,
    };
}
