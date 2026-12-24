using System.Runtime.InteropServices;

namespace DualSense;

/// <summary>
/// Слушает звук одной программы и её дочерних процессов: 48 кГц, стерео, float. Музыка и голосовые чаты сюда не попадают.
/// Звук отдаёт сама Windows, процесс игры при этом не открывается. Нужна Windows 10 сборки 20348 или Windows 11.
/// </summary>
public sealed class ProcessAudio : IDisposable
{
    public const int SampleRate = 48000;

    /// <summary>Чередующиеся левый и правый отсчёты. Вызывается из потока захвата.</summary>
    public delegate void Handler(ReadOnlySpan<float> stereo);

    private readonly IAudioClient _client;
    private readonly IAudioCaptureClient _capture;
    private readonly EventWaitHandle _ready = new(false, EventResetMode.AutoReset);
    private readonly Thread _thread;
    private readonly Handler _handler;
    private volatile bool _stopping;

    /// <summary>Почему захват остановился сам. null, пока всё работает.</summary>
    public string? Error { get; private set; }

    public static bool Supported => OperatingSystem.IsWindowsVersionAtLeast(10, 0, 20348);

    public ProcessAudio(int processId, Handler handler)
    {
        _handler = handler;
        _client = Activate(processId);
        var format = new WaveFormat
        {
            Tag = 3 /* float */, Channels = 2, SampleRate = SampleRate, BytesPerSecond = SampleRate * 8, BlockAlign = 8, Bits = 32,
        };
        const uint loopback = 0x00020000, events = 0x00040000, convert = 0x80000000;
        Marshal.ThrowExceptionForHR(_client.Initialize(0, loopback | events | convert, 200_000, 0, ref format, IntPtr.Zero));
        Marshal.ThrowExceptionForHR(_client.SetEventHandle(_ready.SafeWaitHandle.DangerousGetHandle()));
        var iid = typeof(IAudioCaptureClient).GUID;
        Marshal.ThrowExceptionForHR(_client.GetService(ref iid, out var service));
        _capture = (IAudioCaptureClient)service;
        Marshal.ThrowExceptionForHR(_client.Start());
        _thread = new Thread(Loop) { IsBackground = true, Name = "Game audio", Priority = ThreadPriority.AboveNormal };
        _thread.Start();
    }

    private unsafe void Loop()
    {
        try
        {
            while (!_stopping)
            {
                _ready.WaitOne(200);
                while (!_stopping)
                {
                    Marshal.ThrowExceptionForHR(_capture.GetNextPacketSize(out uint size));
                    if (size == 0) break;
                    Marshal.ThrowExceptionForHR(_capture.GetBuffer(out var data, out uint frames, out uint flags, out _, out _));
                    try
                    {
                        if ((flags & 2) != 0 || data == IntPtr.Zero) _handler(new float[frames * 2]); // Windows пометила тишину
                        else _handler(new ReadOnlySpan<float>((void*)data, (int)frames * 2));
                    }
                    finally { _capture.ReleaseBuffer(frames); }
                }
            }
        }
        catch (Exception e) { Error = e.Message; }
        finally
        {
            // Закрываем здесь: из потока с окнами эти объекты Windows недоступны, и выход из программы падал.
            _client.Stop();
            Marshal.ReleaseComObject(_capture);
            Marshal.ReleaseComObject(_client);
        }
    }

    public void Dispose()
    {
        if (_stopping) return;
        _stopping = true;
        _ready.Set();
        if (_thread.Join(1000)) _ready.Dispose();
    }

