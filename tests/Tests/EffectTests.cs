using DualSense;
using Lab;

namespace Tests;

public class EffectTests
{
    [Fact]
    public void Ids_are_unique() => Assert.Equal(Catalog.All.Length, Catalog.All.Select(e => e.Id).Distinct().Count());

    [Fact]
    public void Built_in_profiles_use_known_effects_and_controls()
    {
        foreach (var p in new Settings().Profiles)
        {
            Assert.True(p.Safe);
            Assert.All(p.Effects, e => Assert.NotNull(Catalog.Find(e.Id)));
            Assert.All(p.Controls.Keys, c => Assert.True(Mapper.IsControl(c)));
        }
    }

    public static TheoryData<string> All => new(Catalog.All.Select(e => e.Id));

    /// <summary>Каждый эффект прогоняется 3 секунды с движущимися стиками, курками и вибрацией игры.</summary>
    [Theory, MemberData(nameof(All))]
    public void Effect_runs_and_stays_in_range(string id)
    {
        var def = Catalog.Find(id)!;
        var run = new Run(def, "both") { Dt = 0.01f };
        run.Step = def.Start(run);
        var left = new float[480];
        var right = new float[480];
        for (int i = 0; i < 300; i++)
        {
            float wave = MathF.Sin(i * 0.1f), up = (wave + 1) / 2;
            run.In = new InputState { LeftX = wave, RightY = -wave, L2 = up, R2 = up, AccelX = wave };
            (run.GameLeft, run.GameRight) = (i % 40 < 10 ? 0.7f : 0, i % 40 < 6 ? 0.4f : 0);
            run.F = new Frame();
            run.Step();
            run.T += run.Dt;
            Assert.InRange(run.F.ToState().ToUsbReport().Length, 48, 64);
            if (run.Voice is not { Done: false } voice) continue;
            Array.Clear(left);
            Array.Clear(right);
            voice.Render(left, right);
            Assert.All(left.Concat(right), x => Assert.InRange(x, -3f, 3f)); // NaN тоже не проходит
        }
        Assert.Equal(def.Kind == Kind.Haptic, run.Voice != null);
    }

    [Fact]
    public void Hit_detector_counts_hits_not_level()
    {
        var d = new HitDetector();
        int hits = 0, even = 0;
        void Play(float l, float r, int ms)
        {
            for (int i = 0; i < ms; i++) if (d.Next(l, r, 0.001f, out _, out bool e)) { if (e) even++; else hits++; }
        }
        Play(0, 0, 200);
        for (int n = 0; n < 3; n++) { Play(0.7f, 0.4f, 60); Play(0.3f, 0, 60); Play(0, 0, 150); }
        Assert.Equal((3, 0), (hits, even));
        Play(0.5f, 0.5f, 200); // оба мотора одинаковы: особый сигнал
        Assert.Equal((3, 1), (hits, even));
        for (int i = 0; i < 10; i++) Play(i * 0.01f, 0, 20); // слабое нарастание ударом не считается
        Assert.Equal((3, 1), (hits, even));
    }
}
