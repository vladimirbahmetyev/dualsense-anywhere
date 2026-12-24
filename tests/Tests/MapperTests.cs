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

    private static (Mapper Mapper, List<string> Sent) Media(string from, string to)
    {
        var sent = new List<string>();
        var m = new Mapper(sent.Add);
        m.Configure(new Dictionary<string, Control> { [from] = new("", to) }, NoGame, keys: false);
        return (m, sent);
    }

    [Fact]
    public void Media_command_fires_once_per_press_in_safe_mode_and_hides_the_button()
    {
        var (m, sent) = Media("Create", "Media.PlayPause");
        for (double t = 0; t < 2; t += 0.004) Assert.Equal((PadButtons)0, m.Process(Press(PadButtons.Create), t).Buttons);
        Assert.Equal(["PlayPause"], sent);
        m.Process(new(), 2.1);
        m.Process(Press(PadButtons.Create), 2.2);
        Assert.Equal(2, sent.Count);
    }

    [Fact]
    public void Volume_repeats_while_held_and_stops_after_release()
    {
        var (m, sent) = Media("Create", "Media.VolumeUp");
        m.Process(Press(PadButtons.Create), 0);
        m.Process(Press(PadButtons.Create), 0.3);
        Assert.Equal(2, sent.Count);
        m.Process(Press(PadButtons.Create), 0.41);
        Assert.Equal(3, sent.Count);
        m.Process(new(), 0.6);
        m.Process(new(), 2);
        Assert.Equal(3, sent.Count);
    }

    [Fact]
    public void Swipe_sends_one_media_command()
    {
        var (m, sent) = Media("SwipeRight", "Media.NextTrack");
        m.Process(Touch(0.2f, 0.5f), 0);
        m.Process(Touch(0.6f, 0.5f), 0.1);
        for (double t = 0.11; t < 1; t += 0.01) m.Process(new(), t);
        Assert.Equal(["NextTrack"], sent);
    }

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
        Assert.All(Mapper.MediaTargets, t => Assert.True(Mapper.CanMap("SwipeUp", t)));
        Assert.False(Mapper.CanMap("Mic", "Media.Nope"));
        Assert.False(Mapper.CanMap("L2", "Pad.Cross"));
        Assert.All(Mapper.PadTargets, t => Assert.True(Enum.TryParse<PadButtons>(t[4..], out _)));
    }
}
