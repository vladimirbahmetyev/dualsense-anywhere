using DualSense;

namespace Tests;

public class VirtualPadTests
{
    private sealed class Fake(Action<byte, byte> rumble) : IPadTarget
    {
        public bool Lost, Closed;
        public PadButtons Last;
        public void Send(InputState i) { if (Lost) throw new InvalidOperationException("lost"); Last = i.Buttons; }
        public void Rumble(byte left, byte right) => rumble(left, right);
        public void Dispose() => Closed = true;
    }

    [Fact]
    public void Lost_pad_comes_back_by_itself()
    {
        var made = new List<Fake>();
        long now = 0;
        bool driver = true;
        using var pad = new VirtualPad((_, rumble) => { if (!driver) throw new InvalidOperationException("no driver"); made.Add(new(rumble)); return made[^1]; }, () => now);
        var cross = new InputState { Buttons = PadButtons.Cross };
        Assert.True(pad.Select(PadType.Xbox360));
        made[0].Rumble(200, 100);
        Assert.Equal((200, 100), (pad.RumbleLeft, pad.RumbleRight));

        (made[0].Lost, driver) = (true, false); // компьютер уснул
        pad.Submit(cross);
        Assert.True(made[0].Closed);
        Assert.Equal((PadType.Xbox360, 0), (pad.Type, pad.RumbleLeft)); // выбор остаётся, иначе профиль запомнил бы «Выключен»
        now = 2500;
        pad.Submit(cross); // драйвер ещё не готов
        driver = true;
        now = 3000;
        pad.Submit(cross); // рано
        Assert.Single(made);
        now = 5000;
        pad.Submit(cross);
        Assert.Equal((2, PadButtons.Cross, "Игры видят Xbox 360"), (made.Count, made[1].Last, pad.Status));
    }

    [Fact]
    public void Pad_turned_off_or_never_created_stays_off()
    {
        int tries = 0;
        long now = 0;
        using var pad = new VirtualPad((_, _) => { tries++; throw new InvalidOperationException("no driver"); }, () => now);
        Assert.False(pad.Select(PadType.Xbox360));
        now = 10000;
        pad.Submit(new());
        Assert.Equal((1, PadType.Off), (tries, pad.Type));
    }
}
