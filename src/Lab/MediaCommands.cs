using System.Runtime.InteropServices;

namespace Lab;

/// <summary>
/// Громкость и управление плеером. Команда уходит панели задач Windows готовой (WM_APPCOMMAND), нажатия клавиши при этом нет:
/// игра и античит не видят ввода, поэтому это разрешено и в безопасном режиме.
/// </summary>
public static class MediaCommands
{
    private static readonly Dictionary<string, int> Codes = new()
    {
        ["VolumeUp"] = 10, ["VolumeDown"] = 9, ["Mute"] = 8, ["PlayPause"] = 14, ["NextTrack"] = 11, ["PreviousTrack"] = 12,
    };
    public static IEnumerable<string> Names => Codes.Keys;

    /// <summary>Громкость меняется, пока кнопку держат. Остальное срабатывает один раз за нажатие.</summary>
    public static bool Repeats(string name) => name is "VolumeUp" or "VolumeDown";

    public static void Send(string name)
    {
        // PostMessage не ждёт ответа: вызов идёт из потока, который читает геймпад.
        if (Codes.TryGetValue(name, out int code) && FindWindow("Shell_TrayWnd", null) is var bar && bar != 0)
            PostMessage(bar, 0x319, 0, code << 16);
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint FindWindow(string name, string? title);
    [DllImport("user32.dll")] private static extern bool PostMessage(nint window, uint message, nint w, nint l);
}
