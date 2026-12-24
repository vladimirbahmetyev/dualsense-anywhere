using NAudio.Dsp;

namespace Lab;

/// <summary>
/// Находит шаги под музыкой. Шаг это миг, когда сразу много узких частот вздрагивают в центре стереокартины:
/// музыка тянется по отдельным частотам и разведена по сторонам, поэтому не мешает, даже если она в десять раз громче.
/// Подобрано по записи бега в игре.
/// </summary>
public sealed class StepDetector
{
    private const int Size = 512, Power = 9, Hop = 128, History = 18; // помнит 48 мс
    private const int From = 2, To = 96; // 190 Гц - 9 кГц
    private const float HopSeconds = Hop / 48000f, Refractory = 0.12f;
    private static readonly float[] Window = Enumerable.Range(0, Size).Select(i => 0.5f - 0.5f * MathF.Cos(MathF.Tau * i / Size)).ToArray();

    private readonly float[] _left = new float[Size], _right = new float[Size];
    private readonly Complex[] _a = new Complex[Size];
    private readonly float[,] _past = new float[To, History];
    private readonly float[] _sorted = new float[History];
    private int _fill, _at, _seen;
    private float _usual = 0.06f, _previous, _older, _last, _since = 1;

    /// <summary>Скармливает один отсчёт. Возвращает, во сколько раз всплеск сильнее обычного, или 0.</summary>
    public float Add(float left, float right)
    {
        _left[Size - Hop + _fill] = left;
        _right[Size - Hop + _fill] = right;
        if (++_fill < Hop) return 0;
        _fill = 0;
        float found = Next(Novelty());
        Array.Copy(_left, Hop, _left, 0, Size - Hop);
        Array.Copy(_right, Hop, _right, 0, Size - Hop);
        return found;
    }

    /// <summary>Средний рост узких частот центра над тем, что звучало последние 48 мс.</summary>
    private float Novelty()
    {
        for (int i = 0; i < Size; i++)
        {
            _a[i].X = (_left[i] + _right[i]) / 2 * Window[i]; // центр
            _a[i].Y = (_left[i] - _right[i]) / 2 * Window[i]; // стороны
        }
        FastFourierTransform.FFT(true, Power, _a);
        float sum = 0;
        for (int i = From; i < To; i++)
        {
            var p = _a[i]; var n = _a[Size - i];
            float mr = (p.X + n.X) / 2, mi = (p.Y - n.Y) / 2, sr = (p.Y + n.Y) / 2, si = (n.X - p.X) / 2;
            float middle = MathF.Log10(mr * mr + mi * mi + 1e-11f), sides = MathF.Log10(sr * sr + si * si + 1e-11f);
            for (int k = 0; k < History; k++) _sorted[k] = _past[i, k];
            Array.Sort(_sorted);
            if (sides <= middle) sum += Math.Clamp(middle - _sorted[History * 3 / 4], 0, 1.5f);
            _past[i, _at] = middle;
        }
        _at = (_at + 1) % History;
        return ++_seen <= History ? 0 : sum / (To - From);
    }

    /// <summary>Ждёт вершину всплеска, поэтому отвечает на 2,7 мс позже.</summary>
    private float Next(float now)
    {
        _since += HopSeconds;
        float found = 0;
        if (_previous > _older && _previous >= now && _previous > 0.12f)
        {
            found = _previous / _usual;
            // Сразу после одного всплеска другой засчитываем, только если он заметно сильнее.
            if (_since < Refractory && found < _last * 1.3f) found = 0;
        }
        // Обычный уровень меняется медленно, и сам всплеск его почти не поднимает.
        _usual = Math.Max(0.03f, _usual + (Math.Min(now, _usual * 2) - _usual) * 0.004f);
        (_older, _previous) = (_previous, now);
        return found;
    }

    /// <summary>Шаг засчитан: ближайшие 0,12 с другой не ждём.</summary>
    public void Accept(float excess) => (_since, _last) = (0, excess);
}