    private static IAudioClient Activate(int processId)
    {
        // AUDIOCLIENT_ACTIVATION_PARAMS внутри PROPVARIANT с типом VT_BLOB.
        var parameters = new ActivationParams { Type = 1 /* звук процесса */, ProcessId = (uint)processId, Mode = 0 /* вместе с дочерними */ };
        var blob = Marshal.AllocHGlobal(Marshal.SizeOf<ActivationParams>());
        var variant = Marshal.AllocHGlobal(Marshal.SizeOf<BlobVariant>());
        try
        {
            Marshal.StructureToPtr(parameters, blob, false);
            Marshal.StructureToPtr(new BlobVariant { Type = 65, Size = (uint)Marshal.SizeOf<ActivationParams>(), Data = blob }, variant, false);
            var done = new Completion();
            var iid = typeof(IAudioClient).GUID;
            Marshal.ThrowExceptionForHR(ActivateAudioInterfaceAsync(@"VAD\Process_Loopback", ref iid, variant, done, out _));
            if (!done.Ready.Wait(5000)) throw new TimeoutException("Windows не ответила на запрос звука игры");
            Marshal.ThrowExceptionForHR(done.Result);
            return (IAudioClient)done.Interface!;
        }
        finally { Marshal.FreeHGlobal(variant); Marshal.FreeHGlobal(blob); }
    }

    private sealed class Completion : ICompletionHandler, IAgileObject
    {
        public readonly ManualResetEventSlim Ready = new();
        public int Result;
        public object? Interface;

        public void ActivateCompleted(IActivateOperation operation)
        {
            int hr = operation.GetActivateResult(out Result, out Interface);
            if (hr < 0) Result = hr;
            Ready.Set();
        }
    }

    [StructLayout(LayoutKind.Sequential)] private struct ActivationParams { public int Type; public uint ProcessId; public int Mode; }
    [StructLayout(LayoutKind.Sequential)] private struct BlobVariant { public ushort Type, R1, R2, R3; public uint Size; public IntPtr Data; }
    [StructLayout(LayoutKind.Sequential, Pack = 2)]
    private struct WaveFormat { public ushort Tag, Channels; public int SampleRate, BytesPerSecond; public ushort BlockAlign, Bits, Extra; }

    [DllImport("Mmdevapi.dll", ExactSpelling = true)]
    private static extern int ActivateAudioInterfaceAsync([MarshalAs(UnmanagedType.LPWStr)] string device, ref Guid iid, IntPtr parameters,
        ICompletionHandler handler, out IActivateOperation operation);

    [ComImport, Guid("94EA2B94-E9CC-49E0-C0FF-EE64CA8F5B90"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAgileObject;

    [ComImport, Guid("41D949AB-9862-444A-80F6-C261334DA5EB"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ICompletionHandler { void ActivateCompleted(IActivateOperation operation); }

    [ComImport, Guid("72A22D78-CDE4-431D-B8CC-843A71199B6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IActivateOperation
    {
        [PreserveSig] int GetActivateResult(out int result, [MarshalAs(UnmanagedType.IUnknown)] out object? activated);
    }

    [ComImport, Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioClient
    {
        [PreserveSig] int Initialize(int shareMode, uint flags, long duration, long period, ref WaveFormat format, IntPtr session);
        [PreserveSig] int GetBufferSize(out uint frames);
        [PreserveSig] int GetStreamLatency(out long latency);
        [PreserveSig] int GetCurrentPadding(out uint frames);
        [PreserveSig] int IsFormatSupported(int shareMode, IntPtr format, IntPtr closest);
        [PreserveSig] int GetMixFormat(out IntPtr format);
        [PreserveSig] int GetDevicePeriod(out long normal, out long minimum);
        [PreserveSig] int Start();
        [PreserveSig] int Stop();
        [PreserveSig] int Reset();
        [PreserveSig] int SetEventHandle(IntPtr handle);
        [PreserveSig] int GetService(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object service);
    }

    [ComImport, Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioCaptureClient
    {
        [PreserveSig] int GetBuffer(out IntPtr data, out uint frames, out uint flags, out ulong position, out ulong time);
        [PreserveSig] int ReleaseBuffer(uint frames);
        [PreserveSig] int GetNextPacketSize(out uint frames);
    }
}
