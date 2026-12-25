using Nefarius.ViGEm.Client;
using Nefarius.ViGEm.Client.Targets;
using Nefarius.ViGEm.Client.Targets.DualShock4;
using Nefarius.ViGEm.Client.Targets.Xbox360;

namespace DualSense;

public enum PadType { Off, Xbox360, DualShock4 }

/// <summary>Биты как в XInput.</summary>
[Flags]
public enum XboxButtons : ushort
{
    Up = 0x1, Down = 0x2, Left = 0x4, Right = 0x8, Start = 0x10, Back = 0x20, LS = 0x40, RS = 0x80,
    LB = 0x100, RB = 0x200, Guide = 0x400, A = 0x1000, B = 0x2000, X = 0x4000, Y = 0x8000,
}

/// <summary>Состояние геймпада Xbox 360, которое увидит игра.</summary>
public readonly record struct XboxState(XboxButtons Buttons, byte LT, byte RT, short LX, short LY, short RX, short RY)
{
    public static XboxState From(InputState i)
    {
        XboxButtons b = 0;
        void Map(PadButtons from, XboxButtons to) { if (i.Buttons.HasFlag(from)) b |= to; }
        Map(PadButtons.Cross, XboxButtons.A);
        Map(PadButtons.Circle, XboxButtons.B);
        Map(PadButtons.Square, XboxButtons.X);
        Map(PadButtons.Triangle, XboxButtons.Y);
        Map(PadButtons.L1, XboxButtons.LB);
        Map(PadButtons.R1, XboxButtons.RB);
        Map(PadButtons.L3, XboxButtons.LS);
        Map(PadButtons.R3, XboxButtons.RS);
        Map(PadButtons.Create, XboxButtons.Back);
        Map(PadButtons.Options, XboxButtons.Start);
        Map(PadButtons.PS, XboxButtons.Guide);
        Map(PadButtons.Up, XboxButtons.Up);
        Map(PadButtons.Down, XboxButtons.Down);
        Map(PadButtons.Left, XboxButtons.Left);
        Map(PadButtons.Right, XboxButtons.Right);
        static short Axis(float v) => (short)(Math.Clamp(v, -1, 1) * 32767);
        // У DualSense вниз это плюс, у Xbox вверх.
        return new(b, (byte)(i.L2 * 255), (byte)(i.R2 * 255), Axis(i.LeftX), Axis(-i.LeftY), Axis(i.RightX), Axis(-i.RightY));
    }
}

/// <summary>Состояние DualShock 4. Кнопки лежат почти так же, как у DualSense.</summary>
public readonly record struct Ds4State(ushort Buttons, byte Special, byte L2, byte R2, byte LX, byte LY, byte RX, byte RY)
{
    public static Ds4State From(InputState i)
    {
        int x = (i.Buttons.HasFlag(PadButtons.Right) ? 1 : 0) - (i.Buttons.HasFlag(PadButtons.Left) ? 1 : 0);
        int y = (i.Buttons.HasFlag(PadButtons.Down) ? 1 : 0) - (i.Buttons.HasFlag(PadButtons.Up) ? 1 : 0);
        int hat = (x, y) switch
        {
            (0, -1) => 0, (1, -1) => 1, (1, 0) => 2, (1, 1) => 3,
            (0, 1) => 4, (-1, 1) => 5, (-1, 0) => 6, (-1, -1) => 7, _ => 8,
        };
        static byte Axis(float v) => (byte)Math.Clamp(MathF.Round(v * 127 + 128), 0, 255);
        return new((ushort)((int)i.Buttons & 0xFFF0 | hat), (byte)((int)i.Buttons >> 16 & 0x3),
            (byte)(i.L2 * 255), (byte)(i.R2 * 255), Axis(i.LeftX), Axis(i.LeftY), Axis(i.RightX), Axis(i.RightY));
    }
}

/// <summary>Созданный виртуальный геймпад. Send бросает исключение, если драйвер его потерял.</summary>
public interface IPadTarget : IDisposable
{
    void Send(InputState input);
}

/// <summary>
/// Виртуальный геймпад. Отдаёт игре ввод и получает от неё вибрацию.
/// После сна компьютера драйвер теряет геймпад, поэтому пропавший создаётся заново сам.
/// </summary>
/// <param name="open">Создаёт геймпад, вибрацию от игры отдаёт во второй аргумент. По умолчанию через драйвер ViGEmBus, свой нужен тестам.</param>
/// <param name="clock">Время в миллисекундах.</param>
public sealed class VirtualPad(Func<PadType, Action<byte, byte>, IPadTarget>? open = null, Func<long>? clock = null) : IDisposable
{
    private const int RetryMs = 2000;
    private readonly Func<PadType, Action<byte, byte>, IPadTarget> _open = open ?? ViGEmTarget.Open;
    private readonly Func<long> _clock = clock ?? (() => Environment.TickCount64);
    private readonly object _lock = new();
    private IPadTarget? _target;
    private long _retryAt;

