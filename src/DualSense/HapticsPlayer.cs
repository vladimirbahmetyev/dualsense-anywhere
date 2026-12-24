using System.Diagnostics;
using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace DualSense;

/// <summary>Источник точной хаптики: пишет волну отдельно для левой и правой рукоятки.</summary>
public abstract class HapticVoice
{
    public const int SampleRate = 48000;
    public volatile bool Done;
    /// <summary>Прибавляет свой сигнал к буферам, значения примерно от -1 до 1.</summary>
    public abstract void Render(Span<float> left, Span<float> right);

    private float _peak;
    /// <summary>Наибольшая громкость с прошлого вызова: видно, какая волна сейчас звучит.</summary>
    public float TakePeak() => Interlocked.Exchange(ref _peak, 0);

    /// <summary>Складывает волны и запоминает громкость каждой. one это рабочий буфер вдвое длиннее left.</summary>
    public static void Mix(ReadOnlySpan<HapticVoice> voices, Span<float> left, Span<float> right, Span<float> one)
    {
        var l = one[..left.Length];
        var r = one.Slice(left.Length, left.Length);
        foreach (var v in voices)
        {
            if (v.Done) continue;
            l.Clear();
            r.Clear();
            v.Render(l, r);
            float peak = 0;
            for (int i = 0; i < l.Length; i++)
            {
                left[i] += l[i];
                right[i] += r[i];
                peak = MathF.Max(peak, MathF.Max(MathF.Abs(l[i]), MathF.Abs(r[i])));
            }
            if (peak > Volatile.Read(ref v._peak)) Volatile.Write(ref v._peak, peak);
        }
    }
}

/// <summary>
/// Точная хаптика по USB. DualSense виден в Windows как 4-канальный выход: каналы 1-2 звук,
/// каналы 3-4 левый и правый вибромотор. В звуковые каналы здесь всегда идёт тишина.
/// Отключённое в Windows устройство класс не включает, а только сообщает об этом.
/// </summary>
public sealed class HapticsPlayer : IWaveProvider, IDisposable
{
    /// <summary>Сколько звука держим наготове. Windows забирает его порциями по 10 мс, поэтому меньше нельзя.</summary>
    public const int QueueFrames = HapticVoice.SampleRate / 100;
    private const int MaxLate = 5;

    private volatile HapticVoice[] _voices = [];
    private int _buffer, _late, _thread;
    private long _lastRead;
    private MMDevice? _device;
    private WasapiOut? _out;
    private float[] _left = [], _right = [], _one = [];

    public WaveFormat WaveFormat { get; private set; } = WaveFormat.CreateIeeeFloatWaveFormat(HapticVoice.SampleRate, 4);
    public bool Available { get; private set; }
    public string Status { get; private set; } = "";
    public float LevelLeft { get; private set; }
    public float LevelRight { get; private set; }

    /// <summary>Перепроверяет аудиоустройство геймпада. Вызывать из одного потока с SetVoices.</summary>
    public void Refresh()
    {
        if (_out is { PlaybackState: PlaybackState.Playing }) return;
        // Полный поиск занимает сотни миллисекунд и держит системные ресурсы до сборки мусора. Пока устройство на месте, он не нужен.
        if (_out is null && Available && StillActive()) return;
        Close();
        Available = false;
        try
        {
            using var all = new MMDeviceEnumerator();
            var states = DeviceState.Active | DeviceState.Disabled;
            var device = all.EnumerateAudioEndPoints(DataFlow.Render, states)
                .Where(d => NameOf(d).Contains("DualSense", StringComparison.OrdinalIgnoreCase))
                .OrderBy(d => d.State == DeviceState.Active ? 0 : 1).FirstOrDefault();
            if (device is null) { Status = "Аудиоустройство DualSense не найдено"; return; }
            if (device.State != DeviceState.Active)
            {
                Status = "Аудиоустройство DualSense отключено в Windows";
                return;
            }
            using var client = device.AudioClient;
            var format = client.MixFormat;
            if (format.Channels < 4 || format.SampleRate != HapticVoice.SampleRate || format.BitsPerSample != 32)
            {
                Status = $"Нужен формат 4 канала, 48 кГц, а сейчас {format.Channels} кан., {format.SampleRate} Гц";
                return;
            }
            _device = device;
            WaveFormat = format;
            Available = true;
            Status = "Готова";
        }
        catch (Exception e) { Status = "Ошибка аудио: " + e.Message; }
    }

