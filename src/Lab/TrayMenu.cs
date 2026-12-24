using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace Lab;

/// <summary>Меню по правому клику на значке. Выглядит как меню Windows 11 и следует теме панели задач.</summary>
public sealed class TrayMenu : ContextMenuStrip
{
    private const int Row = 32, Text0 = 36, MinWidth = 260; // в пикселях при масштабе 100 %

    private readonly Engine _engine;
    private readonly ProfileManager _profiles;
    private readonly Action<string?> _report;
    private readonly Action _exit;
    private int _width;
    private Font? _font, _bold, _small;

    public TrayMenu(Engine engine, ProfileManager profiles, Action<string?> report, Action exit)
    {
        (_engine, _profiles, _report, _exit) = (engine, profiles, report, exit);
        ShowImageMargin = ShowCheckMargin = false;
        Opening += (_, e) => { Fill(); e.Cancel = false; };
    }

    public void Fill()
    {
        SuspendLayout();
        var old = Items.Cast<ToolStripItem>().ToArray();
        Items.Clear();
        foreach (var i in old) i.Dispose();
        // В режиме высокой контрастности цвета выбирает система.
        if (SystemInformation.HighContrast) RenderMode = ToolStripRenderMode.System;
        else Renderer = new Look(TaskbarIsLight(), LogicalToDeviceUnits);
        if (_font is null)
        {
            _font = new Font("Segoe UI", 9.75f);
            _bold = new Font("Segoe UI Semibold", 9.75f);
            _small = new Font("Segoe UI", 9f);
            Font = _font;
        }

        Add("Открыть панель", AppInfo.OpenPanel).Font = _bold!;
        Label(_engine.Device.Status, _engine.Device.Connected ? Dot.Good : Dot.Bad);
        Line();
        Label("Профиль");
        Add("Без профиля", () => _report(_profiles.Activate(null)), _profiles.ActiveId is null);
        foreach (var p in _profiles.Items) Add(p.Name, () => _report(_profiles.Activate(p.Id)), _profiles.ActiveId == p.Id);
        Line();
        Add("Выключить эффекты", () => _engine.Stop());
        if (Installer.IsInstalledCopy)
        {
            bool auto = Installer.AutoStart;
            Add("Запускать вместе с Windows", () => Installer.AutoStart = !auto, auto);
            Line();
            Add("Удалить программу…", () => Setup.Relaunch("--uninstall"));
        }
        else
        {
            Line();
            Add("Установить…", () => Setup.Relaunch("--install"));
        }
        Add("Выход", _exit);

        int width = Items.Cast<ToolStripItem>().Max(i => TextRenderer.MeasureText(i.Text, i.Font).Width) + LogicalToDeviceUnits(Text0 + 20);
        _width = width = Math.Max(width, LogicalToDeviceUnits(MinWidth));
        foreach (var i in Items.OfType<Entry>()) i.Wanted = new Size(width, LogicalToDeviceUnits(i.Enabled ? Row : 26));
        foreach (var i in Items.OfType<ToolStripSeparator>())
        {
            i.AutoSize = false;
            i.Margin = Padding.Empty;
            i.Size = new Size(width, LogicalToDeviceUnits(9));
        }
        ResumeLayout(true);
    }

    /// <summary>Меню само мерит ширину по тексту и не знает про наши отступы.</summary>
    public override Size GetPreferredSize(Size limit) => new(Math.Max(_width, 1), base.GetPreferredSize(limit).Height);

    private sealed class Entry(string text) : ToolStripMenuItem(text.Replace("&", "&&"))
    {
        public Size Wanted;
        public override Size GetPreferredSize(Size limit) => Wanted;
    }

    private enum Dot { None, Good, Bad }

    private ToolStripMenuItem Add(string text, Action click, bool on = false)
    {
        var item = new Entry(text) { Checked = on };
        item.Click += (_, _) => click();
        Items.Add(item);
        return item;
    }

    private void Label(string text, Dot dot = Dot.None) =>
        Items.Add(new Entry(text) { Enabled = false, Tag = dot, Font = _small });

    private void Line() => Items.Add(new ToolStripSeparator());

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        int round = 2; // Windows 11 сама скругляет углы и рисует рамку, Windows 10 просто вернёт ошибку
        DwmSetWindowAttribute(Handle, 33, ref round, sizeof(int));
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing) { _font?.Dispose(); _bold?.Dispose(); _small?.Dispose(); }
    }

    private static bool TaskbarIsLight()
    {
        using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        return k?.GetValue("SystemUsesLightTheme") is 1;
    }

    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

    private sealed class Look(bool light, Func<int, int> px) : ToolStripRenderer
    {
        private readonly Color _back = light ? Color.FromArgb(249, 249, 249) : Color.FromArgb(44, 44, 44);
        private readonly Color _hover = light ? Color.FromArgb(238, 238, 238) : Color.FromArgb(61, 61, 61);
        private readonly Color _line = light ? Color.FromArgb(226, 226, 226) : Color.FromArgb(66, 66, 66);
        private readonly Color _text = light ? Color.FromArgb(27, 27, 27) : Color.White;
        private readonly Color _dim = light ? Color.FromArgb(96, 96, 96) : Color.FromArgb(170, 170, 170);
        private readonly Color _accent = light ? Color.FromArgb(31, 95, 214) : Color.FromArgb(110, 160, 255); // как в панели
        private readonly Color _good = light ? Color.FromArgb(16, 124, 16) : Color.FromArgb(108, 203, 95);
        private readonly Color _bad = light ? Color.FromArgb(157, 93, 0) : Color.FromArgb(240, 179, 92);

        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e) => e.Graphics.Clear(_back);
        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e) { }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            using var pen = new Pen(_line);
            int y = e.Item.Height / 2;
            e.Graphics.DrawLine(pen, px(12), y, e.Item.Width - px(12), y);
        }

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            var g = e.Graphics;
            var old = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            if (e.Item is { Enabled: true, Selected: true })
            {
                using var path = Rounded(new RectangleF(px(4), px(1), e.Item.Width - px(8), e.Item.Height - px(2)), px(4));
                using var brush = new SolidBrush(_hover);
                g.FillPath(brush, path);
            }
            float cx = px(Text0) / 2f, cy = e.Item.Height / 2f, u = px(100) / 100f;
            if (e.Item.Tag is Dot.Good or Dot.Bad)
            {
                using var brush = new SolidBrush(e.Item.Tag is Dot.Good ? _good : _bad);
                g.FillEllipse(brush, cx - 4 * u, cy - 4 * u, 8 * u, 8 * u);
            }
            if (e.Item is ToolStripMenuItem { Checked: true })
            {
                using var pen = new Pen(_accent, 1.8f * u) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
                g.DrawLines(pen, [new PointF(cx - 5 * u, cy), new PointF(cx - 1.5f * u, cy + 3.5f * u), new PointF(cx + 5 * u, cy - 4 * u)]);
            }
            g.SmoothingMode = old;
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            // Заголовок раздела стоит у левого края, остальное в одной колонке.
            int x = px(e.Item.Tag is Dot.None ? 12 : Text0);
            TextRenderer.DrawText(e.Graphics, e.Text, e.TextFont, new Rectangle(x, 0, e.Item.Width - x, e.Item.Height), e.Item.Enabled ? _text : _dim,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
        }

        private static GraphicsPath Rounded(RectangleF r, float radius)
        {
            float d = radius * 2;
            var p = new GraphicsPath();
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }
    }
}
