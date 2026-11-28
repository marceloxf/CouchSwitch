using CouchSwitch.Services;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace CouchSwitch.Views;

public sealed class TrayIconManager : IDisposable
{
    private readonly Forms.NotifyIcon _notifyIcon;
    private readonly Forms.ToolStripMenuItem _statusItem;

    public event Action? OpenDashboardRequested;
    public event Action? SwitchToCouchRequested;
    public event Action? SwitchToDeskRequested;
    public event Action? ExitApplicationRequested;

    public TrayIconManager()
    {
        var menu = new Forms.ContextMenuStrip
        {
            BackColor = Drawing.Color.FromArgb(22, 27, 38),
            ForeColor = Drawing.Color.FromArgb(241, 245, 249),
            ShowImageMargin = false
        };

        _statusItem = new Forms.ToolStripMenuItem("CouchSwitch — Desk Mode")
        {
            Enabled = false,
            ForeColor = Drawing.Color.FromArgb(148, 163, 184)
        };

        var couchItem = new Forms.ToolStripMenuItem("Switch to Couch Mode (TV)");
        couchItem.Click += (_, _) => SwitchToCouchRequested?.Invoke();

        var deskItem = new Forms.ToolStripMenuItem("Return to Desk Mode");
        deskItem.Click += (_, _) => SwitchToDeskRequested?.Invoke();

        var openItem = new Forms.ToolStripMenuItem("Open CouchSwitch Dashboard");
        openItem.Click += (_, _) => OpenDashboardRequested?.Invoke();

        var exitItem = new Forms.ToolStripMenuItem("Exit CouchSwitch");
        exitItem.Click += (_, _) => ExitApplicationRequested?.Invoke();

        menu.Items.Add(_statusItem);
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(couchItem);
        menu.Items.Add(deskItem);
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(openItem);
        menu.Items.Add(exitItem);

        _notifyIcon = new Forms.NotifyIcon
        {
            Icon = Drawing.SystemIcons.Application,
            Text = "CouchSwitch — Desk Mode",
            ContextMenuStrip = menu,
            Visible = true
        };

        _notifyIcon.DoubleClick += (_, _) => OpenDashboardRequested?.Invoke();
    }

    public void UpdateModeStatus(OperatingMode mode, bool isBusy)
    {
        string label = isBusy
            ? "CouchSwitch — Switching..."
            : mode == OperatingMode.Couch
                ? "CouchSwitch — Couch Mode (TV)"
                : "CouchSwitch — Desk Mode";

        _notifyIcon.Text = label.Length > 63 ? label[..63] : label;
        _statusItem.Text = label;
    }

    public void Dispose()
    {
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
    }
}
