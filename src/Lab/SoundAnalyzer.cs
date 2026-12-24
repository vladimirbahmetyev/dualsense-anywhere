using System.Text.Json.Serialization;
using NAudio.Dsp;

namespace Lab;

/// <summary>Чем отвечает геймпад, когда узнан звук.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum Reaction { Hit, Ring, Double, Rise, Trigger }

/// <summary>
/// Выученный звук игры. Samples это числовые отпечатки (не запись), по одному на каждый показанный пример.
/// Button: кнопка, после которой звук ожидается, пусто = в любой момент.
/// </summary>
public sealed record SoundEvent(string Name, List<string> Samples, string Button = "", Reaction Reaction = Reaction.Hit, float Strength = 0.8f);

public static class SoundEventRules
{
    public const int MaxSamples = 8;
    /// <summary>
    /// Обычный порог сходства. Подобран на 128 искусственных звонах среди шорохов и ударов: по трём примерам
    /// пропущено 11, ложных 12, а по одному испорченному примеру ложных больше двухсот.
    /// </summary>
    public const float Threshold = 0.6f;
    public static readonly string[] Buttons = ["Square", "Cross", "Circle", "Triangle", "L1", "R1", "L2", "R2", "L3", "R3", "Up", "Down", "Left", "Right", "Create", "Options", "Touchpad"];
}

public static class StepRules
{
    /// <summary>Во сколько раз всплеск должен превысить обычный уровень. Weakest это самый чуткий край ползунка.</summary>
    public const float Weakest = 3, Strictest = 9;
}

/// <summary>То, что эффекты читают из звука игры. Пишет поток захвата, читают поток эффектов и поток хаптики.</summary>
public sealed class SoundSignal
{
    /// <param name="Shares">Какая доля звука пришлась на каждую полосу эквалайзера, в сумме 1.</param>
    public sealed record Onset(int Seq, float Strength, float Bright, float Pan, float[] Shares);
    public sealed record Match(int Seq, string Name, float Score, Reaction Reaction, float Strength, string Button);

    /// <summary>Бас слева и справа, 0-1 относительно громкости игры. Slow это ровная часть: музыка и гул.</summary>
    public volatile float BassLeft, BassRight, BassSlow, Level, Pan;
    /// <summary>Насколько похоже, что сейчас говорят или поют, 0-1.</summary>
    public volatile float Voice;
    /// <summary>Сила дождя 0-1, 0 когда его нет.</summary>
    public volatile float Rain;
    /// <summary>Насколько громок шорох дождя относительно игры, в децибелах.</summary>
    public volatile float RainLoud;
    /// <summary>1 сразу после резкого удара и плавно до 0. Слоги до удара не дотягивают, даже громкие.</summary>
    public volatile float Impact;
    /// <param name="Time">Время по часам звука, в секундах.</param>
    /// <param name="Gallop">Длина рисунка копыт в секундах или 0, если это не галоп.</param>
    /// <param name="Rhythm">Насколько ровно он встал в ритм предыдущих, 0-1.</param>
    public sealed record Step(int Seq, float Excess, float Rhythm, double Time = 0, float Gallop = 0);
    /// <summary>Последний звук, похожий на шаг, и во сколько раз он выделился. Слабые тоже сюда попадают, порог выбирает эффект.</summary>
    public volatile Step LastStep = new(0, 0, 0);
    /// <summary>Громкость полос эквалайзера 0-1 и её ровная часть. Массивы не меняются, каждый кадр приходит новый.</summary>
    public volatile float[] Bands = new float[Equalizer.Count], Steady = new float[Equalizer.Count];
    /// <summary>Последнее резкое начало звука. Новое событие = новый Seq.</summary>
    public volatile Onset LastOnset = new(0, 0, 0, 0, new float[Equalizer.Count]);
    public volatile Match LastMatch = new(0, "", 0, Reaction.Hit, 0, "");

    /// <summary>Насколько начало звука похоже на удар, а не на слог. Измерено на речи и ударах: слоги 0,1-0,35, удары от 0,5.</summary>
    public static float Sharpness(float strength) => Math.Clamp((strength - 0.3f) / 0.2f, 0, 1);