/// <summary>Шаги идут ровно, а слоги и случайные стуки нет. Считает, сколько раз подряд повторился один и тот же промежуток.</summary>
public sealed class StepRhythm
{
    private const float Shortest = 0.2f, Longest = 0.75f;
    private readonly List<float> _times = [];

    /// <summary>Уверенность 0-1: 0 для одиночного звука, 1, когда промежуток повторился трижды.</summary>
    public float Next(float time)
    {
        _times.RemoveAll(t => time - t > 3 * Longest + 0.3f);
        int best = 0;
        foreach (var first in _times)
        {
            float gap = time - first, from = first;
            if (gap is < Shortest or > Longest) continue;
            int count = 0;
            while (count < 2 && _times.Exists(t => Math.Abs(from - gap - t) < 0.02f + 0.05f * gap))
            {
                from = _times.MinBy(t => Math.Abs(from - gap - t));
                count++;
            }
            best = Math.Max(best, count);
        }
        _times.Add(time);
        return best / 2f;
    }
}

/// <summary>
/// Убирает отставание вибрации от шага: когда ритм пойман, толкает заранее, а услышанные шаги только поправляют темп.
/// Время шагов считается по звуку, время толчков по вибрации, поэтому разница часов подстраивается на каждом шаге.
/// </summary>
public sealed class StepPredictor
{
    private const int MaxMisses = 2;
    private readonly List<float> _gaps = [];
    private float _offset = float.NaN, _heard = float.NaN, _expected = float.NaN, _fired = float.NegativeInfinity, _playedFor = float.NegativeInfinity;
    private int _misses;

    /// <summary>Промежуток между шагами, 0, если ритма ещё нет.</summary>
    public float Period { get; private set; }

    /// <summary>Услышан шаг. true = толкнуть сейчас, false = этот шаг уже отыгран заранее.</summary>
    /// <param name="now">Время по часам вибрации.</param>
    /// <param name="sound">Время шага по часам звука.</param>
    /// <param name="sure">Шаг встал в ритм.</param>
    public bool Heard(float now, float sound, bool sure)
    {
        float offset = now - sound;
        // Звук приходит порциями, поэтому разницу часов сглаживаем. Большой скачок значит, что звук прерывался.
        _offset = float.IsNaN(_offset) || Math.Abs(offset - _offset) > 0.06f ? offset : _offset + (offset - _offset) * 0.25f;
        float gap = sound - _heard, at = sound + _offset;
        if (Period > 0 && Math.Abs(gap - 2 * Period) < 0.12f * Period) gap /= 2; // один шаг не расслышали
        bool played = Math.Abs(at - _playedFor) < 0.1f;
        if (sure && gap is > 0.2f and < 0.75f)
        {
            _gaps.Add(gap);
            if (_gaps.Count > 4) _gaps.RemoveAt(0);
            Period = _gaps.Order().ElementAt(_gaps.Count / 2);
            _misses = 0;
            _expected = at + Period;
        }
        else if (Period > 0 && !sure) return !played; // посторонний стук темп не сбивает
        _heard = sound;
        if (!played) (_fired, _playedFor) = (now, at);
        return !played;
    }

    /// <summary>Пора ли толкнуть заранее. lead это опережение в секундах.</summary>
    public bool Due(float now, float lead)
    {
        if (float.IsNaN(_expected) || lead <= 0 || now < _expected - lead) return false;
        bool fire = now - _fired > 0.15f;
        if (++_misses > MaxMisses) { Stop(); return false; } // шагов больше не слышно
        if (fire) (_fired, _playedFor) = (now, _expected);
        _expected += Period;
        return fire;
    }

    public void Stop() { _expected = float.NaN; _gaps.Clear(); Period = 0; _misses = 0; }
}

