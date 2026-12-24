using DualSense;
using Lab;

namespace Tests;

public class HapticsTests
{
    [Theory]
    [InlineData(1056, 1056, false, 480)] // пустой буфер: только ближайшие 10 мс
    [InlineData(1056 - 100, 1056, false, 380)] // Windows ещё не забрала 100 отсчётов
    [InlineData(500, 1056, false, 1)] // запаса хватает
    [InlineData(1056, 1056, true, 1056)] // поток не успевает: полный буфер
    public void Only_the_next_ten_milliseconds_are_queued(int free, int buffer, bool full, int expected) =>
        Assert.Equal(expected, HapticsPlayer.FramesToWrite(free, buffer, full));

    private sealed class Flat(float left, float right) : HapticVoice
    {
        public override void Render(Span<float> l, Span<float> r)
        {
            for (int i = 0; i < l.Length; i++) { l[i] += left; r[i] += right; }
        }
    }

    [Fact]
    public void Each_voice_reports_its_own_loudness()
    {
        HapticVoice a = new Flat(0.2f, -0.5f), b = new Flat(0.1f, 0), silent = new Flat(0, 0), done = new Flat(1, 1) { Done = true };
        float[] l = new float[48], r = new float[48];
        HapticVoice.Mix([a, b, silent, done], l, r, new float[96]);
        Assert.Equal(0.3f, l[10], 3);
        Assert.Equal(-0.5f, r[10], 3);
        Assert.Equal([0.5f, 0.1f, 0, 0], new[] { a, b, silent, done }.Select(v => v.TakePeak()));
        Assert.Equal(0, a.TakePeak());
    }

    [Fact]
    public void Vibrations_are_kept_as_a_history()
    {
        var log = new FeltLog();
        void At(double t, string id, float level) { log.Tick(t); log.Add(id, "", level); }
        for (double t = 1; t < 3.1; t += 0.4) At(t, "steps", 0.3f); // шаги подряд
        At(3.2, "rain", 0.005f); // не почувствовать
        log.Tick(3.3); log.Add("hit", "", 0.9f, "L1");
        At(6, "steps", 0.2f);
        var e = log.Events();
        Assert.Equal(["steps", "hit", "steps"], e.Select(x => x.Id));
        Assert.Equal([true, false, false], e.Select(x => x.Now));
        Assert.Equal((0.3f, 2.0), (e[2].Peak, e[2].Seconds));
        Assert.Equal((0.9f, 0.0, "L1"), (e[1].Peak, e[1].Seconds, e[1].Why));
    }

    [Fact]
    public void Only_a_trembling_trigger_counts_as_vibration()
    {
        Assert.Equal(0, FeltLog.Buzz(TriggerEffect.Feedback(0, 8), 0.5f));
        Assert.Equal(0, FeltLog.Buzz(TriggerEffect.Vibration(3, 4, 30), 0.1f)); // палец ещё не дошёл
        Assert.Equal(0.5f, FeltLog.Buzz(TriggerEffect.Vibration(3, 4, 30), 1));
        Assert.Equal(1, FeltLog.Buzz(TriggerEffect.Galloping(2, 9, 1, 4, 20), 0.6f));
        Assert.Equal(0, FeltLog.Buzz(TriggerEffect.Galloping(2, 9, 1, 4, 20), 0));
    }
}
