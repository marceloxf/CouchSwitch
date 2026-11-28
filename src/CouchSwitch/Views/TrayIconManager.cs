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
        (_appIcon, WindowIconSource) = CreateProgrammaticIcons();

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

    private static (Drawing.Icon Icon, ImageSource WpfSource) CreateProgrammaticIcons()
    {
        using var bmp = new Drawing.Bitmap(64, 64);
        using (var g = Drawing.Graphics.FromImage(bmp))
        {
            g.SmoothingMode = Drawing2D.SmoothingMode.AntiAlias;
            g.Clear(Drawing.Color.Transparent);

            using var bgBrush = new Drawing2D.LinearGradientBrush(
                new Drawing.Rectangle(0, 0, 64, 64),
                Drawing.Color.FromArgb(99, 102, 241),
                Drawing.Color.FromArgb(14, 165, 233),
                45f);

            using var bgPath = CreateRoundedRect(new Drawing.Rectangle(4, 4, 56, 56), 14);
            g.FillPath(bgBrush, bgPath);

            // Draw minimalist TV screen
            using var tvPen = new Drawing.Pen(Drawing.Color.White, 4f);
            using var screenPath = CreateRoundedRect(new Drawing.Rectangle(14, 16, 36, 24), 5);
            g.DrawPath(tvPen, screenPath);

            // TV stand
            using var standPen = new Drawing.Pen(Drawing.Color.White, 4f)
            {
                StartCap = Drawing2D.LineCap.Round,
                EndCap = Drawing2D.LineCap.Round
            };
            g.DrawLine(standPen, 24, 47, 40, 47);
            g.DrawLine(standPen, 32, 40, 32, 47);

            // Cyan glow accent inside TV
            using var dotBrush = new Drawing.SolidBrush(Drawing.Color.FromArgb(165, 243, 252));
            g.FillEllipse(dotBrush, 28, 24, 8, 8);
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
