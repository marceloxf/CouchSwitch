using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CouchSwitch.Services;
using Drawing = System.Drawing;
using Drawing2D = System.Drawing.Drawing2D;
using Forms = System.Windows.Forms;

namespace CouchSwitch.Views;

public sealed class TrayIconManager : IDisposable
{
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    private readonly Forms.NotifyIcon _notifyIcon;
    private readonly Drawing.Icon _appIcon;
    private readonly Forms.ToolStripMenuItem _statusItem;

    public ImageSource WindowIconSource { get; }

    public event Action? OpenDashboardRequested;
    public event Action? SwitchToCouchRequested;
    public event Action? SwitchToDeskRequested;
    public event Action? ExitApplicationRequested;

    public TrayIconManager()
    {
        (_appIcon, WindowIconSource) = CreateMonochromeLogoIcons();

        var menu = new Forms.ContextMenuStrip
        {
            BackColor = Drawing.Color.FromArgb(17, 17, 17),
            ForeColor = Drawing.Color.FromArgb(237, 237, 237),
            ShowImageMargin = false
        };

        _statusItem = new Forms.ToolStripMenuItem("CouchSwitch — Desk Mode")
        {
            Enabled = false,
            ForeColor = Drawing.Color.FromArgb(138, 138, 138)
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
            Icon = _appIcon,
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

    // Generates the monochrome application and system tray icon
    private static (Drawing.Icon Icon, ImageSource WpfSource) CreateMonochromeLogoIcons()
    {
        using var bmp = new Drawing.Bitmap(64, 64);
        using (var g = Drawing.Graphics.FromImage(bmp))
        {
            g.SmoothingMode = Drawing2D.SmoothingMode.AntiAlias;
            g.Clear(Drawing.Color.Transparent);

            using var bgBrush = new Drawing.SolidBrush(Drawing.Color.FromArgb(10, 10, 10));
            using var bgPath = CreateRoundedRect(new Drawing.Rectangle(2, 2, 60, 60), 10);
            g.FillPath(bgBrush, bgPath);

            var white = Drawing.Color.FromArgb(237, 237, 237);
            using var outerPen = new Drawing.Pen(white, 3.6f);
            using var innerPen = new Drawing.Pen(white, 3.0f);
            using var fillBrush = new Drawing.SolidBrush(white);

            // Outer widescreen TV frame
            using var tvPath = CreateRoundedRect(new Drawing.Rectangle(8, 13, 48, 32), 4);
            g.DrawPath(outerPen, tvPath);

            // Angled TV feet
            using var footPen = new Drawing.Pen(white, 3.4f)
            {
                StartCap = Drawing2D.LineCap.Round,
                EndCap = Drawing2D.LineCap.Round
            };
            g.DrawLine(footPen, 19, 46, 15, 52);
            g.DrawLine(footPen, 45, 46, 49, 52);

            // Inner desk monitor frame
            using var monPath = CreateRoundedRect(new Drawing.Rectangle(21, 21, 22, 14), 3);
            g.DrawPath(innerPen, monPath);

            // Monitor central stand resting on TV inner bottom edge
            g.DrawLine(innerPen, 32, 35, 32, 43);
            g.FillRectangle(fillBrush, 26, 41, 12, 3);
        }

        IntPtr hIcon = bmp.GetHicon();
        try
        {
            using var tempIcon = Drawing.Icon.FromHandle(hIcon);
            var clonedIcon = (Drawing.Icon)tempIcon.Clone();
            var wpfSource = Imaging.CreateBitmapSourceFromHIcon(
                hIcon,
                Int32Rect.Empty,
                BitmapSizeOptions.FromEmptyOptions());
            wpfSource.Freeze();
            return (clonedIcon, wpfSource);
        }
        finally
        {
            DestroyIcon(hIcon);
        }
    }

    private static Drawing2D.GraphicsPath CreateRoundedRect(Drawing.Rectangle bounds, int radius)
    {
        int d = radius * 2;
        var path = new Drawing2D.GraphicsPath();
        path.AddArc(bounds.X, bounds.Y, d, d, 180, 90);
        path.AddArc(bounds.Right - d, bounds.Y, d, d, 270, 90);
        path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
        path.AddArc(bounds.X, bounds.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    public void Dispose()
    {
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _appIcon.Dispose();
    }
}
