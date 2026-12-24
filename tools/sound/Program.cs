// Отладка звука игры: что слышат детекторы и какие эффекты от этого вибрируют. Звук никуда не сохраняет.
//   history                                       что вибрировало в работающей программе
//   listen <процесс> [секунд]                     детекторы на живом звуке процесса, по умолчанию 30 с
//   replay <папка записи или wav> [эффект[:ключ=значение,...]] ...   детекторы и эффекты на записи
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using DualSense;
using Lab;
using NAudio.Wave;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
Console.OutputEncoding = Encoding.UTF8;
try
{
    switch (args)
    {
        case ["history"]: await History(); break;
        case ["listen", var name, .. var rest]: Listen(name, rest.Length > 0 ? int.Parse(rest[0]) : 30); break;
        case ["replay", var path, .. var effects]: Replay(path, effects); break;
        default:
            Console.WriteLine("history | listen <process> [seconds] | replay <recording folder or wav> [effect[:key=value,...]] ...");
            return 2;
    }
    return 0;
}
catch (Exception e) when (e is IOException or HttpRequestException or ArgumentException or FormatException or InvalidOperationException)
{
    Console.WriteLine("Ошибка: " + e.Message);
    return 1;
}

static async Task History()
{
    using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
    using var reader = new StreamReader(await http.GetStreamAsync("http://127.0.0.1:5178/api/live"));
    var line = await reader.ReadLineAsync() ?? "";
    using var json = JsonDocument.Parse(line[(line.IndexOf(':') + 1)..]);
    var s = json.RootElement;
    Console.WriteLine($"звук: {s.GetProperty("sound").GetProperty("status")}");
    foreach (var a in s.GetProperty("active").EnumerateArray()) Console.WriteLine($"включён {a.GetProperty("id")} {a.GetProperty("side")} {a.GetProperty("values")}");
    if (!s.TryGetProperty("felt", out var felt)) throw new InvalidOperationException("в этой версии программы нет истории, нужна 0.5.0 или новее");
    foreach (var e in felt.GetProperty("log").EnumerateArray())
        Console.WriteLine($"{e.GetProperty("at")}  {e.GetProperty("id"),-14} {e.GetProperty("side"),-2} сила {e.GetProperty("peak").GetSingle():f2}  {e.GetProperty("seconds").GetDouble():f1} с  {(e.TryGetProperty("why", out var w) ? w : "")}");
}

static void Listen(string name, int seconds)
{
    // У браузера звук идёт из дочернего процесса, поэтому берём главный, с окном: захват включает дочерние.
    var all = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(name));
    int pid = all.OrderByDescending(p => p.MainWindowHandle != 0).ThenByDescending(p => p.WorkingSet64).FirstOrDefault()?.Id
        ?? throw new ArgumentException("нет процесса " + name);
    var watch = new Watcher();
    using var audio = new ProcessAudio(pid, s => watch.Hear(s));
    Thread.Sleep(Math.Clamp(seconds, 1, 600) * 1000);
    if (audio.Error != null) throw new InvalidOperationException(audio.Error);
    watch.Summary();
}

static void Replay(string path, string[] wanted)
{
    bool folder = Directory.Exists(path);
    var inputs = new Queue<(float T, InputState? Input, float Left, float Right)>();
    if (folder)
        foreach (var line in File.ReadLines(Path.Combine(path, SoundRecorder.SignalFile)))
        {
            using var json = JsonDocument.Parse(line);
            var r = json.RootElement;
            float t = r.GetProperty("t").GetSingle();
            if (r.TryGetProperty("buttons", out var b)) inputs.Enqueue((t, Input(b.GetString()!), 0, 0));
            if (r.TryGetProperty("left", out var left)) inputs.Enqueue((t, null, left.GetSingle() / 255, r.GetProperty("right").GetSingle() / 255));
        }
    // У каждого эффекта свой монитор: здесь видно, что он сделал бы сам, без уступок другим.
    var effects = wanted.Select(w => new Player(w)).ToList();
    var watch = new Watcher();
    using var wav = new WaveFileReader(folder ? Path.Combine(path, SoundRecorder.AudioFile) : path);
    var samples = wav.ToSampleProvider();
    if (samples.WaveFormat.SampleRate != 48000) throw new FormatException("нужен wav 48000 Гц");
    int channels = samples.WaveFormat.Channels;
    var raw = new float[480 * channels];
    var stereo = new float[960];
    float now = 0;
    for (int n; (n = samples.Read(raw, 0, raw.Length) / channels) > 0; now += n / 48000f)
    {
        for (int i = 0; i < n; i++) (stereo[i * 2], stereo[i * 2 + 1]) = (raw[i * channels], raw[i * channels + Math.Min(1, channels - 1)]);
        while (inputs.TryPeek(out var x) && x.T <= now)
        {
            inputs.Dequeue();
            foreach (var e in effects) e.Signal(x.Input, x.Left, x.Right);
        }
        watch.Hear(stereo.AsSpan(0, n * 2));
        foreach (var e in effects) e.Hear(stereo.AsSpan(0, n * 2), now);
    }
    watch.Summary();
    foreach (var e in effects) e.Summary();
}

