using System.Text.Json;
using DualSense;
using NAudio.Wave;

namespace Lab;

/// <summary>
/// Пишет бой на одну шкалу времени: звук игры в audio.wav, кнопки, вибрацию и отметки в signals.jsonl.
/// Файлы остаются на этом компьютере.
/// </summary>
public sealed class SoundRecorder : IDisposable
{
    public const string AudioFile = "audio.wav", SignalFile = "signals.jsonl";
    public const int MaxSeconds = 600;
    private static readonly PadButtons[] Names = Enum.GetValues<PadButtons>().Where(b => b is not (PadButtons.L2 or PadButtons.R2 or PadButtons.Mic)).ToArray();

    private readonly object _lock = new();
    private readonly WaveFileWriter _wav;
    private readonly StreamWriter _signals;
    private long _frames;
    private string _buttons = "";
    private (byte, byte) _rumble;
    private bool _closed;

    public float Seconds => _frames / (float)ProcessAudio.SampleRate;
    public int Marks { get; private set; }
    public bool Full => Seconds >= MaxSeconds;

    public SoundRecorder(string folder)
    {
        Directory.CreateDirectory(folder);
        _signals = new StreamWriter(Path.Combine(folder, SignalFile));
        _wav = new WaveFileWriter(Path.Combine(folder, AudioFile), new WaveFormat(ProcessAudio.SampleRate, 16, 2));
    }

    /// <summary>Кнопки по именам, курки считаются нажатыми с 30 % хода.</summary>
    public static IEnumerable<string> Pressed(InputState i)
    {
        foreach (var b in Names) if ((i.Buttons & b) != 0) yield return b.ToString();
        if (i.L2 > 0.3f) yield return "L2";
        if (i.R2 > 0.3f) yield return "R2";
    }

    public void Audio(ReadOnlySpan<float> stereo)
    {
        lock (_lock)
        {
            if (_closed || Full) return;
            foreach (var x in stereo) _wav.WriteSample(Math.Clamp(x, -1, 1));
            _frames += stereo.Length / 2;
        }
    }

    public void Input(InputState i)
    {
        var now = string.Join(",", Pressed(i));
        lock (_lock) { if (now != _buttons) Write(new { t = Seconds, buttons = _buttons = now }); }
    }

    public void Rumble(byte left, byte right)
    {
        lock (_lock) { if ((left, right) != _rumble) { _rumble = (left, right); Write(new { t = Seconds, left, right }); } }
    }

    public void Mark() { lock (_lock) { Marks++; Write(new { t = Seconds, mark = true }); } }

    private void Write(object line) { if (!_closed) _signals.WriteLine(JsonSerializer.Serialize(line)); }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_closed) return;
            _closed = true;
            _wav.Dispose();
            _signals.Dispose();
        }
    }
}

/// <summary>Готовая запись: находит начала звуков перед отметками, вырезает отпечатки и проверяет, что узнаётся.</summary>
public sealed class Recording
{
    public sealed record Candidate(float Time, float Strength, string Button);
    public sealed record MarkInfo(float Time, List<Candidate> Sounds);

    private readonly string _wav;
    private readonly List<float[]> _frames = [];
    private readonly List<(float Time, string[] Buttons)> _buttons = [];

    public string Folder { get; }
    public float Seconds { get; }
    public List<MarkInfo> Marks { get; } = [];

    public Recording(string folder)
    {
        Folder = folder;
        _wav = Path.Combine(folder, SoundRecorder.AudioFile);
        var marks = new List<float>();
        foreach (var line in File.ReadLines(Path.Combine(folder, SoundRecorder.SignalFile)))
        {
            using var json = JsonDocument.Parse(line);
            float t = json.RootElement.GetProperty("t").GetSingle();
            if (json.RootElement.TryGetProperty("mark", out _)) marks.Add(t);
            if (json.RootElement.TryGetProperty("buttons", out var b)) _buttons.Add((t, b.GetString()!.Split(',', StringSplitOptions.RemoveEmptyEntries)));
        }

        var onsets = new List<Candidate>();
        var analyzer = new SoundAnalyzer();
        using var reader = new WaveFileReader(_wav);
        var samples = reader.ToSampleProvider();
        var buffer = new float[9600];
        for (int n; (n = samples.Read(buffer, 0, buffer.Length)) > 0;)
            analyzer.Process(buffer.AsSpan(0, n), f =>
            {
                float t = _frames.Count * SoundAnalyzer.FrameSeconds;
                // Два начала почти подряд это один звук на слух, оставляем более сильное.
                if (f.Onset && onsets.Count > 0 && t - onsets[^1].Time < 0.06f) { if (f.Strength > onsets[^1].Strength) onsets[^1] = new(t, f.Strength, ButtonBefore(t)); }
                else if (f.Onset) onsets.Add(new(t, f.Strength, ButtonBefore(t)));
                _frames.Add([.. analyzer.Contrast]);
            });
        Seconds = _frames.Count * SoundAnalyzer.FrameSeconds;
        // Отмечают уже после события, поэтому ищем назад. Самые заметные звуки, ближайший первым.
        foreach (var m in marks)
            Marks.Add(new(m, onsets.Where(o => o.Time > m - 2.5f && o.Time < m + 0.05f).OrderByDescending(o => o.Strength).Take(5).OrderByDescending(o => o.Time).ToList()));
    }

