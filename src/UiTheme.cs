using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

static class UiPalette
{
    // Modern Crisp Porcelain Light Theme with clear borders and elevation
    public static readonly Color WindowBg = Color.FromArgb(241, 245, 249);
    public static readonly Color SidebarBg = Color.FromArgb(248, 250, 252);
    public static readonly Color TitleBarBg = Color.FromArgb(255, 255, 255);
    public static readonly Color Surface = Color.FromArgb(255, 255, 255);
    public static readonly Color SurfaceAlt = Color.FromArgb(248, 250, 252);
    public static readonly Color SurfaceHover = Color.FromArgb(238, 242, 248);
    public static readonly Color SurfaceDown = Color.FromArgb(226, 232, 240);
    public static readonly Color InputBg = Color.FromArgb(248, 250, 252);
    public static readonly Color Border = Color.FromArgb(209, 219, 232);
    public static readonly Color BorderStrong = Color.FromArgb(148, 163, 184);

    public static readonly Color Accent = Color.FromArgb(37, 99, 235);
    public static readonly Color AccentHover = Color.FromArgb(59, 130, 246);
    public static readonly Color AccentDown = Color.FromArgb(29, 78, 216);
    public static readonly Color AccentSoftBg = Color.FromArgb(239, 246, 255);
    public static readonly Color AccentSoftText = Color.FromArgb(29, 78, 216);

    public static readonly Color Success = Color.FromArgb(5, 150, 105);
    public static readonly Color SuccessHover = Color.FromArgb(16, 185, 129);
    public static readonly Color SuccessText = Color.FromArgb(4, 120, 87);

    public static readonly Color Danger = Color.FromArgb(220, 38, 38);
    public static readonly Color DangerHover = Color.FromArgb(239, 68, 68);
    public static readonly Color WarningText = Color.FromArgb(217, 119, 6);

    public static readonly Color TextPrimary = Color.FromArgb(15, 23, 42);
    public static readonly Color TextSecondary = Color.FromArgb(71, 85, 105);
    public static readonly Color TextMuted = Color.FromArgb(148, 163, 184);

    public static readonly Color GridHeaderBg = Color.FromArgb(241, 245, 249);
    public static readonly Color GridHeaderText = Color.FromArgb(51, 65, 85);
    public static readonly Color GridLine = Color.FromArgb(238, 242, 247);
    public static readonly Color GridRowEven = Color.FromArgb(255, 255, 255);
    public static readonly Color GridRowOdd = Color.FromArgb(249, 251, 253);
    public static readonly Color GridSelect = Color.FromArgb(239, 246, 255);
    public static readonly Color GridSelectText = Color.FromArgb(30, 58, 138);

    public static float DpiScale = 1f;
    public static int S(int px) { return Math.Max(1, (int)Math.Round(px * DpiScale)); }

    public static GraphicsPath RoundedRect(Rectangle rect, int radius)
    {
        var path = new GraphicsPath();
        int r = Math.Max(1, Math.Min(radius, Math.Min(rect.Width, rect.Height) / 2));
        int d = r * 2;
        path.AddArc(rect.X, rect.Y, d, d, 180, 90);
        path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
        path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
        path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}

enum ModernButtonTone
{
    Default,
    Primary,
    Success,
    Danger,
    Subtle
}

sealed class ModernButton : Control
{
    bool hover;
    bool pressed;
    public ModernButtonTone Tone { get; set; }
    public int Radius { get; set; }
    public bool SelectedPill { get; set; }

