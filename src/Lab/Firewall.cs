using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace Lab;

/// <summary>Правило брандмауэра для панели на телефоне: один порт, только эта программа и только локальная сеть.</summary>
public static class Firewall
{
    private const string Rule = "DualSense Lab phone panel";

    /// <summary>Добавляет правило, если его ещё нет. Windows при этом сама спрашивает согласие.</summary>
    public static string? Allow()
    {
        var exe = Environment.ProcessPath!;
        if (Exists(exe)) return null;
        return Elevated($"advfirewall firewall add rule name=\"{Rule}\" dir=in action=allow protocol=TCP localport={PhoneAccess.Port} remoteip=localsubnet profile=any program=\"{exe}\"")
            && Exists(exe) ? null : "Без разрешения Windows телефон не подключится. Включи ещё раз и согласись.";
    }

    /// <summary>Убирает правило при удалении программы. Отказ не мешает удалению: без программы правило ничего не открывает.</summary>
    public static void Forget()
    {
        if (Exists(null)) Elevated($"advfirewall firewall delete rule name=\"{Rule}\"");
    }

    private static bool Exists(string? exe)
    {
        // netsh пишет в кодировке консоли, без неё не совпадёт путь с русским именем пользователя.
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        using var p = Process.Start(new ProcessStartInfo("netsh", $"advfirewall firewall show rule name=\"{Rule}\" verbose")
        {
            CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true,
            StandardOutputEncoding = Encoding.GetEncoding(CultureInfo.InstalledUICulture.TextInfo.OEMCodePage),
        })!;
        var text = p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        return p.ExitCode == 0 && (exe is null || text.Contains(exe, StringComparison.OrdinalIgnoreCase));
    }

    private static bool Elevated(string arguments)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo("netsh", arguments) { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden });
            p?.WaitForExit();
            return p?.ExitCode == 0;
        }
        catch (Win32Exception) { return false; } // человек отказал
    }
}
