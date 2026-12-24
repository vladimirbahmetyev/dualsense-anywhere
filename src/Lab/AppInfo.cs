using System.Diagnostics;

namespace Lab;

public static class AppInfo
{
    public const string Name = "DualSense Lab", Id = "DualSenseLab", Url = "http://127.0.0.1:5178";

    /// <summary>Настройки и журнал. Удаляются только по отдельной галочке.</summary>
    public static readonly string DataFolder =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), Id);

    public static void OpenPanel() => Process.Start(new ProcessStartInfo(Url) { UseShellExecute = true });
}

/// <summary>Короткий журнал: окна консоли у программы нет, а причины ошибок знать нужно.</summary>
public static class Log
{
    private static readonly object Lock = new();
    public static readonly string File = Path.Combine(AppInfo.DataFolder, "log.txt");

    public static void Write(string text)
    {
        lock (Lock)
            try
            {
                Directory.CreateDirectory(AppInfo.DataFolder);
                if (new FileInfo(File) is { Exists: true, Length: > 200_000 }) System.IO.File.Delete(File);
                System.IO.File.AppendAllText(File, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {text}{Environment.NewLine}");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
