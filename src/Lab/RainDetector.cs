namespace Lab;

/// <summary>
/// Узнаёт дождь по шороху на 7-14 кГц. Он ровный по частотам и почти не меняется секундами, а музыка, шаги и голос
/// заполняют эти частоты неровно и с паузами. Смотрим только на самые тихие кадры, чтобы удары поверх дождя не мешали.
/// Подобрано по записи, где дождь идёт и заканчивается. Водопад и сильный ветер звучат так же, их не отличить.
/// </summary>
public sealed class RainDetector
{
    private const int Frames = 94, Quiet = Frames / 3, Blocks = 6; // блок 0,5 с, решение по трём секундам
    private readonly int _from, _to, _lowFrom, _lowTo;
    private readonly float[][] _spectra;
    private readonly float[] _high = new float[Frames], _low = new float[Frames];
    private readonly int[] _order = new int[Frames];
    private readonly Queue<(float[] Spectrum, float High, float Low)> _blocks = [];
    private int _at;
    private bool _on;
    private int _streak;
    private float _floor, _unsure; // громкость шороха, пока идёт дождь, и сколько секунд он ничем не подтверждён

    /// <summary>0, если дождя нет, иначе его сила до 1.</summary>
    public float Level { get; private set; }
    public float Flat { get; private set; }
    /// <summary>Насколько шорох тише средних частот и насколько он гуляет за три секунды, в децибелах.</summary>
    public float Ratio { get; private set; }
    public float Spread { get; private set; }
    /// <summary>
    /// Громкость шороха относительно громкости игры, в децибелах. Дождь около -76, фоновый шум игры без дождя от -87 до -95.
    /// Этот шум к тому же ровнее дождя: 0,82-0,89 против 0,54-0,68.
    /// </summary>
    public float Loud { get; private set; }
    public const float Quietest = -86;

    public RainDetector(Func<float, int> bin)
    {
        (_from, _to, _lowFrom, _lowTo) = (bin(7000), bin(14000), bin(1000), bin(3000));
        _spectra = Enumerable.Range(0, Frames).Select(_ => new float[_to - _from]).ToArray();
    }

    /// <summary>Один кадр. power возвращает энергию отсчёта спектра.</summary>
    /// <param name="reference">Громкость игры.</param>
    public void Next(Func<int, float> power, float reference)
    {
        var s = _spectra[_at];
        float high = 0, low = 0;
        for (int i = _from; i < _to; i++) high += s[i - _from] = power(i);
        for (int i = _lowFrom; i < _lowTo; i++) low += power(i);
        (_high[_at], _low[_at]) = (high / (_to - _from), low / (_lowTo - _lowFrom));
        if (++_at < Frames) return;
        _at = 0;
        Block(20 * MathF.Log10(reference));
    }

    private void Block(float reference)
    {
        for (int i = 0; i < Frames; i++) _order[i] = i;
        Array.Sort(_order, (a, b) => _high[a].CompareTo(_high[b]));
        var mean = new float[_to - _from];
        float high = 0;
        foreach (int f in _order.AsSpan(0, Quiet))
        {
            high += _high[f] / Quiet;
            for (int i = 0; i < mean.Length; i++) mean[i] += _spectra[f][i] / Quiet;
        }
        Array.Sort(_low);
        _blocks.Enqueue((mean, Db(high), Db(_low[Frames / 10])));
        if (_blocks.Count > Blocks) _blocks.Dequeue();
        if (_blocks.Count < Blocks) return;

        // Речь и музыка поверх дождя портят отдельные блоки, поэтому судим по самым тихим.
        var calm = _blocks.OrderBy(b => b.High).Take(Blocks - 2).ToArray();
        double log = 0, sum = 0;
        for (int i = 0; i < mean.Length; i++)
        {
            double v = calm.Average(b => b.Spectrum[i]) + 1e-16;
            log += Math.Log(v) / mean.Length;
            sum += v / mean.Length;
        }
        float level = calm.Average(b => b.High);
        Flat = (float)(Math.Exp(log) / sum);
        Ratio = level - calm.Min(b => b.Low);
        Spread = calm[^1].High - calm[0].High;
        bool sure = level - reference > Quietest && Flat is > 0.49f and < 0.75f && Ratio > -25 && Spread < 5;
        _streak = sure ? _streak + 1 : 0;
        if (sure && (_on || _streak >= 4)) // ещё две секунды сверху: лучше позже, чем зря
        {
            Loud = level - reference;
            _floor = _on ? _floor + (level - _floor) * 0.2f : level;
            (_on, _unsure) = (true, 0);
        }
        else if (_on)
        {
            // Другие звуки шорох только заглушают. Если стало тише, чем при дожде, значит он кончился.
            _unsure += Frames * SoundAnalyzer.FrameSeconds;
            _on = _blocks.TakeLast(4).Min(b => b.High) > _floor - 5 && _unsure < 20;
        }
        if (!_on) Level = 0;
        else if (sure) Level = Math.Clamp((Ratio + 30) / 15, 0.3f, 1);
    }

    private static float Db(float v) => 10 * MathF.Log10(v + 1e-16f);
}