    public ModernButton()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint | ControlStyles.Selectable, true);
        Cursor = Cursors.Hand;
        Radius = 7;
        Tone = ModernButtonTone.Default;
        Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Regular);
        ForeColor = UiPalette.TextPrimary;
        Size = new Size(96, 34);
    }

    protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hover = false; pressed = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) { pressed = true; Invalidate(); } base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { pressed = false; Invalidate(); base.OnMouseUp(e); }
    protected override void OnEnabledChanged(EventArgs e) { Cursor = Enabled ? Cursors.Hand : Cursors.Default; Invalidate(); base.OnEnabledChanged(e); }
    protected override void OnTextChanged(EventArgs e) { Invalidate(); base.OnTextChanged(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        g.Clear(Parent != null ? Parent.BackColor : UiPalette.WindowBg);

        Color fill, border, fg;
        if (!Enabled)
        {
            fill = Color.FromArgb(241, 245, 249);
            border = Color.FromArgb(226, 232, 240);
            fg = UiPalette.TextMuted;
        }
        else if (SelectedPill)
        {
            fill = UiPalette.AccentSoftBg;
            border = Color.FromArgb(147, 197, 253);
            fg = UiPalette.AccentSoftText;
        }
        else
        {
            switch (Tone)
            {
                case ModernButtonTone.Primary:
                    fill = pressed ? UiPalette.AccentDown : (hover ? UiPalette.AccentHover : UiPalette.Accent);
                    border = UiPalette.AccentDown;
                    fg = Color.White;
                    break;
                case ModernButtonTone.Success:
                    fill = pressed ? Color.FromArgb(4, 120, 87) : (hover ? UiPalette.SuccessHover : UiPalette.Success);
                    border = Color.FromArgb(4, 120, 87);
                    fg = Color.White;
                    break;
                case ModernButtonTone.Danger:
                    fill = pressed ? Color.FromArgb(185, 28, 28) : (hover ? UiPalette.DangerHover : UiPalette.Danger);
                    border = Color.FromArgb(185, 28, 28);
                    fg = Color.White;
                    break;
                case ModernButtonTone.Subtle:
                    fill = pressed ? UiPalette.SurfaceDown : (hover ? UiPalette.SurfaceHover : UiPalette.SurfaceAlt);
                    border = hover ? UiPalette.BorderStrong : UiPalette.Border;
                    fg = hover ? UiPalette.TextPrimary : UiPalette.TextSecondary;
                    break;
                default:
                    fill = pressed ? UiPalette.SurfaceDown : (hover ? UiPalette.SurfaceHover : UiPalette.Surface);
                    border = hover ? UiPalette.BorderStrong : UiPalette.Border;
                    fg = UiPalette.TextPrimary;
                    break;
            }
        }

        var rect = new Rectangle(0, 0, Width - 1, Height - 1);
        using (var path = UiPalette.RoundedRect(rect, UiPalette.S(Radius)))
        using (var br = new SolidBrush(fill))
        using (var pen = new Pen(border, 1f))
        {
            g.FillPath(br, path);
            g.DrawPath(pen, path);
        }

        TextRenderer.DrawText(g, Text, Font, rect, fg, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }
}

sealed class RoundedCard : Panel
{
    public int Radius { get; set; }
    public Color FillColor { get; set; }
    public Color BorderColor { get; set; }

    public RoundedCard()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        Radius = 9;
        FillColor = UiPalette.Surface;
        BorderColor = UiPalette.Border;
        BackColor = UiPalette.Surface;
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Parent != null ? Parent.BackColor : UiPalette.WindowBg);
        var rect = new Rectangle(0, 0, Width - 1, Height - 1);
        using (var path = UiPalette.RoundedRect(rect, UiPalette.S(Radius)))
        using (var br = new SolidBrush(FillColor))
        using (var pen = new Pen(BorderColor, 1f))
        {
            g.FillPath(br, path);
            g.DrawPath(pen, path);
        }
    }
}

sealed class StatMetricCard : Control
{
    public string Caption { get; set; }
    public string ValueText { get; set; }
    public Color AccentColor { get; set; }

