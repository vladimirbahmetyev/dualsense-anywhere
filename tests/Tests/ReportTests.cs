using DualSense;

namespace Tests;

public class ReportTests
{
    // Байты выведены вручную из описания формата, а не получены из самого кода.
    public static TheoryData<TriggerEffect, string> Effects => new()
    {
        { TriggerEffect.Feedback(8, 8), "2100030000003F00000000" },
        { TriggerEffect.Weapon(2, 4, 6), "2514000500000000000000" },
        { TriggerEffect.Vibration(9, 1, 40), "2600020000000000002800" },
        { TriggerEffect.Bow(1, 6, 5, 8), "2242003C00000000000000" },
        { TriggerEffect.Galloping(1, 9, 1, 3, 3), "2302020B03000000000000" },
        { TriggerEffect.Machine(1, 9, 7, 2, 25, 4), "2702021719040000000000" },
        { TriggerEffect.Feedback(3, 0), "0500000000000000000000" },
    };

    [Theory, MemberData(nameof(Effects))]
    public void Trigger_effect_bytes(TriggerEffect effect, string hex) => Assert.Equal(hex, Convert.ToHexString(effect.Bytes));

    [Fact]
    public void Output_report_places_triggers_motors_and_light()
    {
        var r = new OutputState
        {
            R2 = TriggerEffect.Weapon(2, 4, 6), L2 = TriggerEffect.Feedback(8, 8),
            RumbleMode = true, MotorLeft = 10, MotorRight = 20, Light = new(1, 2, 3),
        }.ToUsbReport();
        Assert.Equal(48, r.Length);
        Assert.Equal((0x02, 20, 10, 0x25, 0x21), (r[0], r[3], r[4], r[11], r[22]));
        Assert.Equal(new byte[] { 1, 2, 3 }, r[45..48]);
        Assert.Equal(0x03, r[1] & 0x03);
        Assert.Equal(0, new OutputState().ToUsbReport()[1] & 0x03); // моторы отданы аудио
    }

    public static byte[] Input(Action<byte[]>? set = null)
    {
        var r = new byte[64];
        r[0] = 1;
        r[1] = r[2] = r[3] = r[4] = 128;
        r[8] = 8;
        r[33] = 0x80;
        set?.Invoke(r);
        return r;
    }

    private static InputState Parse(Action<byte[]>? set = null) => InputState.Parse(Input(set))!;

    [Fact]
    public void Idle_pad_is_neutral()
    {
        Assert.Equal(default, XboxState.From(Parse()));
        Assert.Equal(new Ds4State(8, 0, 0, 0, 128, 128, 128, 128), Ds4State.From(Parse()));
    }

    [Theory]
    [InlineData(8, 0x18, XboxButtons.X)]
    [InlineData(8, 0x28, XboxButtons.A)]
    [InlineData(8, 0x48, XboxButtons.B)]
    [InlineData(8, 0x88, XboxButtons.Y)]
    [InlineData(8, 0x01, XboxButtons.Up | XboxButtons.Right)]
    [InlineData(8, 0x06, XboxButtons.Left)]
    [InlineData(9, 0x01, XboxButtons.LB)]
    [InlineData(9, 0x02, XboxButtons.RB)]
    [InlineData(9, 0x10, XboxButtons.Back)]
    [InlineData(9, 0x20, XboxButtons.Start)]
    [InlineData(9, 0x40, XboxButtons.LS)]
    [InlineData(9, 0x80, XboxButtons.RS)]
    [InlineData(10, 0x01, XboxButtons.Guide)]
    public void Xbox_buttons(int index, byte value, XboxButtons expected) =>
        Assert.Equal(expected, XboxState.From(Parse(r => r[index] = value)).Buttons);

    [Fact]
    public void Xbox_sticks_point_up_and_triggers_are_analog()
    {
        var x = XboxState.From(Parse(r => { r[2] = 0; r[3] = 255; r[5] = 255; }));
        Assert.Equal((32767, 32767, 255), (x.LY, x.RX, x.LT));
    }

    [Fact]
    public void Ds4_dpad_and_buttons_keep_their_bits()
    {
        for (int hat = 0; hat <= 8; hat++) Assert.Equal(hat, Ds4State.From(Parse(r => r[8] = (byte)hat)).Buttons);
        for (int bit = 0; bit < 8; bit++) Assert.Equal(8 | 256 << bit, Ds4State.From(Parse(r => r[9] = (byte)(1 << bit))).Buttons);
        Assert.Equal(3, Ds4State.From(Parse(r => r[10] = 3)).Special);
    }

    [Fact]
    public void Touch_position()
    {
        var t = Parse(r => { r[33] = 0x05; r[34] = 0x80; r[35] = 0x73; r[36] = 0x43; }); // x = 896, y = 1079
        Assert.True(t.Touching);
        Assert.Equal(896 / 1920f, t.TouchX, 3);
        Assert.Equal(1079 / 1080f, t.TouchY, 3);
        Assert.False(Parse().Touching);
    }
}
