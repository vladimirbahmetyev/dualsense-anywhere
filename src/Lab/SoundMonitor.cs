using System.Diagnostics;
using DualSense;

namespace Lab;

/// <summary>
/// Слушает игру, пока это нужно включённому эффекту или записи, и сообщает эффектам, что услышал.
/// Память и файлы игры не трогает: звук отдаёт Windows.
/// </summary>
public sealed class SoundMonitor : IDisposable
{
    private const float ButtonMemory = 0.8f; // сколько секунд после отпускания кнопки звук ещё считается её следствием

    private readonly object _lock = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly Dictionary<string, double> _held = [];
    private readonly System.Threading.Timer? _timer;
    private ProcessAudio? _audio;
    private int _pid;
    private string _process = "";
    private IReadOnlyList<SoundEvent> _events = [];
    private volatile SoundAnalyzer _analyzer = new();
    private volatile SoundMatcher _matcher = new([]);
    private volatile SoundRecorder? _recorder;
    private PadButtons _lastButtons;

    public SoundSignal Signal { get; } = new();
    public string Status { get; private set; } = "Выключен";
    /// <summary>Есть включённый эффект, которому нужен звук.</summary>
    public volatile bool Wanted;
    /// <summary>Включён эффект «Копыта»: тогда «Шаги» молчат, пока слышен галоп.</summary>
    public volatile bool Hooves;
    /// <summary>Включён эффект «Дождь в игре» и сила его капель прямо сейчас.</summary>
    public volatile bool Rains;
    public volatile float Drops;
    /// <summary>По геймпаду идут капли: «Шаги» на них похожи и могут уступить.</summary>
    public bool Dripping => Rains && Drops >= 0.05f;
    /// <summary>Кнопка, которой садятся на лошадь и слезают. Задаёт эффект «Копыта».</summary>
    public volatile PadButtons Mount;
    private const float RideHint = 20;
    /// <summary>
    /// Сколько ещё секунд верить кнопке транспорта. Её жмут и по другим поводам, а мягкое правило с подсказкой находит галоп в речи.
    /// Продлевает её только галоп, найденный строгим правилом.
    /// </summary>
    private volatile float _riding;
    private volatile float _onFoot; // сколько ещё секунд после спешивания не верить рисунку из памяти

    private float Gallop(SoundAnalyzer a)
    {
        if (_onFoot > 0) return 0;
        return a.Gallop > 0 ? a.Gallop : _riding > 0 ? a.GallopHinted : 0;
    }

    private long _soundHit, _gameHit;
    /// <summary>Сколько миллисекунд назад толкнул удар, найденный по звуку или по вибрации игры. Нужно, чтобы один удар не отыграли дважды.</summary>
    public long SinceSoundHit => Environment.TickCount64 - Interlocked.Read(ref _soundHit);
    public long SinceGameHit => Environment.TickCount64 - Interlocked.Read(ref _gameHit);
    public void SoundHit() => Interlocked.Exchange(ref _soundHit, Environment.TickCount64);
    public void GameHit() => Interlocked.Exchange(ref _gameHit, Environment.TickCount64);
    /// <summary>Только что был удар: шаги и копыта уступают.</summary>
    public bool Struck => Math.Min(SinceSoundHit, SinceGameHit) < 150;
    /// <summary>Порог сходства и нужно ли сверяться с кнопками. Задаёт включённый эффект.</summary>
    public volatile float Threshold = SoundEventRules.Threshold;
    public volatile bool UseButtons;
    public SoundRecorder? Recorder => _recorder;

    public SoundMonitor(bool connect = true)
    {
        if (connect) _timer = new(_ => Poll(), null, 500, 1000);
    }

    public void Configure(string process, IReadOnlyList<SoundEvent> events)
    {
        lock (_lock)
        {
            _process = process;
            if (!ReferenceEquals(events, _events)) { _events = events; _matcher = new(events); }
        }
    }

    /// <summary>Включает и выключает захват по обстоятельствам. Вызывается раз в секунду.</summary>
    public void Poll()
    {
        if (!Monitor.TryEnter(_lock)) return;
        try
        {
            if (_recorder is { Full: true }) StopRecording();
            bool need = Wanted || _recorder != null;
            int pid = need && _process != "" ? FindProcess(_process) : 0;
            if (_audio != null && (pid != _pid || _audio.Error != null)) Close();
            if (!need) Status = "Выключен";
            else if (!ProcessAudio.Supported) Status = "Нужна Windows 11 или Windows 10 сборки 20348";
            else if (_process == "") Status = "Включи профиль, привязанный к игре";
            else if (pid == 0) Status = "Жду запуска игры";
            else if (_audio is null)
                try
                {
                    _analyzer = new();
                    _audio = new ProcessAudio(pid, Hear);
                    _pid = pid;
                    Status = "Слушаю игру";
                }
                catch (Exception e)
                {
                    if (Status != "Не удалось: " + e.Message) Log.Write("Звук игры: " + e);
                    Status = "Не удалось: " + e.Message;
                }
        }
        finally { Monitor.Exit(_lock); }
    }