    public StatMetricCard()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        Caption = "";
        ValueText = "";
        AccentColor = UiPalette.TextPrimary;
        Size = new Size(220, 54);
    }

    public void UpdateMetric(string caption, string value, Color accent)
    {
        Caption = caption ?? "";
        ValueText = value ?? "";
        AccentColor = accent;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        g.Clear(Parent != null ? Parent.BackColor : UiPalette.WindowBg);

        var rect = new Rectangle(0, 0, Width - 1, Height - 1);
        using (var path = UiPalette.RoundedRect(rect, UiPalette.S(9)))
        using (var br = new SolidBrush(UiPalette.Surface))
        using (var pen = new Pen(UiPalette.Border, 1f))
        {
            g.FillPath(br, path);
            g.DrawPath(pen, path);
        }

        int barX = UiPalette.S(11), barY = UiPalette.S(12), barW = Math.Max(3, UiPalette.S(3));
        using (var bar = new SolidBrush(AccentColor))
            g.FillRectangle(bar, barX, barY, barW, Math.Max(8, Height - barY * 2));

        int tx = UiPalette.S(22), padR = UiPalette.S(10);
        int capH = UiPalette.S(18), valY = UiPalette.S(25), valH = Math.Max(18, Height - valY - UiPalette.S(6));
        using (var fCap = new Font("Microsoft YaHei UI", 8.2F, FontStyle.Regular))
        using (var fVal = new Font("Microsoft YaHei UI", 10F, FontStyle.Bold))
        {
            TextRenderer.DrawText(g, Caption, fCap, new Rectangle(tx, UiPalette.S(6), Width - tx - padR, capH), UiPalette.TextSecondary, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            TextRenderer.DrawText(g, ValueText, fVal, new Rectangle(tx, valY, Width - tx - padR, valH), AccentColor, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }
    }
}

sealed class SlimProgressBar : Control
{
    double ratio;
    bool isActive;
    string labelText = "";

    public double Ratio
    {
        get { return ratio; }
        set
        {
            double clamped = Math.Max(0.0, Math.Min(1.0, value));
            if (Math.Abs(clamped - ratio) > 0.0005) { ratio = clamped; Invalidate(); }
        }
    }

    public bool IsActive
    {
        get { return isActive; }
        set { if (isActive != value) { isActive = value; Invalidate(); } }
    }

    bool isStopped;
    // 「已停止」视觉态：改用中性灰蓝填充，与「翻译完成」的蓝绿渐变明确区分
    public bool IsStopped
    {
        get { return isStopped; }
        set { if (isStopped != value) { isStopped = value; Invalidate(); } }
    }

    public string LabelText
    {
        get { return labelText; }
        set { string s = value ?? ""; if (labelText != s) { labelText = s; Invalidate(); } }
    }

    // 流光扫动动画已按用户要求移除：进度条保持静态纯色，不再来回闪动。
    // 保留空实现以兼容主窗体定时器调用，避免无谓重绘。
    public void AdvancePulse()
    {
    }

    public SlimProgressBar()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        Height = 22;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Parent != null ? Parent.BackColor : UiPalette.WindowBg);

        int barH = Math.Max(8, Height - 2);
        var track = new Rectangle(0, 1, Math.Max(4, Width - 1), barH - 1);
        int rad = Math.Min(barH / 2, UiPalette.S(8));
        using (var tp = UiPalette.RoundedRect(track, rad))
        {
            using (var tb = new SolidBrush(isActive ? Color.FromArgb(219, 234, 254) : Color.FromArgb(226, 232, 240)))
                g.FillPath(tb, tp);

            g.SetClip(tp);
            int fillW = (int)Math.Round(track.Width * ratio);
            if (isActive && fillW < UiPalette.S(18)) fillW = Math.Min(track.Width, UiPalette.S(18));
            if (fillW > 2)
            {
                var bar = new Rectangle(track.X, track.Y, Math.Min(track.Width, fillW), track.Height);
                using (var bp = UiPalette.RoundedRect(bar, rad))
                {
                    if (isStopped)
                    {
                        using (var sb = new SolidBrush(Color.FromArgb(148, 163, 184)))
                            g.FillPath(sb, bp);
                    }
                    else
                    {
                        using (var lg = new LinearGradientBrush(new Rectangle(0, 0, Math.Max(4, Width), Math.Max(2, Height)), UiPalette.Accent, UiPalette.SuccessHover, 0f))
                            g.FillPath(lg, bp);
                    }
                }
            }
            g.ResetClip();

            using (var borderPen = new Pen(isActive ? Color.FromArgb(147, 197, 253) : UiPalette.Border, 1f))
                g.DrawPath(borderPen, tp);
        }

        string text = !string.IsNullOrWhiteSpace(labelText)
            ? labelText
            : (ratio > 0 ? ("当前进度 " + (int)Math.Round(ratio * 100) + "%") : "");
        if (!string.IsNullOrEmpty(text))
        {
            using (var f = new Font("Microsoft YaHei UI", 8.2F, isActive ? FontStyle.Bold : FontStyle.Regular))
            {
                Color fg = (ratio >= 0.48 && !string.IsNullOrEmpty(text)) ? Color.White : UiPalette.TextPrimary;
                if (isActive && ratio < 0.48) fg = UiPalette.AccentSoftText;
                TextRenderer.DrawText(g, text, f, new Rectangle(UiPalette.S(10), 0, Math.Max(20, Width - UiPalette.S(20)), Height), fg, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }
        }
    }
}

