using HidSharp;

namespace DualSense;

/// <summary>Подключение к DualSense по USB: сам находит геймпад и переподключается.</summary>
public sealed class DualSenseDevice : IDisposable
{
    private const int Sony = 0x054C;
    private const string Ready = "Подключён по USB";
    private static readonly int[] Products = [0x0CE6, 0x0DF2]; // DualSense, DualSense Edge

    private readonly Thread _reader;
    private readonly object _writeLock = new();
    private volatile bool _stopping;
    private volatile HidStream? _stream;
    private int _outputLength = 48;

    public InputState Input { get; private set; } = new();
    /// <summary>Каждый новый отчёт, около 250 раз в секунду, из потока чтения. При отключении приходит пустой.</summary>
    public event Action<InputState>? InputReceived;
    public string Status { get; private set; } = "Ищу геймпад";
    public bool Connected => _stream is not null;
    /// <summary>Растёт при каждом подключении: повод заново отправить состояние.</summary>
    public int Session { get; private set; }

    /// <param name="connect">false = не искать геймпад, для тестов.</param>
    public DualSenseDevice(bool connect = true)
    {
        _reader = new Thread(ReadLoop) { IsBackground = true, Name = "DualSense input" };
        if (connect) _reader.Start();
    }

    private void ReadLoop()
    {
        while (!_stopping)
        {
            try
            {
                using var stream = Open();
                if (stream is null) { Thread.Sleep(1000); continue; }
                var buffer = new byte[stream.Device.GetMaxInputReportLength()];
                stream.ReadTimeout = 1000;
                Session++;
                _stream = stream;
                Status = Ready;
                while (!_stopping)
                {
                    try
                    {
                        int n = stream.Read(buffer, 0, buffer.Length);
                        if (InputState.Parse(buffer.AsSpan(0, n)) is { } input)
                        {
                            Input = input;
                            InputReceived?.Invoke(input);
                        }
                    }
                    catch (TimeoutException) { }
                }
            }
            catch (Exception e) // чаще всего выдернули кабель
            {
                Status = "Связь потеряна: " + e.Message;
                Thread.Sleep(500);
            }
            finally
            {
                _stream = null;
                Input = new();
                InputReceived?.Invoke(Input); // чтобы в игре не залипли кнопки
            }
        }
    }

    private HidStream? Open()
    {
        var devices = DeviceList.Local.GetHidDevices(Sony).Where(d => Products.Contains(d.ProductID)).ToList();
        // По USB входной отчёт занимает 64 байта, по Bluetooth 78.
        var usb = devices.FirstOrDefault(d => d.GetMaxInputReportLength() == 64);
        if (usb is null)
        {
            Status = devices.Count > 0 ? "Геймпад подключён по Bluetooth, нужен USB" : "Геймпад не найден, подключи по USB";
            return null;
        }
        if (!usb.TryOpen(out var stream))
        {
            Status = "Геймпад занят другой программой";
            return null;
        }
        _outputLength = usb.GetMaxOutputReportLength();
        return stream;
    }

    public bool Send(OutputState state)
    {
        lock (_writeLock)
        {
            if (_stream is not { } stream) return false;
            try
            {
                stream.Write(state.ToUsbReport(_outputLength));
                Status = Ready; // прошлая отправка могла не пройти
                return true;
            }
            catch (Exception e) when (e is IOException or TimeoutException or ObjectDisposedException)
            {
                Status = "Не удалось отправить: " + e.Message;
                return false;
            }
        }
    }

    public void Dispose()
    {
        _stopping = true;
        if (_reader.IsAlive) _reader.Join(1500);
    }
}
