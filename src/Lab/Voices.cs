using DualSense;

namespace Lab;

/// <summary>
/// Волна из коротких затухающих щелчков («зёрен»). Из них складываются капли, шаги, удары, фактура.
/// Частота зерна задаёт характер (60 Гц глухой удар, 300 Гц звонкий щелчок), pan сторону: -1 слева, 1 справа.
/// </summary>
public class GrainVoice(Action<GrainVoice, float> schedule) : HapticVoice
{
    private struct Grain { public float Phase, Step, Env, Decay, Left, Right, Cycles; }
    private const int Block = 48; // планируем раз в 1 мс
    private readonly Grain[] _grains = new Grain[64];
    private int _next, _untilSchedule;

    public Random Rng { get; } = new();
    public float Time { get; private set; }

    public void Hit(float hz, float gain, float decayMs, float pan)
    {
        var (l, r) = Pan(pan);
        _grains[_next++ % _grains.Length] = new Grain
        {
            Step = hz / SampleRate, Env = 1, Decay = MathF.Exp(-1 / (decayMs / 1000 * SampleRate)),
            Left = gain * l, Right = gain * r,
        };
    }

    /// <summary>
    /// Лёгкое касание: несколько периодов волны с плавным началом и концом. В отличие от Hit почти
    /// не содержит низких частот, поэтому ощущается как тонкий стук по корпусу, а не толчок в ладонь.
    /// </summary>
    public void Tap(float hz, float gain, int cycles, float pan)
    {
        var (l, r) = Pan(pan);
        _grains[_next++ % _grains.Length] = new Grain
        {
            Step = hz / SampleRate, Env = 1, Decay = 1, Cycles = cycles, Left = gain * l, Right = gain * r,
        };
    }

    public static (float L, float R) Pan(float pan)
    {
        float a = (Math.Clamp(pan, -1, 1) + 1) * MathF.PI / 4;
        return (MathF.Cos(a), MathF.Sin(a));
    }

    public override void Render(Span<float> left, Span<float> right)
    {
        for (int i = 0; i < left.Length; i++)
        {
            if (_untilSchedule-- <= 0)
            {
                _untilSchedule = Block - 1;
                schedule(this, (float)Block / SampleRate);
                Time += (float)Block / SampleRate;
            }
            for (int g = 0; g < _grains.Length; g++)
            {
                ref var x = ref _grains[g];
                if (x.Env < 0.001f) continue;
                float s = MathF.Sin(x.Phase * MathF.Tau) * x.Env;
                if (x.Cycles > 0)
                {
                    if (x.Phase >= x.Cycles) { x.Env = 0; continue; }
                    float window = MathF.Sin(x.Phase / x.Cycles * MathF.PI);
                    s *= window * window;
                }
                left[i] += s * x.Left;
                right[i] += s * x.Right;
                x.Phase += x.Step;
                x.Env *= x.Decay;
            }
        }
    }
}

/// <summary>Непрерывный тон. Функция раз в 1 мс возвращает частоту, громкость левой и правой стороны.</summary>
public sealed class ToneVoice(Func<float, (float Hz, float Left, float Right)> control) : HapticVoice
{
    private float _phase, _left, _right, _time, _hz, _targetL, _targetR;
    private int _until;

    public override void Render(Span<float> left, Span<float> right)
    {
        for (int i = 0; i < left.Length; i++)
        {
            if (_until-- <= 0)
            {
                _until = 47;
                (_hz, _targetL, _targetR) = control(_time);
                _time += 0.001f;
            }
            _left += (_targetL - _left) * 0.005f; // сглаживание, чтобы не щёлкало
            _right += (_targetR - _right) * 0.005f;
            _phase += _hz / SampleRate;
            if (_phase >= 1) _phase -= 1;
            float s = MathF.Sin(_phase * MathF.Tau);
            left[i] += s * _left;
            right[i] += s * _right;
        }
    }
}

/// <summary>Несколько волн вместе как один эффект.</summary>
public sealed class LayeredVoice(params HapticVoice[] layers) : HapticVoice
{
    public override void Render(Span<float> left, Span<float> right)
    {
        foreach (var l in layers) l.Render(left, right);
    }
}

/// <summary>
/// Находит начало ударов в вибрации игры. Удар это резкий рост уровня: ждём 8 мс, чтобы поймать пик,
/// и сообщаем силу. Even = оба мотора ровно одинаковы: так игры обычно шлют особые сигналы, а не удары.
/// </summary>
public sealed class HitDetector
{
    private const float Rise = 0.18f, Wait = 0.008f, Cooldown = 0.07f;
    private float _valley, _peak, _pending = -1, _since = 1;

    public bool Next(float left, float right, float dt, out float strength, out bool even)
    {
        float level = Math.Max(left, right);
        strength = 0;
        even = false;
        _since += dt;
        if (_pending >= 0)
        {
            _pending += dt;
            _peak = Math.Max(_peak, level);
            if (_pending < Wait) return false;
            _pending = -1;
            _valley = _peak;
            _since = 0;
            strength = _peak;
            even = left == right;
            return true;
        }
        _valley = Math.Min(_valley, level);
        if (level - _valley > Rise && _since > Cooldown) { _pending = 0; _peak = level; }
        return false;
    }
}