sealed class DoubleBufferedGrid : DataGridView
{
    public DoubleBufferedGrid()
    {
        DoubleBuffered = true;
    }
}

sealed class SideNavItem : Control
{
    bool hover;
    public bool Active { get; set; }
    public string BadgeText { get; set; }

    public SideNavItem()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        Cursor = Cursors.Hand;
        Size = new Size(196, 36);
        Font = new Font("Microsoft YaHei UI", 9.2F, FontStyle.Regular);
        BadgeText = "";
    }

    protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        g.Clear(Parent != null ? Parent.BackColor : UiPalette.SidebarBg);

        int padX = UiPalette.S(10);
        var rect = new Rectangle(padX, 1, Width - padX * 2, Height - 2);
        if (Active || hover)
        {
            Color bg = Active ? UiPalette.AccentSoftBg : UiPalette.SurfaceHover;
            using (var path = UiPalette.RoundedRect(rect, UiPalette.S(7)))
            using (var br = new SolidBrush(bg))
                g.FillPath(br, path);
        }

        if (Active)
        {
            int barW = Math.Max(3, UiPalette.S(3)), barPadY = UiPalette.S(8);
            using (var bar = new SolidBrush(UiPalette.Accent))
                g.FillRectangle(bar, padX, barPadY, barW, Math.Max(8, Height - barPadY * 2));
        }

        Color fg = Active ? UiPalette.AccentSoftText : (hover ? UiPalette.TextPrimary : UiPalette.TextSecondary);
        int textX = UiPalette.S(24), badgeReserve = UiPalette.S(56);
        using (var font = new Font("Microsoft YaHei UI", 9.2F, Active ? FontStyle.Bold : FontStyle.Regular))
            TextRenderer.DrawText(g, Text, font, new Rectangle(textX, 0, Width - textX - badgeReserve, Height), fg, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

        if (!string.IsNullOrEmpty(BadgeText))
        {
            int bw = UiPalette.S(36), bh = UiPalette.S(20);
            var badgeRect = new Rectangle(Width - padX - bw - UiPalette.S(6), (Height - bh) / 2, bw, bh);
            using (var bp = UiPalette.RoundedRect(badgeRect, bh / 2))
            using (var bb = new SolidBrush(Color.FromArgb(254, 243, 199)))
            using (var pen = new Pen(Color.FromArgb(245, 158, 11), 1f))
            {
                g.FillPath(bb, bp);
                g.DrawPath(pen, bp);
            }
            using (var bf = new Font("Microsoft YaHei UI", 7.8F, FontStyle.Bold))
                TextRenderer.DrawText(g, BadgeText, bf, badgeRect, UiPalette.WarningText, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }
    }
}

sealed class RoundedInput : Panel
{
    public TextBox Inner { get; private set; }
    bool focused;
    public int Radius { get; set; }

    public RoundedInput(string placeholder = "")
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        Radius = 7;
        BackColor = UiPalette.InputBg;
        Inner = new TextBox
        {
            BorderStyle = BorderStyle.None,
            BackColor = UiPalette.InputBg,
            ForeColor = UiPalette.TextPrimary,
            Font = new Font("Microsoft YaHei UI", 9.2F)
        };
        Inner.GotFocus += delegate { focused = true; Invalidate(); };
        Inner.LostFocus += delegate { focused = false; Invalidate(); };
        Controls.Add(Inner);
        Resize += delegate { PositionInner(); };
    }

    void PositionInner()
    {
        int px = UiPalette.S(10);
        int py = Math.Max(2, (Height - Inner.Height) / 2);
        Inner.SetBounds(px, py, Math.Max(20, Width - px * 2), Inner.Height);
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Parent != null ? Parent.BackColor : UiPalette.Surface);
        var rect = new Rectangle(0, 0, Width - 1, Height - 1);
        Color border = focused ? UiPalette.Accent : UiPalette.BorderStrong;
        Color fill = focused ? Color.White : UiPalette.InputBg;
        Inner.BackColor = fill;
        using (var path = UiPalette.RoundedRect(rect, UiPalette.S(Radius)))
        using (var br = new SolidBrush(fill))
        using (var pen = new Pen(border, focused ? 1.5f : 1f))
        {
            g.FillPath(br, path);
            g.DrawPath(pen, path);
        }
    }
}
