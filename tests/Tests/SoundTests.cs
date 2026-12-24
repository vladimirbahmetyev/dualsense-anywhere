using DualSense;
using Lab;

namespace Tests;

/// <summary>Звук собирается из формул: записей из игр в репозитории быть не должно.</summary>
public sealed class SoundTests : IDisposable
{
    private const int Rate = 48000;
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "dualsense-sound-" + Guid.NewGuid().ToString("N"));

    public void Dispose() { if (Directory.Exists(_folder)) Directory.Delete(_folder, true); }

    private static void Add(float[] s, double at, double seconds, Func<double, double> wave, double gain, double pan = 0)
    {
        int from = (int)(at * Rate);
        for (int i = 0; i < seconds * Rate && (from + i) * 2 + 1 < s.Length; i++)
        {
            float v = (float)(wave(i / (double)Rate) * gain);
            s[(from + i) * 2] += v * (float)Math.Min(1, 1 - pan);
            s[(from + i) * 2 + 1] += v * (float)Math.Min(1, 1 + pan);
        }
    }

    /// <summary>Металлический звон: негармоничные обертона с быстрым затуханием.</summary>
    private static void Clang(float[] s, double at, double gain, double pitch = 1) => Add(s, at, 0.4, t =>
        (Math.Sin(Math.Tau * 2100 * pitch * t) + 0.8 * Math.Sin(Math.Tau * 3370 * pitch * t) + 0.6 * Math.Sin(Math.Tau * 5230 * pitch * t)) * Math.Exp(-t * 14) / 2.4, gain);
    private static void Thud(float[] s, double at, double gain, double pan = 0) => Add(s, at, 0.3, t => Math.Sin(Math.Tau * (55 + 60 * Math.Exp(-t * 30)) * t) * Math.Exp(-t * 16), gain, pan);
    private static void Swish(float[] s, double at, double gain)
    {
        var rng = new Random((int)(at * 1000));
        Add(s, at, 0.25, t => (rng.NextDouble() * 2 - 1) * Math.Sin(Math.PI * t / 0.25), gain);
    }
    private static void Music(float[] s, double gain)
    {
        double total = s.Length / 2.0 / Rate;
        double[] chord = [110, 220, 277, 330, 440, 880, 1760];
        for (double at = 0; at < total; at += 1.9)
        {
            double shift = Math.Pow(2, (int)(at * 7) % 5 / 12.0);
            foreach (var hz in chord) Add(s, at, 1.9, t => Math.Sin(Math.Tau * hz * shift * t) * Math.Min(1, t * 20), gain / chord.Length);
        }
        for (double at = 0.2; at < total; at += 0.47) Swish(s, at, gain * 0.25);
    }

    private static List<float> Run(float[] sound, SoundEvent e, float threshold)
    {
        var (a, m, times, n) = (new SoundAnalyzer(), new SoundMatcher([e]), new List<float>(), 0);
        a.Process(sound, _ => { n++; if (m.Next(a.Contrast, _ => threshold) != null) times.Add(n * SoundAnalyzer.FrameSeconds); });
        return times;
    }

    /// <summary>Отпечаток, снятый с записи, где звон звучит поверх музыки на первой секунде.</summary>
    private static SoundEvent LearnClang()
    {
        var s = new float[Rate * 2 * 2];
        Music(s, 0.05);
        Clang(s, 1, 0.3);
        var (a, frames) = (new SoundAnalyzer(), new List<float[]>());
        a.Process(s, _ => frames.Add([.. a.Contrast]));
        int from = (int)(1 / SoundAnalyzer.FrameSeconds) - 1;
        return new("Звон", [SoundMatcher.Encode(frames.Skip(from).Take(SoundAnalyzer.Length).SelectMany(f => f).ToArray())]);
    }

    [Theory]
    [InlineData(0.05, 0.3, 1)]
    [InlineData(0.1, 0.3, 1)]      // музыка вдвое громче
    [InlineData(0.02, 0.08, 1)]    // вся игра тише
    [InlineData(0.05, 0.3, 1.03)]  // чуть другая высота
    [InlineData(0.05, 0.3, 0.97)]
    public void Learned_sound_is_found_over_music(double music, double clang, double pitch)
    {
        var s = new float[Rate * 2 * 20];
        Music(s, music);
        double[] at = [3.1, 6.63, 9.5, 14.2, 17.77];
        foreach (var t in at) Clang(s, t, clang, pitch);
        foreach (var t in new[] { 4.4, 8, 12.3, 16 }) { Thud(s, t, clang); Swish(s, t + 0.6, clang); }
        var found = Run(s, LearnClang(), SoundEventRules.Threshold);
        // Первый звон начинается через 70 мс после чужого шороха, его при громкой музыке можно пропустить или узнать позже. Лишнего быть не должно.
        Assert.InRange(found.Count, at.Length - 1, at.Length);
        Assert.All(found, f => Assert.Contains(at, t => f - t >= 0 && f - t <= (t == 3.1 ? 0.25 : 0.1)));
    }

    [Fact]
    public void Silence_and_steady_music_give_nothing()
    {
        var a = new SoundAnalyzer();
        int onsets = 0;
        a.Process(new float[Rate * 4], f => { if (f.Onset) onsets++; });
        Assert.Equal((0, 0f, 0f), (onsets, a.BassLeft, a.Level));
        var hum = new float[Rate * 2 * 6];
        Add(hum, 0, 6, t => Math.Sin(Math.Tau * 60 * t), 0.2);
        a = new();
        a.Process(hum, _ => { });
        Assert.InRange(Math.Max(0, a.BassLeft - a.BassSlow * 1.04f), 0, 0.12f); // ровный гул вычитается
    }

    [Fact]
    public void Onsets_follow_hits_and_their_side()
    {
        var s = new float[Rate * 2 * 5];
        Music(s, 0.01);
        Thud(s, 1, 0.5, -0.9);
        Thud(s, 2.5, 0.5, 0.9);
        var hits = new List<SoundAnalyzer.Frame>();
        var a = new SoundAnalyzer();
        a.Process(s, f => { if (f.Onset && f.Strength > 0.25f) hits.Add(f); });
        Assert.Equal(2, hits.Count);
        Assert.True(hits[0].Pan < -0.3f && hits[1].Pan > 0.3f);
        Assert.All(hits, h => Assert.InRange(h.Bright, 0, 0.55f));
    }

    [Fact]
    public void Equalizer_shows_a_sound_in_its_own_band()
    {
        for (int b = 0; b < Equalizer.Count; b++)
        {
            var band = Equalizer.Bands[b];
            double hz = Math.Sqrt(band.From * (double)band.To);
            var s = new float[Rate * 2 * 2];
            Add(s, 1, 0.3, t => Math.Sin(Math.Tau * hz * t) * Math.Min(1, t * 200), 0.3);
            var a = new SoundAnalyzer();
            var top = new float[Equalizer.Count];
            a.Process(s, _ => { for (int i = 0; i < top.Length; i++) top[i] = Math.Max(top[i], a.Eq[i]); });
            Assert.Equal(b, Array.IndexOf(top, top.Max()));
            Assert.True(top[b] > 0.6f, $"{band.Name}: {top[b]}");
        }
    }

    [Fact]
    public void Steady_hiss_moves_to_the_steady_part_and_a_clang_stands_out()
    {
        var s = new float[Rate * 2 * 8];
        var rng = new Random(1);
        for (int i = 0; i < s.Length; i++) s[i] = (float)(rng.NextDouble() * 2 - 1) * 0.02f; // дождь
        Clang(s, 1, 0.4); // громкость игры уже известна программе
        Clang(s, 6, 0.4);
        var a = new SoundAnalyzer();
        float rain = 0, over = 1, clang = 0;
        int n = 0;
        float[] shares = [];
        a.Process(s, f =>
        {
            float t = ++n * SoundAnalyzer.FrameSeconds;
            if (f.Onset && t > 6) shares = a.Shares;
            if (t is > 5 and < 5.9f) (rain, over) = (a.Eq[5], a.Eq[5] - a.EqSteady[5] * 0.9f * 1.15f);
            if (t is > 6 and < 6.2f) clang = Math.Max(clang, a.Eq[3] - a.EqSteady[3] * 0.9f * 1.15f);
        });
        Assert.True(rain > 0.2f, $"дождь {rain}");
        Assert.InRange(over, -1, 0.06f);
        Assert.True(clang > 0.2f, $"звон {clang}");
        Assert.Equal(1, shares.Sum(), 3);
        Assert.True(shares[3] + shares[4] > 0.5f, string.Join(" ", shares)); // щелчок слушается ползунков звона, а не баса
    }

    [Fact]
    public void Voice_is_told_apart_from_hits_and_an_engine()
    {
        // Слоги: гласная 150 Гц с обертонами, 0,25 с звука и 0,1 с паузы.
        static void Speak(float[] s) { for (double at = 2; at < 5; at += 0.35) Add(s, at, 0.25, t => Enumerable.Range(1, 12).Sum(h => Math.Sin(Math.Tau * 150 * h * t) / h) * Math.Sin(Math.PI * t / 0.25) / 2, 0.3); }
        static (float Voice, float Impact) Listen(Action<float[]> fill)
        {
            using var m = new SoundMonitor(connect: false);
            var s = new float[Rate * 2 * 5];
            Clang(s, 0.5, 0.5);
            fill(s);
            float voice = 0, impact = 0;
            int n = 0;
            for (int i = 0; i < s.Length; i += 960)
            {
                m.Hear(s.AsSpan(i, 960));
                if (i < Rate * 2 * 2.3) continue;
                n++; voice += m.Signal.Voice; impact = Math.Max(impact, m.Signal.Impact);
            }
            return (voice / n, impact);
        }
        var speech = Listen(Speak);
        var hits = Listen(s => { for (double at = 2; at < 5; at += 0.5) Thud(s, at, 0.4); });
        var engine = Listen(s => Add(s, 1.5, 3.5, t => Math.Sin(Math.Tau * 45 * t), 0.3));
        var both = Listen(s => { Speak(s); Clang(s, 3, 0.4); });
        Assert.True(speech.Voice > 0.6f, $"речь {speech}");
        Assert.True(hits.Voice < 0.3f, $"удары {hits}");
        Assert.True(engine.Voice < 0.3f, $"мотор {engine}");
        Assert.True(both.Impact > 0.8f, $"меч поверх речи {both}");
    }

    [Fact]
    public void Quiet_steps_are_found_under_loud_wide_music()
    {
        var s = new float[Rate * 2 * 8];
        double[] chord = [196, 247, 392, 523, 784, 988, 1568, 1760, 2093, 3136];
        // Музыка разведена по сторонам: в каналах разные ноты.
        for (int i = 0; i < chord.Length; i++) { double hz = chord[i]; Add(s, 0, 8, t => Math.Sin(Math.Tau * hz * t) * Math.Min(1, t * 5), 0.03, i % 2 == 0 ? 0.8 : -0.8); }
        var rng = new Random(4);
        double[] at = [.. Enumerable.Range(0, 14).Select(i => 2 + i * 0.37)];
        foreach (var t in at) Add(s, t, 0.03, x => (rng.NextDouble() * 2 - 1) * Math.Exp(-x * 200), 0.02);
        var a = new SoundAnalyzer();
        var found = new List<(float Time, float Excess, float Rhythm)>();
        int n = 0;
        a.Process(s, _ => { n++; if (a.Step > 4.5f && n * SoundAnalyzer.FrameSeconds > 1) found.Add((n * SoundAnalyzer.FrameSeconds, a.Step, a.StepRhythm)); });
        Assert.InRange(found.Count, at.Length - 1, at.Length);
        Assert.All(found, f => Assert.Contains(at, t => Math.Abs(f.Time - t) < 0.03));
        Assert.All(found.Skip(3), f => Assert.Equal(1, f.Rhythm));
    }

    [Fact]
    public void Uneven_knocks_have_no_rhythm()
    {
        var even = new StepRhythm();
        Assert.Equal([0, 0, 0.5f, 1, 1], new[] { 1f, 1.37f, 1.74f, 2.12f, 2.48f }.Select(even.Next));
        var uneven = new StepRhythm();
        Assert.All(new[] { 1f, 1.21f, 1.75f, 2.08f, 2.7f }.Select(uneven.Next).ToArray(), r => Assert.True(r < 1));
    }

    [Fact]
    public void Steps_are_felt_only_while_the_stick_is_held()
    {
        static float Feel(float stick)
        {
            using var m = new SoundMonitor(connect: false);
            var def = Catalog.Find("sound-steps")!;
            var run = new Run(def, "R2") { Sound = m, In = new InputState { LeftY = stick } };
            run.Step = def.Start(run);
            float[] l = new float[4800], r = new float[4800];
            run.Voice!.Render(new float[48000], new float[48000]);
            m.Signal.LastStep = new(1, 8, 1);
            run.Voice.Render(l, r);
            return l.Concat(r).Max(Math.Abs);
        }
        Assert.Equal(0, Feel(0));
        Assert.True(Feel(1) > 0.3f);
    }

    /// <summary>Бег с неровным темпом: о шаге узнаём с задержкой, каждый седьмой не слышен. Возвращает моменты толчков.</summary>
    private static (List<float> Steps, List<float> Knocks) Jog(float lead)
    {
        var rng = new Random(7);
        var steps = new List<float>();
        for (float t = 1; t < 21; t += 0.37f + (rng.NextSingle() - 0.5f) * 0.02f) steps.Add(t);
        var heard = steps.Where((_, i) => i % 7 != 5).Select(t => (Sound: t, Now: t + 0.03f + rng.NextSingle() * 0.01f)).ToList();
        var (p, rhythm, knocks) = (new StepPredictor(), new StepRhythm(), new List<float>());
        for (float now = 0; now < 23; now += 0.001f)
        {
            if (p.Due(now, lead)) knocks.Add(now);
            while (heard.Count > 0 && heard[0].Now <= now)
            {
                if (p.Heard(now, heard[0].Sound, rhythm.Next(heard[0].Sound) >= 1)) knocks.Add(now);
                heard.RemoveAt(0);
            }
        }
        return (steps, knocks);
    }

    [Fact]
    public void Knocks_catch_up_with_the_steps_once_the_rhythm_is_known()
    {
        static float[] Late((List<float> Steps, List<float> Knocks) x) => x.Steps.Skip(6).Select(s => x.Knocks.MinBy(k => Math.Abs(k - s)) - s).Order().ToArray();
        var late = Late(Jog(0));
        Assert.InRange(late[late.Length / 2], 0.03f, 0.045f); // без опережения толчок отстаёт
        var run = Jog(0.035f);
        var ahead = Late(run);
        Assert.InRange(ahead[ahead.Length / 2], -0.006f, 0.006f);
        Assert.All(ahead, d => Assert.InRange(d, -0.04f, 0.04f)); // и неуслышанные шаги отыграны
        Assert.InRange(run.Knocks.Count, run.Steps.Count - 1, run.Steps.Count + 2); // после остановки не больше двух лишних
        Assert.DoesNotContain(run.Knocks.Zip(run.Knocks.Skip(1)), k => k.Second - k.First < 0.2f); // двойных толчков нет
    }

    /// <summary>Копыта: пара ударов через 225 и 375 мс, темп немного гуляет.</summary>
    private static List<float> Hooves(float seconds)
    {
        var rng = new Random(3);
        var at = new List<float>();
        for (float t = 1; t < seconds; t += 0.6f)
        {
            at.Add(t + (rng.NextSingle() - 0.5f) * 0.02f);
            at.Add(t + 0.225f + (rng.NextSingle() - 0.5f) * 0.02f);
        }
        return at;
    }

    [Fact]
    public void Gallop_is_told_from_running()
    {
        var d = new GallopDetector();
        var heard = Hooves(20).Where((_, i) => i % 9 != 4).Select(t => (t, Period: d.Next(t))).ToList();
        Assert.All(heard.Where(h => h.t > 5), h => Assert.InRange(h.Period, 0.57f, 0.63f));
        // Ровный бег, в том числе с нерасслышанными шагами.
        foreach (int lost in new[] { 1000, 7, 4 })
        {
            d = new GallopDetector();
            var rng = new Random(5);
            for (int i = 0; i < 100; i++)
                if (i % lost != lost - 1) Assert.Equal(0, d.Next(1 + i * 0.37f + rng.NextSingle() * 0.02f));
        }
    }

    [Fact]
    public void Mount_button_helps_to_catch_a_gallop_and_ends_it()
    {
        // Каждый третий удар не слышен: без подсказки рисунок не складывается.
        var at = Hooves(12).Where((_, i) => i % 5 != 2).ToList();
        var (strict, hinted) = (new GallopDetector(), new GallopDetector(hinted: true));
        float First(GallopDetector d) => at.FirstOrDefault(t => d.Next(t) > 0, 99);
        float quick = First(hinted);
        Assert.InRange(quick, 1, 5);
        Assert.True(First(strict) >= quick);
        // Ровный бег не становится галопом, даже если кнопку нажали зря.
        hinted = new GallopDetector(hinted: true);
        for (int i = 0; i < 100; i++) Assert.Equal(0, hinted.Next(1 + i * 0.37f));

        using var m = new SoundMonitor(connect: false) { Mount = PadButtons.Triangle };
        var s = new float[Rate * 2 * 8];
        foreach (var t in Hooves(7.5f)) Knock(s, t);
        var press = new InputState { Buttons = PadButtons.Triangle };
        m.Input(press);
        m.Input(new());
        m.Hear(s);
        Assert.InRange(m.Signal.LastStep.Gallop, 0.55f, 0.65f);
        m.Input(press); // слез
        m.Input(new());
        m.Hear(s.AsSpan(0, Rate * 2 * 2));
        Assert.Equal(0, m.Signal.LastStep.Gallop);

        // Кнопку нажали не ради лошади: подсказка забывается, и слабый рисунок галопом не считается.
        float Late(float quiet)
        {
            using var late = new SoundMonitor(connect: false) { Mount = PadButtons.Triangle };
            late.Input(press);
            late.Input(new());
            for (float t = 0; t < quiet; t++) late.Hear(new float[Rate * 2]);
            var weak = new float[Rate * 2 * 5];
            foreach (var t in new[] { 1.5, 1.725, 2.1, 2.325, 2.925 }) Knock(weak, t); // две пары и один целый промежуток
            late.Hear(weak);
            return late.Signal.LastStep.Gallop;
        }
        Assert.InRange(Late(1), 0.55f, 0.65f);
        Assert.Equal(0, Late(25));
    }

    [Fact]
    public void Rain_is_heard_under_music_and_ends()
    {
        // 8 с музыки с шагами, 10 с того же под дождём, 8 с снова без него. Тихий ровный шум есть всегда и дождём не считается.
        var s = new float[Rate * 2 * 26];
        Music(s, 0.05);
        for (double t = 0.5; t < 25.5; t += 0.37) Knock(s, t);
        var rng = new Random(2);
        // Как у настоящего дождя: до 8 кГц шорох ровный, выше слабеет.
        var soft = new[] { 0, 1 }.Select(_ => NAudio.Dsp.BiQuadFilter.LowPassFilter(Rate, 10500, 0.7f)).ToArray();
        float dry = 0;
        for (int i = 0; i < s.Length; i++)
        {
            if (i % 2 == 1) { s[i] += s[i - 1] - dry; continue; } // оба канала одинаковы
            dry = s[i];
            float drop = soft[1].Transform(soft[0].Transform(rng.NextSingle() - 0.5f));
            s[i] += (rng.NextSingle() - 0.5f) * 0.0006f + (i > Rate * 2 * 8 && i < Rate * 2 * 18 ? drop * 0.03f : 0);
        }
        var a = new SoundAnalyzer();
        var rain = new List<float>();
        a.Process(s, _ => rain.Add(a.Rain));
        float[] Between(float from, float to) => rain.Where((_, i) => i * SoundAnalyzer.FrameSeconds is var t && t > from && t < to).ToArray();
        Assert.All(Between(0, 8), v => Assert.Equal(0, v));
        Assert.All(Between(14, 18), v => Assert.InRange(v, 0.3f, 1));
        Assert.All(Between(22, 26), v => Assert.Equal(0, v));
    }

    [Fact]
    public void Each_trigger_keeps_its_own_effect()
    {
        using var e = new Engine(connect: false);
        string Now() => string.Join(" ", e.Snapshot().OrderBy(x => x.Side).Select(x => $"{x.Id}:{x.Side}:{x.Values.GetValueOrDefault("force")}"));
        static Dictionary<string, float> Force(float v) => new() { ["force"] = v };
        e.Start("weapon", "L2", Force(3));
        e.Start("weapon", "R2", Force(6));
        Assert.Equal("weapon:L2:3 weapon:R2:6", Now());
        e.Update("weapon", Force(8), "R2");
        Assert.Equal("weapon:L2:3 weapon:R2:8", Now());
        e.Stop("weapon", "L2");
        Assert.Equal("weapon:R2:8", Now());
        // Эффект на обоих курках делится, когда один из них меняют.
        e.Start("weapon", "both", Force(5));
        Assert.Equal("weapon:both:5", Now());
        e.Start("feedback", "L2", Force(2));
        Assert.Equal("feedback:L2:2 weapon:R2:5", Now());
        e.Start("weapon", "both", Force(5));
        e.Stop("weapon", "R2");
        Assert.Equal("weapon:L2:5", Now());
        e.Stop("weapon");
        Assert.Empty(e.Snapshot());
    }

    [Fact]
    public void Drops_fall_only_in_the_rain()
    {
        static float Feel(float rain)
        {
            using var m = new SoundMonitor(connect: false);
            (m.Signal.Rain, m.Signal.RainLoud) = (rain, -76);
            var def = Catalog.Find("sound-rain")!;
            var run = new Run(def, "R2") { Sound = m };
            run.Step = def.Start(run);
            float[] l = new float[48000 * 4], r = new float[48000 * 4];
            run.Voice!.Render(l, r);
            return l.Concat(r).Max(Math.Abs);
        }
        Assert.Equal(0, Feel(0));
        Assert.InRange(Feel(0.8f), 0.05f, 0.4f);
    }

    /// <summary>Короткий сухой стук по центру.</summary>
    private static void Knock(float[] s, double at)
    {
        var rng = new Random(1);
        Add(s, at, 0.03, t => (rng.NextDouble() * 2 - 1) * Math.Exp(-t * 200), 0.3);
    }

    [Fact]
    public void Hooves_are_knocked_ahead_without_doubles()
    {
        var (d, p, knocks, at) = (new GallopDetector(), new PatternPredictor(), new List<float>(), Hooves(20));
        var queue = new Queue<float>(at);
        for (float now = 0; now < 23; now += 0.001f)
        {
            if (p.Due(now, 0.035f)) knocks.Add(now);
            if (queue.TryPeek(out float t) && now >= t + 0.035f && p.Heard(now, queue.Dequeue(), d.Next(t))) knocks.Add(now);
        }
        var late = at.Where(t => t > 5).Select(t => knocks.MinBy(k => Math.Abs(k - t)) - t).Order().ToArray();
        Assert.InRange(late[late.Length / 2], -0.008f, 0.008f);
        Assert.InRange(knocks.Count, at.Count, at.Count + 2);
        Assert.DoesNotContain(knocks.Zip(knocks.Skip(1)), k => k.Second - k.First < 0.12f);
    }

    /// <summary>Сила толчка от эффекта после одного звука.</summary>
    private static float Answer(string id, InputState input, Action<SoundMonitor> sound, Dictionary<string, float>? values = null)
    {
        using var m = new SoundMonitor(connect: false);
        var def = Catalog.Find(id)!;
        var run = new Run(def, "R2") { Sound = m };
        run.Set(values ?? []);
        run.Step = def.Start(run);
        float[] l = new float[4800], r = new float[4800];
        run.Voice!.Render(new float[48000], new float[48000]);
        run.In = input;
        run.Voice.Render(new float[480], new float[480]);
        sound(m);
        run.Voice.Render(l, r);
        return l.Concat(r).Max(Math.Abs);
    }

    [Fact]
    public void Hits_are_felt_in_a_fight_and_only_once()
    {
        static void Clang(SoundMonitor m) => m.Signal.LastOnset = new(1, 0.7f, 0.8f, 0, new float[Equalizer.Count]);
        var attack = new InputState { Buttons = PadButtons.Square };
        Assert.True(Answer("sound-hits", attack, Clang) > 0.4f);
        Assert.True(Answer("sound-hits", new InputState { Buttons = PadButtons.L1 }, Clang) > 0.4f); // блок
        Assert.Equal(0, Answer("sound-hits", new(), Clang));
        Assert.Equal(0, Answer("sound-hits", attack, m => { m.GameHit(); Clang(m); })); // уже отыгран по вибрации
        Assert.Equal(0, Answer("sound-hits", attack, m => m.Signal.LastOnset = new(1, 0.2f, 0.8f, 0, new float[Equalizer.Count])));
    }

    [Fact]
    public void Talking_and_looking_around_is_not_a_fight()
    {
        var f = new FightSense();
        void Wait(float seconds, InputState i, float rumble = 0) { for (float t = 0; t < seconds; t += 0.01f) f.Next(i, rumble, 0.01f); }
        InputState free = new(), square = new() { Buttons = PadButtons.Square }, look = new() { L2 = 1 }, block = new() { Buttons = PadButtons.L1 };
        Wait(0.1f, square);
        Assert.True(f.Expects(0.2f));
        Assert.False(f.Expects(0.9f)); // заговорил с персонажем
        Wait(1, free);
        Assert.False(f.Expects(0));
        Wait(3, look); // держит L2 и осматривается
        Assert.False(f.Expects(0));
        Wait(3, block);
        Assert.True(f.Expects(0));
        Wait(5, free);
        for (int n = 0; n < 3; n++) { Wait(0.1f, square); Wait(0.4f, free); }
        Wait(1.5f, free);
        Assert.True(f.Expects(0)); // бой
        Wait(0.1f, free, 0.5f);
        Wait(2, free);
        Assert.True(f.Expects(0.9f)); // крики в бою не мешают
    }

    [Fact]
    public void Steps_give_way_to_hits_and_hooves()
    {
        var walking = new InputState { LeftY = 1 };
        Assert.True(Answer("sound-steps", walking, m => m.Signal.LastStep = new(1, 8, 1)) > 0.3f);
        Assert.Equal(0, Answer("sound-steps", walking, m => { m.SoundHit(); m.Signal.LastStep = new(1, 8, 1); }));
        Assert.Equal(0, Answer("sound-steps", walking, m => { m.Hooves = true; m.Signal.LastStep = new(1, 8, 1, 0, 0.6f); }));
        Assert.True(Answer("sound-steps", walking, m => m.Signal.LastStep = new(1, 8, 1, 0, 0.6f)) > 0.3f);
        Assert.True(Answer("sound-hooves", walking, m => m.Signal.LastStep = new(1, 8, 1, 0, 0.6f)) > 0.3f);
        Assert.Equal(0, Answer("sound-hooves", walking, m => m.Signal.LastStep = new(1, 8, 1)));
        Assert.Equal(0, Answer("sound-hooves", new(), m => m.Signal.LastStep = new(1, 8, 1, 0, 0.6f))); // стик отпущен: разговор
    }

    [Fact]
    public void Steps_are_silent_while_drops_fall()
    {
        var walking = new InputState { LeftY = 1 };
        static void Step(SoundMonitor m, bool on, float drops) => (m.Rains, m.Drops, m.Signal.LastStep) = (on, drops, new(1, 8, 1));
        Assert.Equal(0, Answer("sound-steps", walking, m => Step(m, true, 0.5f)));
        Assert.True(Answer("sound-steps", walking, m => Step(m, true, 0)) > 0.3f);
        Assert.True(Answer("sound-steps", walking, m => Step(m, false, 0.5f)) > 0.3f); // «Дождь в игре» выключен
        Assert.True(Answer("sound-steps", walking, m => Step(m, true, 0.5f), new() { ["rain"] = 1 }) > 0.3f);
    }

    [Fact]
    public void Dash_pushes_to_the_side_of_the_stick()
    {
        var def = Catalog.Find("dash")!;
        var run = new Run(def, "R2") { In = new InputState { LeftX = 1 } };
        def.Start(run);
        float[] l = new float[960], r = new float[960];
        run.Voice!.Render(l, r);
        Assert.Equal(0, r.Max(Math.Abs));
        run.In = new InputState { LeftX = 1, Buttons = PadButtons.R1 };
        run.Voice.Render(l, r);
        Assert.True(r.Max(Math.Abs) > 0.3f && r.Max(Math.Abs) > 4 * l.Max(Math.Abs));
        // Та же кнопка в разговоре, стик отпущен.
        var press = new InputState { Buttons = PadButtons.R1 };
        Assert.Equal(0, Answer("dash", press, _ => { }));
        Assert.True(Answer("dash", press, _ => { }, new() { ["still"] = 1 }) > 0.3f);
    }

    [Fact]
    public void Button_rule_lets_the_sound_through_only_after_its_button()
    {
        using var m = new SoundMonitor(connect: false) { UseButtons = true };
        m.Configure("game", [LearnClang() with { Button = "R2" }]);
        var s = new float[Rate * 2 * 2];
        Music(s, 0.05);
        Clang(s, 1, 0.3);
        m.Hear(s);
        Assert.Equal(0, m.Signal.LastMatch.Seq);
        m.Input(new InputState { R2 = 1 });
        m.Hear(s);
        Assert.Equal(1, m.Signal.LastMatch.Seq);
        Assert.Equal("Звон", m.Signal.LastMatch.Name);
    }

    [Fact]
    public void Recording_offers_the_marked_sound_and_learns_it()
    {
        var s = new float[Rate * 2 * 12];
        Music(s, 0.05);
        double[] at = [2, 5, 9];
        foreach (var t in at) Clang(s, t, 0.3);
        using (var r = new SoundRecorder(_folder))
            for (int i = 0; i < 1200; i++) // порциями по 10 мс, как приходит из Windows
            {
                if (i == 180) r.Input(new InputState { R2 = 1 });
                if (i == 230) r.Input(new InputState());
                if (i == 270) r.Mark();
                r.Audio(s.AsSpan(i * 960, 960));
            }
        var rec = new Recording(_folder);
        Assert.InRange(rec.Seconds, 11.9f, 12.1f);
        var sound = rec.Marks.Single().Sounds.Single(x => Math.Abs(x.Time - 2) < 0.05f);
        Assert.Equal("R2", sound.Button);
        var found = rec.Find(new SoundEvent("Звон", [rec.Print(sound.Time)!]), SoundEventRules.Threshold);
        Assert.Equal(at.Length, found.Count);
        Assert.InRange(rec.Clip(sound.Time).Length, 160_000, 180_000);
    }

    /// <summary>Один пример испорчен шорохом поверх звона и ловит все шорохи подряд. Ещё два примера это исправляют.</summary>
    [Fact]
    public void More_examples_remove_what_was_heard_by_accident()
    {
        var s = new float[Rate * 2 * 40];
        Music(s, 0.05);
        double[] at = [3.98, 15, 27, 35];
        foreach (var t in at) Clang(s, t, 0.3);
        Swish(s, 3.96, 0.1);
        Thud(s, 15.01, 0.2);
        using (var r = new SoundRecorder(_folder)) r.Audio(s);
        var rec = new Recording(_folder);
        var one = new SoundEvent("Звон", [rec.Print(3.98f)!]);
        Assert.True(rec.Find(one, SoundEventRules.Threshold).Count > at.Length);
        // Порядок примеров не важен, и хватает уже двух.
        foreach (var samples in new[] { new[] { one.Samples[0], rec.Print(15)! }, [rec.Print(15)!, one.Samples[0], rec.Print(27)!] })
        {
            var found = rec.Find(one with { Samples = [.. samples] }, SoundEventRules.Threshold);
            Assert.InRange(found.Count, at.Length - 1, at.Length); // звон под шорохом можно пропустить
            Assert.All(found, f => Assert.Contains(at, t => Math.Abs(f - t) < 0.05));
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("не base64")]
    [InlineData("AAAA")]
    public void Broken_prints_are_rejected(string text) => Assert.False(SoundMatcher.IsValid(text));
}