    public void Quiet()
    {
        BassLeft = BassRight = BassSlow = Level = Pan = Voice = Impact = Rain = 0;
        (Bands, Steady) = (new float[Equalizer.Count], new float[Equalizer.Count]);
    }
    public void Fire(string name, float score, Reaction reaction, float strength, string button) =>
        LastMatch = new(LastMatch.Seq + 1, name, score, reaction, strength, button);
}

/// <summary>Полосы, на которые звук игры делится для вибрации.</summary>
public static class Equalizer
{
    /// <param name="Haptic">Частота, которой полоса ощущается в руках.</param>
    /// <param name="Lift">Верхние частоты в играх намного тише низких. Подъём подобран по записи игры, чтобы их столбики были видны.</param>
    public sealed record Band(string Name, int From, int To, string Examples, float Default, float Haptic, float Lift = 0);

    public static readonly Band[] Bands =
    [
        new("Гул", 40, 120, "взрывы, гром, моторы", 0.6f, 58),
        new("Удары", 120, 350, "шаги, глухие удары, выстрелы", 0.5f, 90),
        new("Голоса", 350, 1000, "речь, мелодия", 0.1f, 140),
        new("Звон", 1000, 3000, "мечи, металл, крики", 0.5f, 200),
        new("Щелчки", 3000, 7000, "искры, стекло, интерфейс", 0.5f, 260, 0.4f),
        new("Шорох", 7000, 14000, "дождь, ветер, листва", 0.4f, 330, 0.8f),
    ];
    public static int Count => 6;
    public static int Of(float hz) => Math.Max(0, Array.FindLastIndex(Bands, b => hz >= b.From));
}

/// <summary>
/// Разбирает звук кадрами по 5,3 мс: бас, начала звуков и рисунок спектра для узнавания.
/// Рисунок это то, насколько каждая из 24 полос громче своего недавнего фона, поэтому ровная музыка почти не мешает.
/// </summary>
public sealed class SoundAnalyzer
{
    public const int Hop = 256, Bands = 24, Length = 12; // отпечаток длится 64 мс
    public const float FrameSeconds = Hop / 48000f;
    private const int Fft = 1024;

    public readonly record struct Frame(bool Onset, float Strength, float Bright, float Pan);

    private static readonly int[] Edges = MakeEdges();
    /// <summary>Границы полос эквалайзера в отсчётах спектра и к какой из них относится каждая из 24 полос.</summary>
    private static readonly int[] EqEdges = [.. Equalizer.Bands.Select(b => Bin(b.From)), Bin(Equalizer.Bands[^1].To)];
    private static readonly int[] EqOf = Enumerable.Range(0, Bands).Select(b => Equalizer.Of((Edges[b] + Edges[b + 1]) / 2f * 48000 / Fft)).ToArray();
    private static int Bin(float hz) => (int)MathF.Round(hz * Fft / 48000);
    private static readonly float[] Window = Enumerable.Range(0, Fft).Select(i => 0.5f - 0.5f * MathF.Cos(MathF.Tau * i / Fft)).ToArray();

    private readonly float[] _left = new float[Fft], _right = new float[Fft];
    private readonly Complex[] _a = new Complex[Fft];
    private readonly float[] _energy = new float[Bands], _back = new float[Bands], _old = new float[Bands], _older = new float[Bands];
    private int _fill, _frames;
    private float _lowL1, _lowL2, _lowR1, _lowR2, _envL, _envR, _slow, _reference = 0.02f, _flux, _lowFlux, _lastFlux, _pending, _sinceOnset = 1;

    /// <summary>Рисунок последнего кадра по полосам.</summary>
    public float[] Contrast { get; } = new float[Bands];
    public float BassLeft { get; private set; }
    public float BassRight { get; private set; }
    public float BassSlow { get; private set; }
    public float Level { get; private set; }
    public float[] Eq { get; private set; } = new float[Equalizer.Count];
    public float[] EqSteady { get; private set; } = new float[Equalizer.Count];
    /// <summary>Доли полос в последнем начале звука.</summary>
    public float[] Shares { get; private set; } = new float[Equalizer.Count];
    private float[] _rise = new float[Equalizer.Count];
    private readonly RainDetector _rain = new(Bin);
    public float Rain => _rain.Level;
    public RainDetector RainInfo => _rain;
    private readonly VoiceDetector _voice = new();
    private readonly StepDetector _steps = new();
    /// <summary>Самый заметный шаг за кадр или 0.</summary>
    public float Step { get; private set; }
    public float StepRhythm { get; private set; }
    private readonly StepRhythm _rhythm = new();
    private readonly GallopDetector _gallop = new(), _hinted = new(hinted: true);
    /// <summary>Длина рисунка копыт или 0. Hinted это мягкое правило: ему верят, только если нажата кнопка транспорта.</summary>
    public float Gallop { get; private set; }
    public float GallopHinted { get; private set; }
    /// <summary>Время этого шага по часам звука.</summary>
    public double StepTime { get; private set; }
    private long _samples;
    /// <summary>Насколько похоже на голос, 0-1.</summary>
    public float Voice => _voice.Score;