static InputState Input(string names)
{
    PadButtons buttons = 0;
    float l2 = 0, r2 = 0;
    foreach (var n in names.Split(',', StringSplitOptions.RemoveEmptyEntries))
        if (n == "L2") l2 = 1;
        else if (n == "R2") r2 = 1;
        else if (Enum.TryParse<PadButtons>(n, out var b)) buttons |= b;
    // Стик в запись не попадает, поэтому считаем, что герой всё время идёт.
    return new() { Buttons = buttons, L2 = l2, R2 = r2, LeftY = 1 };
}

/// <summary>Печатает числа детекторов раз в 2 секунды, а дождь и галоп в момент начала и конца.</summary>
sealed class Watcher
{
    private const int Every = 375;
    private readonly SoundAnalyzer _a = new();
    private int _frames, _steps, _hits, _allSteps, _allHits;
    private float _voice, _loudest, _best;
    private bool _rain, _gallop;
    private readonly List<string> _spans = [];

    public void Hear(ReadOnlySpan<float> s) => _a.Process(s, f =>
    {
        float t = ++_frames * SoundAnalyzer.FrameSeconds;
        _voice += _a.Voice;
        _loudest = Math.Max(_loudest, _a.Level);
        if (_a.Step > 0) { _steps++; _allSteps++; }
        if (f.Onset) { _hits++; _allHits++; _best = Math.Max(_best, f.Strength); }
        if (_a.Rain > 0 != _rain) { _rain = !_rain; _spans.Add($"дождь {(_rain ? "начался" : "кончился")} {t:f1}"); }
        if (_a.Step > 0 && _a.Gallop > 0 != _gallop) { _gallop = !_gallop; _spans.Add($"галоп {(_gallop ? "начался" : "кончился")} {t:f1}"); }
        if (_frames % Every != 0) return;
        var r = _a.RainInfo;
        Console.WriteLine($"{t,6:f0} с  громкость {_loudest:f2}  речь {_voice / Every:f2}  шагов {_steps}  резких звуков {_hits}, сильнейший {_best:f2}  дождь {_a.Rain:f1} (ровность {r.Flat:f2}, к средним {r.Ratio:f0}, разброс {r.Spread:f1}, громкость {r.Loud:f0})");
        (_voice, _loudest, _best, _steps, _hits) = (0, 0, 0, 0, 0);
    });

    public void Summary() => Console.WriteLine($"Итого: {_frames * SoundAnalyzer.FrameSeconds:f0} с, шагов {_allSteps}, резких звуков {_allHits}. {(_spans.Count > 0 ? string.Join(", ", _spans) : "Дождя и галопа нет.")}");
}

/// <summary>Один эффект на записи: собирает его вибрации так же, как вкладка «Что вибрирует».</summary>
sealed class Player
{
    private readonly SoundMonitor _monitor = new(connect: false);
    private readonly Run _run;
    private readonly List<(float From, float To, float Peak, string Why)> _felt = [];
    private readonly float[] _left = new float[480], _right = new float[480];

    public Player(string spec)
    {
        var parts = spec.Split(':', 2);
        var def = Catalog.Find(parts[0]) ?? throw new ArgumentException("нет эффекта " + parts[0]);
        var values = new Dictionary<string, float>();
        foreach (var p in (parts.Length > 1 ? parts[1] : "").Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            var kv = p.Split('=');
            if (kv.Length != 2 || def.Params.All(x => x.Key != kv[0])) throw new ArgumentException($"у {def.Id} нет настройки «{p}», есть: {string.Join(", ", def.Params.Select(x => x.Key))}");
            values[kv[0]] = float.Parse(kv[1]);
        }
        _run = new Run(def, def.DefaultSide) { Sound = _monitor, In = new() { LeftY = 1 } };
        _run.Set(values);
        _monitor.Hooves = def.Id == "sound-hooves";
        _run.Step = def.Start(_run);
        if (_run.Voice is null) throw new ArgumentException(def.Id + " не играет волну, на записи его не проверить");
    }

    public void Signal(InputState? input, float left, float right)
    {
        if (input is null) { (_run.GameLeft, _run.GameRight) = (left, right); return; }
        _run.In = input;
        _monitor.Input(input);
    }

    public void Hear(ReadOnlySpan<float> stereo, float now)
    {
        _monitor.Hear(stereo);
        _run.Dt = stereo.Length / 2 / 48000f;
        _run.Step();
        int n = stereo.Length / 2;
        HapticVoice.Mix([_run.Voice!], _left.AsSpan(0, n), _right.AsSpan(0, n), new float[n * 2]);
        float peak = Math.Min(1, _run.Voice!.TakePeak());
        if (peak < FeltLog.Least) return;
        if (_felt.Count > 0 && now - _felt[^1].To < 1)
        {
            var e = _felt[^1];
            _felt[^1] = (e.From, now, Math.Max(e.Peak, peak), peak > e.Peak ? _run.Why : e.Why);
        }
        else _felt.Add((now, now, peak, _run.Why));
    }

    public void Summary()
    {
        Console.WriteLine($"{_run.Def.Id}: {(_felt.Count == 0 ? "ни разу" : _felt.Count + " раз")}");
        foreach (var e in _felt) Console.WriteLine($"  {e.From,6:f1}-{e.To:f1} с  сила {e.Peak:f2}  {e.Why}");
    }
}
