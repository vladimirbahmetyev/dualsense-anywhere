using DualSense;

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
}
