using System.Diagnostics;
using System.Windows.Forms;

namespace Lab;

/// <summary>Окна установки и удаления.</summary>
public static class Setup
{
    public static void Relaunch(string argument) =>
        Process.Start(new ProcessStartInfo(Environment.ProcessPath!, argument) { UseShellExecute = false });

    /// <summary>Первый запуск скачанного файла. true = работать без установки.</summary>
    public static bool Welcome()
    {
        var install = new TaskDialogCommandLinkButton("Установить", "Появится в меню «Пуск» и в списке приложений Windows");
        var portable = new TaskDialogCommandLinkButton("Запустить без установки", "Работает прямо из этого файла");
        var auto = new TaskDialogVerificationCheckBox("Запускать вместе с Windows");
        var result = Ask(new TaskDialogPage
        {
            Heading = File.Exists(Installer.Exe) ? "Обновить DualSense Lab?" : "Установить DualSense Lab?",
            Text = "Права администратора не нужны. Профили и настройки сохранятся.",
            Buttons = { install, portable, TaskDialogButton.Cancel },
            DefaultButton = install,
            Verification = auto,
        }, () => auto.Checked = Installer.AutoStart);
        if (result == portable) return true;
        if (result == install) Install(auto.Checked, quiet: false);
        return false;
    }

    public static int Install(bool? autoStart, bool quiet) => Try(quiet, "Не удалось установить", () =>
    {
        Installer.Install();
        if (autoStart is { } on) Installer.AutoStart = on;
        if (!quiet) Process.Start(new ProcessStartInfo(Installer.Exe) { UseShellExecute = false });
    });

    public static int Uninstall(bool quiet)
    {
        bool settings = false;
        if (!quiet)
        {
            var remove = new TaskDialogButton("Удалить");
            var check = new TaskDialogVerificationCheckBox("Удалить и мои профили с настройками");
            var result = Ask(new TaskDialogPage
            {
                Heading = "Удалить DualSense Lab?",
                Text = "Драйвер виртуального геймпада ViGEmBus останется: им могут пользоваться другие программы.",
                Buttons = { remove, TaskDialogButton.Cancel },
                DefaultButton = TaskDialogButton.Cancel,
                Verification = check,
            });
            if (result != remove) return 1;
            settings = check.Checked;
        }
        return Try(quiet, "Не удалось удалить", () =>
        {
            Installer.Uninstall(settings);
            if (!quiet) Firewall.Forget();
            if (!quiet) MessageBox.Show("DualSense Lab удалён.", AppInfo.Name);
        });
    }

    private static TaskDialogButton Ask(TaskDialogPage page, Action? prepare = null)
    {
        prepare?.Invoke();
        page.Caption = AppInfo.Name;
        page.Icon = new TaskDialogIcon(System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!)!);
        page.AllowCancel = true;
        return TaskDialog.ShowDialog(page);
    }

    private static int Try(bool quiet, string title, Action action)
    {
        try { action(); return 0; }
        catch (Exception e)
        {
            Log.Write($"{title}: {e}");
            if (!quiet) MessageBox.Show($"{title}.\n{e.Message}", AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 2;
        }
    }
}
