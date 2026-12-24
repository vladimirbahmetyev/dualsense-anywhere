using DualSense;
using Lab;

namespace Tests;

public class MapperTests
{
    // Процесса с таким именем нет, поэтому тесты никогда не нажимают настоящие клавиши.
    private const string NoGame = "no-such-process";

    private static Mapper Make(bool keys, params (string From, string To)[] map)
    {
        var m = new Mapper();
        m.Configure(map.ToDictionary(x => x.From, x => new Control("", x.To)), NoGame, keys);
        return m;
    }

    private static InputState Press(PadButtons b) => new() { Buttons = b };
    private static InputState Touch(float x, float y, PadButtons b = 0) => new() { Buttons = b, Touching = true, TouchX = x, TouchY = y };

    [Fact]
    public void Buttons_can_be_swapped()
    {
        var m = Make(false, ("Cross", "Pad.Circle"), ("Circle", "Pad.Cross"));
        Assert.Equal(PadButtons.Circle, m.Process(Press(PadButtons.Cross), 0).Buttons);
        Assert.Equal(PadButtons.Cross, m.Process(Press(PadButtons.Circle), 1).Buttons);
        Assert.Equal(PadButtons.Square, m.Process(Press(PadButtons.Square), 2).Buttons);
    }

    [Fact]
    public void Touchpad_side_is_fixed_until_release()
    {
        var m = Make(false, ("TouchRight", "Pad.Options"));
        Assert.Equal(PadButtons.Options, m.Process(Touch(0.8f, 0.5f, PadButtons.Touchpad), 0).Buttons);
        Assert.Equal(PadButtons.Options, m.Process(Touch(0.2f, 0.5f, PadButtons.Touchpad), 0.1).Buttons);
        m.Process(new InputState(), 0.2);
        Assert.Equal(PadButtons.Touchpad, m.Process(Touch(0.2f, 0.5f, PadButtons.Touchpad), 0.3).Buttons);
    }

    [Theory]
    [InlineData(0.4f, 0.05f, "SwipeRight")]
    [InlineData(-0.4f, 0f, "SwipeLeft")]
    [InlineData(0.05f, -0.45f, "SwipeUp")]
    [InlineData(0f, 0.45f, "SwipeDown")]
    [InlineData(0.02f, 0.02f, null)]
    public void Swipes(float dx, float dy, string? expected)
    {
        var m = Make(false);
        var seen = new HashSet<string>();
        for (int i = 0; i <= 10; i++)
        {
            m.Process(Touch(0.5f + dx * i / 10, 0.5f + dy * i / 10), i * 0.015);
            seen.UnionWith(m.Active);
        }
        Assert.Equal(expected is null ? [] : [expected], seen);
    }

    [Fact]
    public void Gesture_is_a_short_press()
    {
        var m = Make(false, ("SwipeUp", "Pad.Up"));
        m.Process(Touch(0.5f, 0.9f), 0);
        Assert.Equal(PadButtons.Up, m.Process(Touch(0.5f, 0.3f), 0.1).Buttons);
        Assert.Equal((PadButtons)0, m.Process(new InputState(), 0.4).Buttons);
    }

    [Theory]
    [InlineData(2.5f, true)]
    [InlineData(1.1f, false)]
    public void Shake_needs_sharp_swings(float g, bool expected)
    {
        var m = Make(false, ("Shake", "Pad.R2"));
        bool fired = false;
        for (int i = 0; i < 6; i++) fired |= m.Process(new InputState { AccelX = i % 2 == 0 ? g : -g }, i * 0.1).R2 == 1;
        Assert.Equal(expected, fired);
    }

    [Fact]
    public void Safe_mode_ignores_keys_and_keeps_the_button()
    {
        Assert.Equal(PadButtons.L3, Make(false, ("L3", "Key.E")).Process(Press(PadButtons.L3), 0).Buttons);
        Assert.Equal((PadButtons)0, Make(true, ("L3", "Key.E")).Process(Press(PadButtons.L3), 0).Buttons);
    }

    [Fact]
    public void Only_known_targets_are_accepted()
    {
        Assert.True(Mapper.CanMap("Mic", "Key.F5"));
        Assert.False(Mapper.CanMap("Mic", "Key.Nope"));
        Assert.False(Mapper.CanMap("L2", "Pad.Cross"));
        Assert.All(Mapper.PadTargets, t => Assert.True(Enum.TryParse<PadButtons>(t[4..], out _)));
    }
}