    /// <summary>Какой геймпад выбран. Не меняется, пока пропавший геймпад создаётся заново. Off, если выключен или не создался.</summary>
    public PadType Type { get; private set; }
    public string Status { get; private set; } = "Выключен";
    /// <summary>Вибрация от игры, 0-255.</summary>
    public byte RumbleLeft { get; private set; }
    public byte RumbleRight { get; private set; }

    /// <summary>Переключает геймпад. Возвращает false, если не получилось, причина в Status.</summary>
    public bool Select(PadType type)
    {
        lock (_lock)
        {
            if (type == Type && (_target != null || type == PadType.Off)) return true;
            Close();
            Type = PadType.Off;
            Status = "Выключен";
            if (type == PadType.Off) return true;
            try
            {
                Create(type);
                return true;
            }
            catch (Exception e)
            {
                Close();
                Status = "Не удалось создать геймпад: " + e.Message;
                return false;
            }
        }
    }

    private void Create(PadType type)
    {
        _target = _open(type, (left, right) => (RumbleLeft, RumbleRight) = (left, right));
        _target.Send(new InputState());
        Type = type;
        Status = "Игры видят " + (type == PadType.Xbox360 ? "Xbox 360" : "DualShock 4");
    }

    public void Submit(InputState input)
    {
        lock (_lock)
        {
            if (Type == PadType.Off || _target is null && _clock() < _retryAt) return;
            try
            {
                if (_target is null) Create(Type);
                _target!.Send(input);
            }
            catch (Exception e)
            {
                Close();
                _retryAt = _clock() + RetryMs;
                Status = "Виртуальный геймпад отключился, подключаю снова: " + e.Message;
            }
        }
    }

    private void Close()
    {
        _target?.Dispose();
        _target = null;
        RumbleLeft = RumbleRight = 0;
    }

    public void Dispose() => Select(PadType.Off);
}

/// <summary>Геймпад через драйвер ViGEmBus.</summary>
internal sealed class ViGEmTarget : IPadTarget
{
    private readonly ViGEmClient _client = new();
    private readonly IXbox360Controller? _xbox;
    private readonly IDualShock4Controller? _ds4;

    public static IPadTarget Open(PadType type, Action<byte, byte> rumble) => new ViGEmTarget(type, rumble);

    private ViGEmTarget(PadType type, Action<byte, byte> rumble)
    {
        try
        {
            if (type == PadType.Xbox360)
            {
                var pad = _client.CreateXbox360Controller();
                pad.AutoSubmitReport = false;
                pad.FeedbackReceived += (_, e) => rumble(e.LargeMotor, e.SmallMotor);
                pad.Connect();
                _xbox = pad;
            }
            else
            {
                var pad = _client.CreateDualShock4Controller();
                pad.AutoSubmitReport = false;
#pragma warning disable CS0618 // событие помечено устаревшим, но для вибрации его достаточно
                pad.FeedbackReceived += (_, e) => rumble(e.LargeMotor, e.SmallMotor);
#pragma warning restore CS0618
                pad.Connect();
                _ds4 = pad;
            }
        }
        catch
        {
            _client.Dispose();
            throw;
        }
    }

    public void Send(InputState input)
    {
        if (_xbox is { } x)
        {
            var s = XboxState.From(input);
            x.SetButtonsFull((ushort)s.Buttons);
            x.SetSliderValue(Xbox360Slider.LeftTrigger, s.LT);
            x.SetSliderValue(Xbox360Slider.RightTrigger, s.RT);
            x.SetAxisValue(Xbox360Axis.LeftThumbX, s.LX);
            x.SetAxisValue(Xbox360Axis.LeftThumbY, s.LY);
            x.SetAxisValue(Xbox360Axis.RightThumbX, s.RX);
            x.SetAxisValue(Xbox360Axis.RightThumbY, s.RY);
            x.SubmitReport();
        }
        else if (_ds4 is { } d)
        {
            var s = Ds4State.From(input);
            d.SetButtonsFull(s.Buttons);
            d.SetSpecialButtonsFull(s.Special);
            d.SetSliderValue(DualShock4Slider.LeftTrigger, s.L2);
            d.SetSliderValue(DualShock4Slider.RightTrigger, s.R2);
            d.SetAxisValue(DualShock4Axis.LeftThumbX, s.LX);
            d.SetAxisValue(DualShock4Axis.LeftThumbY, s.LY);
            d.SetAxisValue(DualShock4Axis.RightThumbX, s.RX);
            d.SetAxisValue(DualShock4Axis.RightThumbY, s.RY);
            d.SubmitReport();
        }
    }

    public void Dispose()
    {
        try { _xbox?.Disconnect(); _ds4?.Disconnect(); } catch { /* драйвер уже убрал его сам */ }
        _client.Dispose();
    }
}