    private bool StillActive()
    {
        try { return _device?.State == DeviceState.Active; } catch { return false; }
    }

    private static string NameOf(MMDevice d)
    {
        try { return d.FriendlyName; } catch { return ""; }
    }

    public void SetVoices(HapticVoice[] voices)
    {
        _voices = voices;
        try
        {
            if (voices.Length > 0 && _out is null && _device is not null)
            {
                (_buffer, _late, _thread, _lastRead) = (0, 0, 0, 0);
                _out = new WasapiOut(_device, AudioClientShareMode.Shared, true, 20);
                _out.PlaybackStopped += (_, e) => { if (e.Exception is { } x) Status = "Ошибка аудио: " + x.Message; };
                _out.Init(this);
                _out.Play();
            }
            else if (voices.Length == 0) CloseOutput();
        }
        catch (Exception e)
        {
            CloseOutput();
            Available = false;
            Status = "Ошибка аудио: " + e.Message;
        }
    }

    /// <summary>
    /// Windows выдаёт буфер на 22 мс, даже если просить меньше, и заполненный целиком он весь становится задержкой.
    /// Поэтому дописываем только до QueueFrames. free это свободное место, buffer это весь буфер.
    /// </summary>
    public static int FramesToWrite(int free, int buffer, bool full) =>
        full ? free : Math.Clamp(QueueFrames - (buffer - free), 1, free); // ноль NAudio понял бы как конец звука

    /// <summary>Если поток несколько раз не успел вовремя, возвращаемся к полному буферу: лучше задержка, чем рваная вибрация.</summary>
    private bool Struggling()
    {
        long now = Stopwatch.GetTimestamp();
        if (_lastRead != 0 && Stopwatch.GetElapsedTime(_lastRead, now).TotalMilliseconds > 19) _late++;
        _lastRead = now;
        return _late > MaxLate;
    }

    [DllImport("avrt.dll", CharSet = CharSet.Unicode)] private static extern IntPtr AvSetMmThreadCharacteristics(string task, ref uint index);

    public int Read(byte[] buffer, int offset, int count)
    {
        int channels = WaveFormat.Channels, frames = count / (4 * channels);
        if (_buffer == 0) _buffer = frames; // первый раз буфер пуст и предлагается целиком
        if (_thread != Environment.CurrentManagedThreadId)
        {
            _thread = Environment.CurrentManagedThreadId;
            // Просим Windows не задерживать его, когда процессор занят игрой.
            uint index = 0;
            AvSetMmThreadCharacteristics("Pro Audio", ref index);
        }
        if (frames == 0) return 0;
        frames = FramesToWrite(frames, _buffer, Struggling());
        if (_left.Length < frames) { _left = new float[frames]; _right = new float[frames]; _one = new float[frames * 2]; }
        var l = _left.AsSpan(0, frames);
        var r = _right.AsSpan(0, frames);
        l.Clear();
        r.Clear();
        HapticVoice.Mix(_voices, l, r, _one);

        var output = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, float>(buffer.AsSpan(offset, frames * channels * 4));
        output.Clear();
        float peakL = 0, peakR = 0;
        for (int i = 0; i < frames; i++)
        {
            float a = MathF.Tanh(l[i]), b = MathF.Tanh(r[i]); // мягкое ограничение при наложении эффектов
            output[i * channels + 2] = a;
            output[i * channels + 3] = b;
            peakL = MathF.Max(peakL, MathF.Abs(a));
            peakR = MathF.Max(peakR, MathF.Abs(b));
        }
        LevelLeft = peakL;
        LevelRight = peakR;
        return frames * channels * 4;
    }

    private void CloseOutput()
    {
        try { _out?.Dispose(); } catch { /* устройство могли выдернуть */ }
        _out = null;
        LevelLeft = LevelRight = 0;
    }

    private void Close()
    {
        CloseOutput();
        _device?.Dispose();
        _device = null;
    }

    public void Dispose() => Close();
}