    /// <summary>Последняя кнопка, нажатая не раньше чем за 0,8 с до звука.</summary>
    private string ButtonBefore(float time)
    {
        string[] held = [];
        var found = "";
        foreach (var (t, now) in _buttons)
        {
            if (t > time) break;
            if (now.Except(held).LastOrDefault() is { } pressed && t > time - 0.8f) found = pressed;
            held = now;
        }
        return found != "" ? found : held.LastOrDefault() ?? "";
    }

    /// <summary>Отпечаток звука, который начинается в этот момент.</summary>
    public string? Print(float time)
    {
        int from = Math.Max(0, (int)MathF.Round(time / SoundAnalyzer.FrameSeconds) - 1);
        if (from + SoundAnalyzer.Length > _frames.Count) return null;
        var text = SoundMatcher.Encode(_frames.Skip(from).Take(SoundAnalyzer.Length).SelectMany(f => f).ToArray());
        return SoundMatcher.IsValid(text) ? text : null;
    }

    /// <summary>В какие моменты записи узнаётся звук.</summary>
    public List<float> Find(SoundEvent e, float threshold)
    {
        var matcher = new SoundMatcher([e]);
        var times = new List<float>();
        for (int i = 0; i < _frames.Count; i++)
            if (matcher.Next(_frames[i], _ => threshold) != null) times.Add((i - SoundAnalyzer.Length + 1) * SoundAnalyzer.FrameSeconds);
        return times;
    }

    /// <summary>Кусок записи для прослушивания в панели.</summary>
    public byte[] Clip(float time, float seconds = 0.9f)
    {
        using var reader = new WaveFileReader(_wav);
        int block = reader.WaveFormat.BlockAlign, rate = reader.WaveFormat.SampleRate;
        long start = Math.Clamp((long)((time - 0.15f) * rate) * block, 0, reader.Length);
        reader.Position = start;
        var data = new byte[(int)Math.Min((long)(seconds * rate) * block, reader.Length - start)];
        int n = reader.Read(data, 0, data.Length);
        using var memory = new MemoryStream();
        using (var w = new WaveFileWriter(new NAudio.Utils.IgnoreDisposeStream(memory), reader.WaveFormat)) w.Write(data, 0, n);
        return memory.ToArray();
    }
}

/// <summary>Последняя запись боя для панели. Разбор занимает секунды, поэтому делается один раз.</summary>
public sealed class RecordingLibrary(ProfileManager profiles)
{
    private readonly object _lock = new();
    private readonly string _root = Path.Combine(profiles.DataFolder, "recordings");
    private string? _loaded;

    public Recording? Current { get; private set; }

    public string NewFolder() => Path.Combine(_root, DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss"));

    public void OpenFolder()
    {
        Directory.CreateDirectory(_root);
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(_root) { UseShellExecute = true });
    }

    public object Info()
    {
        lock (_lock)
        {
            var last = Directory.Exists(_root) ? Directory.GetDirectories(_root).Order().LastOrDefault() : null;
            string? error = null;
            if (last != _loaded)
                try { Current = last is null ? null : new Recording(last); _loaded = last; }
                catch (IOException) { error = "Запись ещё идёт"; }
                catch (Exception e) when (e is FormatException or System.Text.Json.JsonException or InvalidDataException or KeyNotFoundException)
                {
                    (Current, _loaded, error) = (null, last, "Запись повреждена: " + e.Message);
                }
            var active = profiles.Items.FirstOrDefault(p => p.Id == profiles.ActiveId);
            return new
            {
                error, buttons = SoundEventRules.Buttons,
                recording = Current is null ? null : new { name = Path.GetFileName(Current.Folder), Current.Seconds, Current.Marks },
                found = Current is null || active is null ? new Dictionary<string, List<float>>() : active.Sounds.ToDictionary(s => s.Name, s => Current.Find(s, SoundEventRules.Threshold)),
            };
        }
    }
}
