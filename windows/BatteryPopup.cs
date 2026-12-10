using System.Drawing;
using System.Windows.Forms;
using System.Drawing.Drawing2D;

namespace SoundBaton;

/// <summary>A small card above the tray showing left / right / case battery, like the iPhone AirPods card.</summary>
internal sealed class BatteryPopup : Form
{
    private PodStatus? _st;
    private bool _connected;
    private readonly System.Windows.Forms.Timer _hide = new() { Interval = 7000 };
    private readonly Action _toggleConnect;
    private Rectangle _button;

    private static readonly Color Bg = Color.FromArgb(32, 32, 36);
    private static readonly Color Fg = Color.FromArgb(242, 242, 247);
    private static readonly Color Dim = Color.FromArgb(152, 152, 160);
    private static readonly Color Green = Color.FromArgb(48, 209, 88);
    private static readonly Color Amber = Color.FromArgb(255, 159, 10);
    private static readonly Color Red = Color.FromArgb(255, 69, 58);
    private static readonly Color Blue = Color.FromArgb(10, 132, 255);

    public BatteryPopup(Action toggleConnect)
    {
        _toggleConnect = toggleConnect;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        BackColor = Bg;
        DoubleBuffered = true;
        Size = new Size(S(340), S(168));
        _hide.Tick += (_, _) => { _hide.Stop(); Hide(); };
        MouseClick += OnClick;
        Deactivate += (_, _) => Hide();
    }

    private float Dpi => DeviceDpi / 96f;
    private int S(int v) => (int)Math.Round(v * Dpi);

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= 0x80;      // WS_EX_TOOLWINDOW: no Alt+Tab entry
            cp.ClassStyle |= 0x20000; // CS_DROPSHADOW
            return cp;
        }
    }

    public void UpdateStatus(PodStatus? st, bool connected)
    {
        if (st != null) _st = st;
        _connected = connected;
        if (Visible) Invalidate();
    }

    public void ShowNearTray()
    {
        var area = Screen.PrimaryScreen!.WorkingArea;
        Size = new Size(S(340), S(168));
        Location = new Point(area.Right - Width - S(12), area.Bottom - Height - S(12));
        using (var path = Rounded(new Rectangle(0, 0, Width, Height), S(16))) Region = new Region(path);
        Show();
        Invalidate();
        _hide.Stop();
        _hide.Start();
    }

    private void OnClick(object? sender, MouseEventArgs e)
    {
        var pt = new Point((int)(e.X / Dpi), (int)(e.Y / Dpi));
        if (_button.Contains(pt)) { _toggleConnect(); _hide.Stop(); _hide.Start(); }
        else Hide();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        g.ScaleTransform(Dpi, Dpi); // everything below is in 96-dpi units

        using var title = new Font("Segoe UI Semibold", 15f, GraphicsUnit.Pixel);
        using var small = new Font("Segoe UI", 12f, GraphicsUnit.Pixel);
        using var big = new Font("Segoe UI Semibold", 16f, GraphicsUnit.Pixel);
        using var fg = new SolidBrush(Fg);
        using var dim = new SolidBrush(Dim);

        g.DrawString(_st?.ModelName ?? "AirPods", title, fg, 16, 12);
        g.DrawString(_connected ? "Connected to this PC" : "Not connected to this PC", small, dim, 16, 34);

        // connect / disconnect pill
        const int W = 340;
        _button = new Rectangle(W - 116, 14, 100, 28);
        using (var pill = Rounded(_button, 14))
        using (var pb = new SolidBrush(_connected ? Color.FromArgb(58, 58, 64) : Blue))
            g.FillPath(pb, pill);
        using (var center = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
        using (var white = new SolidBrush(Color.White))
            g.DrawString(_connected ? "Disconnect" : "Connect", small, white, _button, center);

        if (_st == null)
        {
            g.DrawString("Open the case near your PC to see battery.", small, dim, 16, 92);
            return;
        }

        var cols = new (string label, int? pct, bool charging, bool inEar)[]
        {
            ("Left", _st.Left, _st.LeftCharging, _st.LeftInEar),
            ("Right", _st.Right, _st.RightCharging, _st.RightInEar),
            ("Case", _st.Case, _st.CaseCharging, false),
        };
        int colW = (W - 32) / 3;
        for (int i = 0; i < cols.Length; i++)
        {
            var (label, pct, charging, inEar) = cols[i];
            int x = 16 + i * colW;
            g.DrawString(label + (inEar ? " • in ear" : ""), small, dim, x, 66);
            string value = pct is null ? "—" : $"{pct}%";
            g.DrawString(value + (charging ? " ⚡" : ""), big, fg, x, 86);

            var track = new Rectangle(x, 122, colW - 18, 8);
            using (var tp = Rounded(track, 4)) using (var tb = new SolidBrush(Color.FromArgb(58, 58, 64))) g.FillPath(tb, tp);
            if (pct is int p && p > 0)
            {
                var fill = new Rectangle(x, 122, Math.Max(8, (colW - 18) * p / 100), 8);
                var c = charging ? Green : p <= 10 ? Red : p <= 20 ? Amber : Green;
                using var fp = Rounded(fill, 4);
                using var fb = new SolidBrush(c);
                g.FillPath(fb, fp);
            }
        }
        g.DrawString("Ctrl+Alt+A connects / disconnects", small, dim, 16, 140);
    }

    private static GraphicsPath Rounded(Rectangle r, int radius)
    {
        int d = radius * 2;
        var p = new GraphicsPath();
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }
}
