using DualSense;

namespace Lab;

/// <summary>
/// Решает, можно ли считать резкий звук ударом. Те же кнопки служат и вне боя: поговорить, осмотреться, открыть меню.
/// Поэтому одиночное нажатие ждёт удара недолго, а бой это несколько нажатий подряд или вибрация от игры.
/// </summary>
public sealed class FightSense
{
    private const PadButtons Attack = PadButtons.Square | PadButtons.Circle | PadButtons.L1 | PadButtons.R1;
    private const float Single = 0.7f, Fight = 2.5f, Series = 1.5f, Calm = 10, Speech = 0.6f;
    private PadButtons _was;
    private bool _wasL2, _wasR2;
    private float _press = 100, _rumble = 100, _open;
    private string _why = "";

    /// <summary>Что открыло окно для удара, для истории.</summary>
    public string Why => _why;

    public void Next(InputState i, float rumble, float dt)
    {
        _press += dt;
        _rumble += dt;
        _open -= dt;
        bool l2 = i.L2 > 0.3f, r2 = i.R2 > 0.3f;
        var now = i.Buttons & Attack;
        string? pressed = (now & ~_was) switch
        {
            0 => l2 && !_wasL2 ? "L2" : r2 && !_wasR2 ? "R2" : null,
            var b when (b & PadButtons.Square) != 0 => "квадрат",
            var b when (b & PadButtons.Circle) != 0 => "круг",
            var b when (b & PadButtons.L1) != 0 => "L1",
            _ => "R1",
        };
        (_was, _wasL2, _wasR2) = (now, l2, r2);
        if (pressed != null)
        {
            bool series = _press < Series;
            _open = Math.Max(_open, series ? Fight : Single);
            _why = series ? "серия нажатий, " + pressed : "нажатие, " + pressed;
            _press = 0;
        }
        // Блок держат и ждут удара.
        if ((now & PadButtons.L1) != 0 && _open < Single) (_open, _why) = (Single, "держишь L1");
        if (rumble > 0.15f) (_open, _rumble, _why) = (Fight, 0, "вибрация от игры");
    }

    /// <param name="voice">Насколько звук похож на речь, 0-1. Если игра давно не вибрировала, это разговор, а не бой.</param>
    public bool Expects(float voice) => _open > 0 && !(voice > Speech && _rumble > Calm);
}