/// <summary>
/// Отличает галоп от бега. У бега промежутки одинаковые, а копыта стучат парами: короткий промежуток, длинный, и снова.
/// В записи верховой езды это около 225 и 375 мс, рисунок повторяется каждые 600 мс.
/// </summary>
/// <param name="hinted">
/// Нажата кнопка транспорта, поэтому хватает двух пар и одного целого промежутка, где второй удар не расслышан.
/// Без подсказки такое мягкое правило находит галоп в речи.
/// </param>
public sealed class GallopDetector(bool hinted = false)
{
    public const float Weakest = 4;
    private readonly float _least = hinted ? Weakest : 5; // тише этого в музыке слишком много случайных стуков
    private readonly List<float> _times = [];
    private readonly List<(float Time, float Sum)> _pairs = [];
    private readonly List<(float Time, float Sum)> _whole = [];
    private float _confirmed = float.NegativeInfinity;

    /// <summary>Длина рисунка в секундах или 0, если это не галоп.</summary>
    public float Period { get; private set; }

    public float Next(float time, float excess = 9)
    {
        if (excess <= _least) return Period;
        _times.Add(time);
        if (_times.Count > 3) _times.RemoveAt(0);
        _pairs.RemoveAll(p => time - p.Time > 4);
        _whole.RemoveAll(p => time - p.Time > 4);
        if (hinted && _times.Count > 1 && time - _times[^2] is > 0.45f and < 0.8f and var whole)
        {
            _whole.Add((time, whole));
            Confirm(time, whole);
        }
        if (_times.Count == 3)
        {
            float a = _times[1] - _times[0], b = _times[2] - _times[1], sum = a + b;
            if (sum is > 0.45f and < 0.8f && Math.Min(a, b) > 0.13f && Math.Min(a, b) < 0.75f * Math.Max(a, b))
            {
                _pairs.Add((time, sum));
                Confirm(time, sum);
            }
        }
        if (time - _confirmed > 2.5f) Period = 0;
        return Period;
    }

    /// <summary>Рисунок должен повториться трижды.</summary>
    private void Confirm(float time, float sum)
    {
        bool Same((float Time, float Sum) p) => Math.Abs(p.Sum - sum) < 0.07f * sum;
        var pairs = _pairs.Where(Same).Select(p => p.Sum).Order().ToArray();
        if (pairs.Length < 2 || pairs.Length + _whole.Count(Same) < 3) return;
        (Period, _confirmed) = (pairs[pairs.Length / 2], time);
    }
}

/// <summary>
/// Опережение для неровного рисунка: каждый услышанный удар обещает такой же через один период.
/// Обещание даёт только услышанный удар, поэтому после остановки лишнего остаётся не больше одного рисунка.
/// </summary>
public sealed class PatternPredictor
{
    private const float Near = 0.08f;
    private readonly List<float> _heard = [], _promised = [], _played = [];
    private float _offset = float.NaN;

    /// <summary>Услышан удар. true = толкнуть сейчас, false = он уже отыгран заранее.</summary>
    public bool Heard(float now, float sound, float period)
    {
        float offset = now - sound;
        _offset = float.IsNaN(_offset) || Math.Abs(offset - _offset) > 0.06f ? offset : _offset + (offset - _offset) * 0.25f;
        float at = sound + _offset;
        _heard.RemoveAll(t => at - t > 2);
        _played.RemoveAll(t => at - t > 2);
        if (period > 0 && _heard.Exists(t => Math.Abs(at - period - t) < Near))
        {
            _promised.RemoveAll(t => Math.Abs(t - at - period) < Near);
            _promised.Add(at + period);
        }
        _heard.Add(at);
        _promised.RemoveAll(t => Math.Abs(t - at) < Near);
        if (_played.Exists(t => Math.Abs(t - at) < Near)) return false;
        _played.Add(at);
        return true;
    }

    public bool Due(float now, float lead)
    {
        int i = lead > 0 ? _promised.FindIndex(t => now >= t - lead) : -1;
        if (i < 0) return false;
        float at = _promised[i];
        _promised.RemoveAt(i);
        if (_played.Exists(t => Math.Abs(t - at) < Near)) return false;
        _played.Add(at);
        return true;
    }

    public void Stop() => _promised.Clear();
}
