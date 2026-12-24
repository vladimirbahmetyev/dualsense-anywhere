using System.Drawing;
using System.Windows.Forms;

namespace Lab;

/// <summary>Значок в трее.</summary>
public sealed class Tray : ApplicationContext
{
    private readonly NotifyIcon _icon;
    private readonly TrayMenu _menu;
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 2000 };
    private readonly Engine _engine;
    private readonly ProfileManager _profiles;

    public Tray(Engine engine, ProfileManager profiles)
    {
        _engine = engine;
        _profiles = profiles;
        _menu = new TrayMenu(engine, profiles, Show, ExitThread);
        _icon = new NotifyIcon
        {
            Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath!) ?? SystemIcons.Application,
            Text = AppInfo.Name,
            ContextMenuStrip = _menu,
            Visible = true,
        };
        _icon.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) AppInfo.OpenPanel(); };
        _timer.Tick += (_, _) => _icon.Text = Hint();
        _timer.Start();
    }

    private string Hint()
    {
        var text = $"{AppInfo.Name}\n{_engine.Device.Status}" + (_profiles.ActiveName is { } n ? $"\nПрофиль: {n}" : "");
        return text.Length > 127 ? text[..127] : text; // ограничение Windows
    }

    private void Show(string? error)
    {
        if (error != null) _icon.ShowBalloonTip(5000, AppInfo.Name, error, ToolTipIcon.Warning);
    }

    protected override void ExitThreadCore()
    {
        _timer.Dispose();
        _icon.Visible = false; // иначе значок висит, пока на него не наведут мышь
        _icon.Dispose();
        _menu.Dispose();
        base.ExitThreadCore();
    }
}
