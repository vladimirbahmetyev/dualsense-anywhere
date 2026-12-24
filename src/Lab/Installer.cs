using System.Diagnostics;
using Microsoft.Win32;

namespace Lab;

/// <summary>
/// Установка для текущего пользователя, без прав администратора: копия exe, ярлык в меню «Пуск»,
/// запись в «Установленных приложениях» и, по желанию, автозапуск.
/// </summary>
public static class Installer
{
    private const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\" + AppInfo.Id;
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    public static readonly string Folder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", AppInfo.Id);
    public static readonly string Exe = Path.Combine(Folder, "DualSenseLab.exe");
    private static readonly string Shortcut = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.Programs), AppInfo.Name + ".lnk");

    /// <summary>Запущена установленная копия, а не скачанный файл.</summary>
    public static bool IsInstalledCopy => string.Equals(Environment.ProcessPath, Exe, StringComparison.OrdinalIgnoreCase);

    public static bool AutoStart
    {
        get { using var k = Registry.CurrentUser.OpenSubKey(RunKey); return k?.GetValue(AppInfo.Id) is not null; }
        set
        {
            using var k = Registry.CurrentUser.CreateSubKey(RunKey);
            if (value) k.SetValue(AppInfo.Id, $"\"{Exe}\" --tray");
            else k.DeleteValue(AppInfo.Id, false);
        }
    }

    public static void Install()
    {
        if (!SingleInstance.CloseRunning()) throw new IOException("Закрой работающую программу и попробуй снова.");
        Directory.CreateDirectory(Folder);
        if (!IsInstalledCopy) Copy(Environment.ProcessPath!, Exe);

        // Ярлык .lnk в Windows создаётся через COM.
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", true)!)!;
        dynamic link = shell.CreateShortcut(Shortcut);
        link.TargetPath = Exe;
        link.WorkingDirectory = Folder;
        link.Description = "Эффекты DualSense и геймпад для игр";
        link.Save();

        using var k = Registry.CurrentUser.CreateSubKey(UninstallKey);
        k.SetValue("DisplayName", AppInfo.Name);
        k.SetValue("DisplayVersion", typeof(Installer).Assembly.GetName().Version!.ToString(3));
        k.SetValue("DisplayIcon", Exe);
        k.SetValue("InstallLocation", Folder);
        k.SetValue("UninstallString", $"\"{Exe}\" --uninstall");
        k.SetValue("QuietUninstallString", $"\"{Exe}\" --uninstall --quiet");
        k.SetValue("EstimatedSize", (int)(new FileInfo(Exe).Length / 1024), RegistryValueKind.DWord);
        k.SetValue("NoModify", 1, RegistryValueKind.DWord);
        k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
    }

    /// <summary>Удаляет только то, что создал Install. Драйверы не трогает: ими могут пользоваться другие программы.</summary>
    public static void Uninstall(bool removeSettings)
    {
        if (!SingleInstance.CloseRunning()) throw new IOException("Закрой работающую программу и попробуй снова.");
        AutoStart = false;
        File.Delete(Shortcut);
        if (removeSettings)
        {
            foreach (var f in new[] { "settings.json", "settings.json.bad", "settings.json.tmp", "log.txt" })
                File.Delete(Path.Combine(AppInfo.DataFolder, f));
            RemoveIfEmpty(Path.Combine(AppInfo.DataFolder, "games")); // чужие плагины не удаляем
            RemoveIfEmpty(Path.Combine(AppInfo.DataFolder, "recordings")); // записи боёв тоже
            RemoveIfEmpty(AppInfo.DataFolder);
        }
        Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, false);

        if (!IsInstalledCopy) { File.Delete(Exe); RemoveIfEmpty(Folder); return; }
        // Запущенный exe не может удалить сам себя: это сделает cmd, когда программа закроется.
        Process.Start(new ProcessStartInfo("cmd.exe",
            $"/d /c \"for /l %i in (1,1,20) do @if exist \"{Exe}\" (del /f /q \"{Exe}\" & ping -n 2 127.0.0.1 >nul) & rmdir \"{Folder}\"\"")
        { CreateNoWindow = true, UseShellExecute = false, WorkingDirectory = Path.GetTempPath() });
    }

    private static void Copy(string from, string to)
    {
        for (int attempt = 0; ; attempt++)
            try { File.Copy(from, to, true); return; }
            catch (IOException) when (attempt < 10) { Thread.Sleep(300); } // старая копия ещё закрывается
    }

    private static void RemoveIfEmpty(string folder)
    {
        if (Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder);
    }
}