    private void Close()
    {
        if (_audio?.Error is { } error) Log.Write("Звук игры прервался: " + error);
        _audio?.Dispose();
        _audio = null;
        Signal.Quiet();
    }

    /// <summary>Самый большой процесс с этим именем. Сам процесс не открываем, хватает списка Windows.</summary>
    private static int FindProcess(string name)
    {
        var all = Process.GetProcessesByName(name);
        int pid = all.OrderByDescending(p => p.WorkingSet64).FirstOrDefault()?.Id ?? 0;
        foreach (var p in all) p.Dispose();
        return pid;
    }

    public void Hear(ReadOnlySpan<float> stereo)
    {
        _recorder?.Audio(stereo);
        var a = _analyzer;
        a.Process(stereo, f =>
        {
            Signal.BassLeft = a.BassLeft;
            Signal.BassRight = a.BassRight;
            Signal.BassSlow = a.BassSlow;
            Signal.Level = a.Level;
            Signal.Voice = a.Voice;
            Signal.RainLoud = a.RainInfo.Loud;
            if (a.Rain > 0 != Signal.Rain > 0 && _timer != null)
                Log.Write(FormattableString.Invariant($"Дождь {(a.Rain > 0 ? "начался" : "кончился")}: громкость {a.RainInfo.Loud:f0} дБ, ровность {a.RainInfo.Flat:f2}, к средним {a.RainInfo.Ratio:f0} дБ, голос {a.Voice:f1}"));
            Signal.Rain = a.Rain;
            Signal.Impact = Math.Max(Signal.Impact * 0.965f, f.Onset ? SoundSignal.Sharpness(f.Strength) : 0);
            (Signal.Bands, Signal.Steady) = (a.Eq, a.EqSteady);
            Signal.Pan += (f.Pan - Signal.Pan) * 0.1f;
            if (a.Step > 0) Signal.LastStep = new(Signal.LastStep.Seq + 1, a.Step, a.StepRhythm, a.StepTime, Gallop(a));
            _onFoot = Math.Max(0, _onFoot - SoundAnalyzer.FrameSeconds);
            _riding = _riding > 0 && _onFoot <= 0 && a.Step > 0 && a.Gallop > 0 ? RideHint : Math.Max(0, _riding - SoundAnalyzer.FrameSeconds);
            if (f.Onset) Signal.LastOnset = new(Signal.LastOnset.Seq + 1, f.Strength, f.Bright, f.Pan, a.Shares);
            if (_matcher.Next(a.Contrast, Needed) is var (e, score)) Signal.Fire(e.Name, score, e.Reaction, e.Strength, e.Button);
        });
    }

    /// <summary>Порог для события. Если его кнопку недавно нажимали, верим и менее точному совпадению, если нет, не верим совсем.</summary>
    private float Needed(SoundEvent e)
    {
        if (!UseButtons || e.Button == "") return Threshold;
        lock (_held) return _held.TryGetValue(e.Button, out var t) && _clock.Elapsed.TotalSeconds - t < ButtonMemory ? Threshold - 0.12f : 2;
    }

    public void Input(InputState i)
    {
        double now = _clock.Elapsed.TotalSeconds;
        lock (_held)
            foreach (var name in SoundRecorder.Pressed(i)) _held[name] = now;
        var recorder = _recorder;
        if (i.Buttons.HasFlag(PadButtons.Mic) && !_lastButtons.HasFlag(PadButtons.Mic)) recorder?.Mark();
        if (Mount != 0 && i.Buttons.HasFlag(Mount) && !_lastButtons.HasFlag(Mount))
        {
            // Одна и та же кнопка сажает и ссаживает. Если копыта слышны, значит герой уже верхом.
            bool mounted = _riding > 0 || Signal.LastStep.Gallop > 0;
            (_riding, _onFoot) = mounted ? (0, 3) : (RideHint, 0);
        }
        _lastButtons = i.Buttons;
        recorder?.Input(i);
    }

    public string? StartRecording(string folder)
    {
        lock (_lock)
        {
            if (_recorder != null) return null;
            if (!ProcessAudio.Supported) return "Нужна Windows 11 или Windows 10 сборки 20348";
            if (_process == "") return "Сначала включи профиль, привязанный к игре";
            if (FindProcess(_process) == 0) return "Сначала запусти игру";
            try { _recorder = new SoundRecorder(folder); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return "Не удалось начать запись: " + e.Message; }
        }
        Poll();
        return null;
    }

    public void StopRecording()
    {
        SoundRecorder? r;
        lock (_lock) { r = _recorder; _recorder = null; }
        r?.Dispose();
    }

    public void Dispose()
    {
        _timer?.Dispose();
        StopRecording();
        lock (_lock) Close();
    }
}
