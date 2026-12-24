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
}

/// <summary>
/// Точная хаптика по USB. DualSense виден в Windows как 4-канальный выход: каналы 1-2 звук,
/// каналы 3-4 левый и правый вибромотор. В звуковые каналы здесь всегда идёт тишина.
/// Отключённое в Windows устройство класс не включает, а только сообщает об этом.
/// </summary>
public sealed class HapticsPlayer : IWaveProvider, IDisposable
{
    private volatile HapticVoice[] _voices = [];
    private MMDevice? _device;
    private WasapiOut? _out;
    private float[] _left = [], _right = [];

    public WaveFormat WaveFormat { get; private set; } = WaveFormat.CreateIeeeFloatWaveFormat(HapticVoice.SampleRate, 4);
    public bool Available { get; private set; }
    public string Status { get; private set; } = "";
    public float LevelLeft { get; private set; }
    public float LevelRight { get; private set; }

    /// <summary>Перепроверяет аудиоустройство геймпада. Вызывать из одного потока с SetVoices.</summary>
    public void Refresh()
    {
        if (_out is { PlaybackState: PlaybackState.Playing }) return;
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
            var format = device.AudioClient.MixFormat;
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

    public int Read(byte[] buffer, int offset, int count)
    {
        int channels = WaveFormat.Channels, frames = count / (4 * channels);
        if (_left.Length < frames) { _left = new float[frames]; _right = new float[frames]; }
        var l = _left.AsSpan(0, frames);
        var r = _right.AsSpan(0, frames);
        l.Clear();
        r.Clear();
        foreach (var v in _voices) if (!v.Done) v.Render(l, r);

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