    /// <summary>Скармливает звук и вызывает onFrame после каждого полного кадра.</summary>
    public void Process(ReadOnlySpan<float> stereo, Action<Frame> onFrame)
    {
        for (int i = 0; i + 1 < stereo.Length; i += 2)
        {
            float l = float.IsFinite(stereo[i]) ? stereo[i] : 0, r = float.IsFinite(stereo[i + 1]) ? stereo[i + 1] : 0;
            _left[Fft - Hop + _fill] = l;
            _right[Fft - Hop + _fill] = r;
            _voice.Add((l + r) / 2);
            _samples++;
            if (_steps.Add(l, r) is > StepRules.Weakest and var step) { _steps.Accept(step); (Step, StepTime) = (step, _samples / 48000d); }
            // Бас считаем по самим отсчётам: спектр для него слишком медленный.
            const float k = 0.0145f; // около 110 Гц
            _lowL1 += (l - _lowL1) * k; _lowL2 += (_lowL1 - _lowL2) * k;
            _lowR1 += (r - _lowR1) * k; _lowR2 += (_lowR1 - _lowR2) * k;
            _envL = Follow(_envL, MathF.Abs(_lowL2));
            _envR = Follow(_envR, MathF.Abs(_lowR2));
            if (++_fill < Hop) continue;
            _fill = 0;
            if (Step > 0) StepRhythm = _rhythm.Next((float)StepTime);
            if (Step > 0) (Gallop, GallopHinted) = (_gallop.Next((float)StepTime, Step), _hinted.Next((float)StepTime, Step));
            onFrame(Analyze());
            Step = 0;
            Array.Copy(_left, Hop, _left, 0, Fft - Hop);
            Array.Copy(_right, Hop, _right, 0, Fft - Hop);
        }
    }

    private static float Follow(float env, float x) => env + (x - env) * (x > env ? 0.02f : 0.0006f);

