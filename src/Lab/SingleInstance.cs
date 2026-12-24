namespace Lab;

/// <summary>Не даёт запустить две копии и позволяет установщику попросить работающую копию закрыться.</summary>
public sealed class SingleInstance : IDisposable
{
    private const string MutexName = @"Local\DualSenseLab.Running", QuitName = @"Local\DualSenseLab.Quit";
    private readonly Mutex _mutex = new(false, MutexName);
    private readonly EventWaitHandle _quit = new(false, EventResetMode.AutoReset, QuitName);
    private RegisteredWaitHandle? _wait;
    private bool _owned;

    /// <summary>Вызывать и освобождать в одном потоке: так устроен Mutex.</summary>
    public bool TryAcquire(TimeSpan timeout = default)
    {
        try { _owned = _mutex.WaitOne(timeout); }
        catch (AbandonedMutexException) { _owned = true; } // прошлая копия упала
        return _owned;
    }

    public void Release()
    {
        if (_owned) _mutex.ReleaseMutex();
        _owned = false;
    }

    public void OnQuitRequested(Action action)
    {
        _quit.Reset();
        _wait = ThreadPool.RegisterWaitForSingleObject(_quit, (_, _) => action(), null, Timeout.Infinite, true);
    }

    /// <summary>Закрывает работающую копию и ждёт. false, если она не закрылась.</summary>
    public static bool CloseRunning()
    {
        using var other = new SingleInstance();
        if (other.TryAcquire()) return true;
        other._quit.Set();
        return other.TryAcquire(TimeSpan.FromSeconds(10));
    }

    public void Dispose()
    {
        _wait?.Unregister(null);
        Release();
        _mutex.Dispose();
        _quit.Dispose();
    }
}
