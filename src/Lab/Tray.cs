using System.Drawing;
using System.Windows.Forms;

namespace Lab;

/// <summary>Значок в трее и его меню.</summary>
public sealed class Tray : ApplicationContext
{
    private readonly NotifyIcon _icon;
    private readonly ContextMenuStrip _menu = new();
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 2000 };
    private readonly Engine _engine;
    private readonly ProfileManager _profiles;

    public Tray(Engine engine, ProfileManager profiles)
    {
        _engine = engine;
        _profiles = profiles;
        _menu.Opening += (_, e) => { Fill(); e.Cancel = false; };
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

    private void Fill()
    {
        _menu.Items.Clear();
        _menu.Items.Add(new ToolStripMenuItem("Открыть панель", null, (_, _) => AppInfo.OpenPanel()) { Font = new Font(_menu.Font, FontStyle.Bold) });
        _menu.Items.Add(new ToolStripMenuItem(_engine.Device.Status) { Enabled = false });
        _menu.Items.Add(new ToolStripSeparator());

        var list = new ToolStripMenuItem("Профиль");
        void Add(string name, string? id) => list.DropDownItems.Add(new ToolStripMenuItem(name.Replace("&", "&&"), null, (_, _) => Show(_profiles.Activate(id))) { Checked = _profiles.ActiveId == id });
        Add("Без профиля", null);
        foreach (var p in _profiles.Items) Add(p.Name, p.Id);
        _menu.Items.Add(list);
        _menu.Items.Add("Выключить эффекты", null, (_, _) => _engine.Stop());
        _menu.Items.Add(new ToolStripSeparator());

        if (Installer.IsInstalledCopy)
        {
            bool auto = Installer.AutoStart;
            _menu.Items.Add(new ToolStripMenuItem("Запускать вместе с Windows", null, (_, _) => Installer.AutoStart = !auto) { Checked = auto });
            _menu.Items.Add("Удалить программу…", null, (_, _) => Setup.Relaunch("--uninstall"));
        }
        else _menu.Items.Add("Установить…", null, (_, _) => Setup.Relaunch("--install"));
        _menu.Items.Add("Выход", null, (_, _) => ExitThread());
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
        base.ExitThreadCore();
    }
}