    private Frame Analyze()
    {
        float peak = 0, sumL = 0, sumR = 0;
        for (int i = Fft - Hop; i < Fft; i++)
        {
            peak = Math.Max(peak, Math.Max(Math.Abs(_left[i]), Math.Abs(_right[i])));
            sumL += _left[i] * _left[i];
            sumR += _right[i] * _right[i];
        }
        // Своя «громкость» игры: быстро растёт и за десятки секунд спадает, чтобы ползунок звука ничего не ломал.
        _reference = Math.Max(0.01f, peak > _reference ? _reference + (peak - _reference) * 0.3f : _reference * 0.9998f);
        BassLeft = Math.Clamp(_envL / _reference * 1.6f, 0, 1);
        BassRight = Math.Clamp(_envR / _reference * 1.6f, 0, 1);
        float bass = Math.Max(BassLeft, BassRight);
        _slow += (bass - _slow) * (bass > _slow ? 0.004f : 0.01f);
        BassSlow = _slow;
        Level = Math.Clamp(peak / _reference, 0, 1);
        _voice.Next(_reference);

        // Стерео одним преобразованием: левый канал в вещественной части, правый в мнимой. Для суммы энергий этого хватает.
        for (int i = 0; i < Fft; i++) { _a[i].X = _left[i] * Window[i]; _a[i].Y = _right[i] * Window[i]; }
        FastFourierTransform.FFT(true, 10, _a);

        _rain.Next(i =>
        {
            var p = _a[i]; var n = _a[Fft - i];
            return (p.X * p.X + p.Y * p.Y + n.X * n.X + n.Y * n.Y) / 4;
        }, _reference);

        float Power(int from, int to)
        {
            float power = 0;
            for (int i = from; i < to; i++)
            {
                var p = _a[i]; var n = _a[Fft - i];
                power += p.X * p.X + p.Y * p.Y + n.X * n.X + n.Y * n.Y;
            }
            return MathF.Log10(power / (_reference * _reference) + 1e-6f); // от -6 (тишина) примерно до 0
        }
        float[] eq = new float[Equalizer.Count], steady = new float[Equalizer.Count];
        for (int b = 0; b < eq.Length; b++)
        {
            float now = Math.Clamp((Power(EqEdges[b], EqEdges[b + 1]) + 4.5f + Equalizer.Bands[b].Lift) / 3.5f, 0, 1);
            eq[b] = Math.Max(now, Eq[b] * 0.965f); // спад около 0,15 с, чтобы короткий звук успели увидеть и почувствовать
            steady[b] = EqSteady[b] + (now - EqSteady[b]) * (now > EqSteady[b] ? 0.006f : 0.02f);
        }
        (Eq, EqSteady) = (eq, steady);

        float flux = 0, low = 0, high = 0, bottom = 0;
        var rises = new float[Equalizer.Count];
        bool warm = ++_frames > 8;
        for (int b = 0; b < Bands; b++)
        {
            float e = Power(Edges[b], Edges[b + 1]);
            float up = Math.Max(0, e - Math.Max(_old[b], _older[b]));
            flux += up;
            rises[EqOf[b]] += up;
            if (b < 4) bottom += up / 4;
            if (b < Bands / 2) low += up; else high += up;
            if (!warm) _back[b] = e;
            Contrast[b] = Math.Max(0, e - _back[b]);
            _back[b] += (e - _back[b]) * (e > _back[b] ? 0.012f : 0.05f);
            _older[b] = _old[b];
            _old[b] = e;
        }
        flux /= Bands;
        _sinceOnset += FrameSeconds;
        // Глухой удар меняет всего несколько нижних полос и в общем среднем теряется, поэтому низ считается отдельно.
        bool sharp = flux > 0.22f + 2.2f * _flux, deep = bottom > 0.6f + 2.2f * _lowFlux && bass > _slow + 0.1f;
        float rise = Math.Max(flux, deep ? bottom * 0.45f : 0);
        // Сразу после одного начала другое засчитывается, только если оно заметно сильнее.
        bool onset = warm && (sharp || deep) && Level > 0.06f && (_sinceOnset > 0.07f || _sinceOnset > 0.015f && rise > 1.6f * _lastFlux);
        _flux += (flux - _flux) * 0.05f;
        _lowFlux += (bottom - _lowFlux) * 0.05f;
        // Первый кадр ловит только край удара, поэтому ждём ещё один (5 мс) и берём силу по большему.
        float ready = _pending > 0 ? Math.Max(_pending, rise) : 0;
        if (ready > 0)
        {
            float all = Math.Max(1e-6f, rises.Sum() + _rise.Sum());
            Shares = rises.Zip(_rise, (x, y) => (x + y) / all).ToArray();
        }
        _rise = rises;
        _pending = 0;
        if (onset) (_sinceOnset, _lastFlux) = (0, rise);
        if (onset && ready == 0) _pending = rise;
        float total = MathF.Sqrt(sumL) + MathF.Sqrt(sumR);
        return new(ready > 0, Math.Clamp(ready * 0.8f, 0, 1) * MathF.Sqrt(Level), high / Math.Max(low + high, 1e-3f),
            total < 1e-6f ? 0 : (MathF.Sqrt(sumR) - MathF.Sqrt(sumL)) / total);
    }

    private static int[] MakeEdges()
    {
        // От 40 Гц до 14 кГц, полосы расширяются вверх, как в слухе. Каждая не уже одного отсчёта спектра.
        static float Mel(float hz) => 2595 * MathF.Log10(1 + hz / 700);
        static float Hz(float mel) => 700 * (MathF.Pow(10, mel / 2595) - 1);
        var e = new int[Bands + 1];
        float from = Mel(40), to = Mel(14000);
        for (int i = 0; i <= Bands; i++)
        {
            int bin = (int)MathF.Round(Hz(from + (to - from) * i / Bands) * Fft / 48000f);
            e[i] = i == 0 ? bin : Math.Max(bin, e[i - 1] + 1);
        }
        return e;
    }
}

