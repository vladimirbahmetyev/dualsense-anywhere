using System.Net;
using System.Net.Sockets;
using System.Windows.Forms;
using Lab;

internal static class Program
{
    /// <summary>
    /// Без параметров: предложить установку или, если уже установлено, запуститься и открыть панель.
    /// --tray без панели, --portable без вопроса об установке, --install и --uninstall, --quiet без окон, --quit закрыть работающую копию.
    /// </summary>
    [STAThread]
    private static int Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        bool Has(string a) => args.Contains(a, StringComparer.OrdinalIgnoreCase);
        bool quiet = Has("--quiet");
        if (Has("--install")) return Setup.Install(null, quiet);
        if (Has("--uninstall")) return Setup.Uninstall(quiet);

        if (Has("--quit")) return SingleInstance.CloseRunning() ? 0 : 1;

        using var instance = new SingleInstance();
        bool first = instance.TryAcquire();
        if (Installer.IsInstalledCopy || Has("--portable"))
        {
            if (!first) { if (!Has("--tray")) AppInfo.OpenPanel(); return 0; }
        }
        else
        {
            if (first) instance.Release(); // установщику нужно проверить, что никто не запущен
            if (!Setup.Welcome()) return 0;
            if (!instance.TryAcquire()) { AppInfo.OpenPanel(); return 0; }
        }
        if (!PortFree())
        {
            MessageBox.Show("Порт 5178 занят. Возможно, открыта старая версия программы: закрой её и запусти снова.",
                AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return 1;
        }

        try { Run(instance, openPanel: !Has("--tray")); return 0; }
        catch (Exception e)
        {
            Log.Write("Программа упала: " + e);
            MessageBox.Show($"Программа остановилась из-за ошибки.\n{e.Message}\n\nПодробности: {Log.File}",
                AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }
    }

    private static void Run(SingleInstance instance, bool openPanel)
    {
        using var engine = new Engine();
        using var profiles = new ProfileManager(engine);
        var library = new RecordingLibrary(profiles);
        using var phone = new PhoneAccess(profiles, url => WebPanel.Build(engine, profiles, library, url, remote: true));
        var web = WebPanel.Build(engine, profiles, library, phone: phone);
        web.StartAsync().GetAwaiter().GetResult();
        using var tray = new Tray(engine, profiles);
        var ui = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
        instance.OnQuitRequested(() => ui.Post(_ => tray.ExitThread(), null));
        if (openPanel) AppInfo.OpenPanel();
        Application.Run(tray);
        // Не ждём в UI-потоке: продолжения веб-сервера могли бы захотеть вернуться в него же.
        Task.Run(() => web.StopAsync()).Wait(TimeSpan.FromSeconds(3));
    }

    private static bool PortFree()
    {
        try
        {
            var l = new TcpListener(IPAddress.Loopback, new Uri(AppInfo.Url).Port);
            l.Start();
            l.Stop();
            return true;
        }
        catch (SocketException) { return false; }
    }
}