/// <summary>
/// Узнаёт голос по высоте тона: гласные повторяются 80-400 раз в секунду и тянутся, а шаг или звон гаснет раньше,
/// чем счёт успевает вырасти. Слов не разбирает и ничего не сохраняет.
/// </summary>
public sealed class VoiceDetector
{
    private const int Step = 8, Rate = 48000 / Step, Shortest = Rate / 400, Longest = Rate / 80, Span = 150;
    private const float Quiet = 4e-4f;
    private readonly float[] _x = new float[Span + Longest];
    private float _low1, _low2, _base;
    private readonly float[] _energies = new float[5];
    private int _skip, _at;

    public float Score { get; private set; }

    public void Add(float s)
    {
        _low1 += (s - _low1) * 0.12f; // около 1 кГц
        _low2 += (_low1 - _low2) * 0.12f;
        _base += (_low2 - _base) * 0.013f; // ниже 100 Гц моторы и взрывы, не голос
        if (++_skip < Step) return;
        _skip = 0;
        Array.Copy(_x, 1, _x, 0, _x.Length - 1);
        _x[^1] = _low2 - _base;
    }

    /// <summary>Вызывается раз в кадр. reference это громкость игры: слишком тихое не считается голосом.</summary>
    public void Next(float reference)
    {
        var now = _x.AsSpan(Longest, Span);
        float energy = Dot(now, now), best = 0;
        // Удар и звон за 25 мс заметно затихают, а гласная держится.
        float before = _energies[_at];
        _energies[_at] = energy;
        _at = (_at + 1) % _energies.Length;
        if (energy / Span > reference * reference * Quiet && energy > before * 0.6f)
        {
            // Нужна вершина: у баса мотора сходство просто плавно меняется, своей высоты в этих пределах у него нет.
            float older = 1, old = 1;
            for (int lag = Shortest; lag <= Longest; lag++)
            {
                var then = _x.AsSpan(Longest - lag, Span);
                float same = Dot(now, then) / MathF.Sqrt(energy * Dot(then, then) + 1e-12f);
                if (old > older && old >= same) best = Math.Max(best, old);
                (older, old) = (old, same);
            }
        }
        float raw = Math.Clamp((best - 0.6f) / 0.3f, 0, 1);
        // Растёт за 30 мс, держится около 0,4 с: этого хватает на согласные между гласными.
        Score += (raw - Score) * SoundAnalyzer.FrameSeconds / (raw > Score ? 0.03f : 0.4f);
    }

    private static float Dot(ReadOnlySpan<float> a, ReadOnlySpan<float> b)
    {
        float s = 0;
        for (int i = 0; i < a.Length; i++) s += a[i] * b[i];
        return s;
    }
}

/// <summary>Сравнивает последние 64 мс звука с отпечатками. Сходство от -1 до 1, одинаковый звук даёт около 1.</summary>
public sealed class SoundMatcher
{
    private const int Size = SoundAnalyzer.Length * SoundAnalyzer.Bands;
    private const float Scale = 50; // единиц байта на десятикратную разницу в энергии
    private const float Refractory = 0.35f;

    private readonly (SoundEvent Event, float[][] Prints)[] _events;
    private readonly float[] _ring = new float[Size], _now = new float[Size];
    private readonly float[] _quietUntil;
    private int _at;
    private float _time;

    public SoundMatcher(IEnumerable<SoundEvent> events)
    {
        _events = events.Select(e => (e, Shifts(Common(e.Samples.Select(Decode).OfType<float[]>().ToArray())).ToArray())).ToArray();
        _quietUntil = new float[_events.Length];
    }

    /// <summary>Добавляет кадр и ищет самое похожее событие. threshold говорит, какой порог нужен событию прямо сейчас.</summary>
    public (SoundEvent Event, float Score)? Next(float[] contrast, Func<SoundEvent, float> threshold)
    {
        _time += SoundAnalyzer.FrameSeconds;
        contrast.CopyTo(_ring, _at * SoundAnalyzer.Bands);
        _at = (_at + 1) % SoundAnalyzer.Length;
        if (_events.Length == 0) return null;
        for (int t = 0; t < SoundAnalyzer.Length; t++)
            Array.Copy(_ring, (_at + t) % SoundAnalyzer.Length * SoundAnalyzer.Bands, _now, t * SoundAnalyzer.Bands, SoundAnalyzer.Bands);
        if (!Normalize(_now)) return null;

        int best = -1;
        float score = 0;
        for (int i = 0; i < _events.Length; i++)
        {
            float s = -1;
            foreach (var p in _events[i].Prints) s = Math.Max(s, Dot(_now, p));
            if (s <= score || _time < _quietUntil[i] || s < threshold(_events[i].Event)) continue;
            (best, score) = (i, s);
        }
        if (best < 0) return null;
        _quietUntil[best] = _time + Refractory;
        return (_events[best].Event, score);
    }

    private static float Dot(float[] a, float[] b)
    {
        int n = System.Numerics.Vector<float>.Count, i = 0;
        var sum = System.Numerics.Vector<float>.Zero;
        for (; i <= Size - n; i += n) sum += new System.Numerics.Vector<float>(a, i) * new System.Numerics.Vector<float>(b, i);
        float s = System.Numerics.Vector.Sum(sum);
        for (; i < Size; i++) s += a[i] * b[i];
        return s;
    }

    public static string Encode(ReadOnlySpan<float> print)
    {
        var bytes = new byte[Size];
        for (int i = 0; i < Size; i++) bytes[i] = (byte)Math.Clamp(print[i] * Scale, 0, 255);
        return Convert.ToBase64String(bytes);
    }

    public static bool IsValid(string? print) => print is not null && Decode(print) is not null;

    private static float[]? Decode(string text)
    {
        var bytes = new byte[Size + 3];
        if (!Convert.TryFromBase64String(text, bytes, out int n) || n != Size) return null;
        var p = new float[Size];
        for (int i = 0; i < Size; i++) p[i] = bytes[i] / Scale;
        return Normalize([.. p]) ? p : null;
    }

    /// <summary>
    /// Общее из нескольких примеров. В бою поверх нужного звука всегда звучит что-то ещё, но каждый раз разное:
    /// берём в каждой точке наименьшее значение, и случайное уходит. Примеры сначала сдвигаются по времени друг к другу.
    /// </summary>
    private static float[] Common(float[][] samples)
    {
        if (samples.Length == 0) return new float[Size];
        var unit = samples.Select(Unit).ToArray();
        if (samples.Length == 1) return unit[0];
        // Опорный пример: самый похожий на все остальные.
        var anchor = unit.MaxBy(s => unit.Sum(o => Dot(s, o)))!;
        var aligned = samples.Select(s => Enumerable.Range(-3, 7).Select(d => Delay(s, d)).MaxBy(x => Dot(Unit(x), anchor))!).ToArray();
        var common = new float[Size];
        for (int i = 0; i < Size; i++) common[i] = aligned.Min(s => s[i]);
        return Normalize(common) ? common : anchor;
    }

    private static float[] Unit(float[] p)
    {
        float[] copy = [.. p];
        Normalize(copy);
        return copy;
    }

    private static float[] Delay(float[] p, int frames)
    {
        var s = new float[Size];
        for (int t = 0; t < SoundAnalyzer.Length; t++)
            Array.Copy(p, Math.Clamp(t - frames, 0, SoundAnalyzer.Length - 1) * SoundAnalyzer.Bands, s, t * SoundAnalyzer.Bands, SoundAnalyzer.Bands);
        return s;
    }

    /// <summary>Игры слегка меняют высоту одного и того же звука, поэтому пробуем и сдвиг на полосу вверх и вниз.</summary>
    private static IEnumerable<float[]> Shifts(float[] p)
    {
        yield return p;
        foreach (int d in new[] { -1, 1 })
        {
            var s = new float[Size];
            for (int t = 0; t < SoundAnalyzer.Length; t++)
                for (int b = 0; b < SoundAnalyzer.Bands; b++)
                    s[t * SoundAnalyzer.Bands + b] = p[t * SoundAnalyzer.Bands + Math.Clamp(b + d, 0, SoundAnalyzer.Bands - 1)];
            if (Normalize(s)) yield return s;
        }
    }

    /// <summary>Вычитает среднее и приводит к единичной длине. false = тишина или ровный шум, сравнивать нечего.</summary>
    private static bool Normalize(float[] p)
    {
        float mean = 0, sum = 0;
        foreach (var x in p) mean += x;
        mean /= Size;
        for (int i = 0; i < Size; i++) { p[i] -= mean; sum += p[i] * p[i]; }
        if (sum < Size * 0.01f) return false;
        float k = 1 / MathF.Sqrt(sum);
        for (int i = 0; i < Size; i++) p[i] *= k;
        return true;
    }
}
