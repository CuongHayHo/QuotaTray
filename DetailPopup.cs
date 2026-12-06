using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;

namespace QuotaTray;

public sealed class DetailPopup : Form
{
    private Palette _palette;
    private QuotaGroup? _group;
    private Rectangle _anchorScreen;
    private TaskbarEdge _taskbarEdge = TaskbarEdge.Top;
    private int _refreshMinutes = 5;

    public DetailPopup()
    {
        _palette = Palette.Current();

        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        DoubleBuffered = true;
        BackColor = _palette.CardBack;
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= NativeMethods.WS_EX_NOACTIVATE
                        | NativeMethods.WS_EX_TOOLWINDOW
                        | NativeMethods.WS_EX_TOPMOST;
            return cp;
        }
    }

    protected override bool ShowWithoutActivation => true;

    public void SetRefreshMinutes(int refreshMinutes)
    {
        _refreshMinutes = Math.Clamp(refreshMinutes, 1, 240);
        if (Visible && _group is not null)
        {
            LayoutAndPosition();
            Invalidate();
        }
    }

    public void RefreshTheme()
    {
        _palette = Palette.Current();
        BackColor = _palette.CardBack;
        if (Visible)
        {
            Invalidate();
        }
    }

    public void UpdateGroups(List<QuotaGroup> groups)
    {
        if (_group is null)
        {
            return;
        }

        var updated = groups.FirstOrDefault(g => g.Name.Equals(_group.Name, StringComparison.OrdinalIgnoreCase));
        if (updated is not null)
        {
            _group = updated;
            if (Visible)
            {
                LayoutAndPosition();
                Invalidate();
            }
        }
    }

    public void ShowForGroup(QuotaGroup group, Rectangle anchorScreen, TaskbarEdge taskbarEdge)
    {
        _group = group;
        _anchorScreen = anchorScreen;
        _taskbarEdge = taskbarEdge;
        _palette = Palette.Current();
        BackColor = _palette.CardBack;

        LayoutAndPosition();

        if (!Visible)
        {
            Show();
        }

        NativeMethods.SetWindowPos(
            Handle,
            NativeMethods.HWND_TOPMOST,
            Left,
            Top,
            Width,
            Height,
            NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_SHOWWINDOW);

        Invalidate();
    }

    private void LayoutAndPosition()
    {
        if (_group is null)
        {
            return;
        }

        float scale = Math.Max(1f, DeviceDpi / 96f);
        float pad = 12f * scale;
        int gap = (int)Math.Round(6f * scale);
        float minContentW = 210f * scale;

        var screen = Screen.FromRectangle(_anchorScreen);
        var work = screen.WorkingArea;
        float maxContentW = Math.Max(minContentW, work.Width - gap * 2 - pad * 2f);

        using var titleFont = CreateFont(9f, scale);
        using var bodyFont = CreateFont(9f, scale);
        using var footerFont = CreateFont(8f, scale);
        using var bmp = new Bitmap(1, 1, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.TextRenderingHint = TextRenderingHint.AntiAlias;

        DateTime now = DateTime.Now;
        var (row5h, rowWk, failureLine, footer, errorText) = BuildTextLines(_group, now);

        string line5h = $"5-hour: {row5h}";
        string lineWk = $"Weekly: {rowWk}";

        float wTitle = g.MeasureString(_group.Name, titleFont).Width;
        float w5h = g.MeasureString(line5h, bodyFont).Width;
        float wWk = g.MeasureString(lineWk, bodyFont).Width;
        float wFailure = string.IsNullOrWhiteSpace(failureLine)
            ? 0f
            : Math.Min(g.MeasureString(failureLine, footerFont).Width, 420f * scale);
        float wFooter = g.MeasureString(footer, footerFont).Width;
        float wError = string.IsNullOrWhiteSpace(errorText)
            ? 0f
            : Math.Min(g.MeasureString(errorText, footerFont).Width, 420f * scale);

        float measuredW = Math.Max(
            Math.Max(wTitle, wFooter),
            Math.Max(Math.Max(w5h, wWk), Math.Max(wFailure, wError)));

        float contentW = Math.Clamp((float)Math.Ceiling(measuredW) + 4f * scale, minContentW, maxContentW);
        var layoutLimit = new SizeF(contentW, float.MaxValue);

        float hTitle = g.MeasureString(_group.Name, titleFont, layoutLimit).Height;
        float h5h = g.MeasureString(line5h, bodyFont, layoutLimit).Height;
        float hWk = g.MeasureString(lineWk, bodyFont, layoutLimit).Height;
        float hFailure = 0f;
        if (!string.IsNullOrWhiteSpace(failureLine))
        {
            hFailure = 4f * scale + g.MeasureString(failureLine, footerFont, layoutLimit).Height;
        }

        float hFooter = g.MeasureString(footer, footerFont, layoutLimit).Height;

        float hError = 0f;
        if (!string.IsNullOrWhiteSpace(errorText))
        {
            hError = 4f * scale + g.MeasureString(errorText, footerFont, layoutLimit).Height;
        }

        float totalH = pad
            + hTitle + 6f * scale
            + h5h + 3f * scale
            + hWk
            + hFailure
            + 8f * scale
            + hFooter
            + hError
            + pad;

        int popupW = (int)Math.Ceiling(contentW + pad * 2f);
        int popupH = (int)Math.Ceiling(totalH);

        int x;
        int y;

        switch (_taskbarEdge)
        {
            case TaskbarEdge.Top:
                x = _anchorScreen.Left;
                y = _anchorScreen.Bottom + gap;
                break;
            case TaskbarEdge.Bottom:
                x = _anchorScreen.Left;
                y = _anchorScreen.Top - popupH - gap;
                break;
            case TaskbarEdge.Left:
                x = _anchorScreen.Right + gap;
                y = _anchorScreen.Top;
                break;
            case TaskbarEdge.Right:
                x = _anchorScreen.Left - popupW - gap;
                y = _anchorScreen.Top;
                break;
            default:
                x = _anchorScreen.Left;
                y = _anchorScreen.Bottom + gap;
                break;
        }

        if (x + popupW > work.Right - gap)
        {
            x = work.Right - popupW - gap;
        }

        if (x < work.Left + gap)
        {
            x = work.Left + gap;
        }

        if (y + popupH > work.Bottom - gap)
        {
            y = work.Bottom - popupH - gap;
        }

        if (y < work.Top + gap)
        {
            y = work.Top + gap;
        }

        Bounds = new Rectangle(x, y, popupW, popupH);
        UpdateRoundedRegion(scale);
    }

    private void UpdateRoundedRegion(float scale)
    {
        if (Width <= 0 || Height <= 0)
        {
            return;
        }

        float radius = 10f * scale;
        using var path = RingPainter.CreateRoundedRectPath(new RectangleF(0f, 0f, Width, Height), radius);
        var oldRegion = Region;
        Region = new Region(path);
        oldRegion?.Dispose();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;

        float scale = Math.Max(1f, DeviceDpi / 96f);
        float radius = 10f * scale;

        var prevSmooth = g.SmoothingMode;
        var prevOffset = g.PixelOffsetMode;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;

        try
        {
            using (var fillBrush = new SolidBrush(_palette.CardBack))
            {
                g.FillRectangle(fillBrush, ClientRectangle);
            }

            var borderRect = new RectangleF(0.75f, 0.75f, Width - 1.5f, Height - 1.5f);
            if (borderRect.Width > 1f && borderRect.Height > 1f)
            {
                float borderRadius = Math.Max(0f, radius - 0.75f);
                Color borderColor = _palette.IsDark ? _palette.Divider : _palette.CardBorderBottom;

                using (var borderPath = RingPainter.CreateRoundedRectPath(borderRect, borderRadius))
                using (var borderPen = new Pen(borderColor, 1f))
                {
                    g.DrawPath(borderPen, borderPath);
                }

                float rad = Math.Min(borderRadius, Math.Min(borderRect.Width, borderRect.Height) / 2f);
                if (rad > 0.5f)
                {
                    float d = rad * 2f;
                    using var topPath = new GraphicsPath();
                    using var topPen = new Pen(_palette.CardBorderTop, 1f)
                    {
                        StartCap = LineCap.Round,
                        EndCap = LineCap.Round
                    };
                    topPath.AddArc(borderRect.X, borderRect.Y, d, d, 195f, 75f);
                    topPath.AddArc(borderRect.Right - d, borderRect.Y, d, d, 270f, 75f);
                    g.DrawPath(topPen, topPath);

                    using var bottomPath = new GraphicsPath();
                    using var bottomPen = new Pen(_palette.CardBorderBottom, 1f)
                    {
                        StartCap = LineCap.Round,
                        EndCap = LineCap.Round
                    };
                    bottomPath.AddArc(borderRect.Right - d, borderRect.Bottom - d, d, d, 15f, 75f);
                    bottomPath.AddArc(borderRect.X, borderRect.Bottom - d, d, d, 90f, 75f);
                    g.DrawPath(bottomPen, bottomPath);
                }
            }
        }
        finally
        {
            g.SmoothingMode = prevSmooth;
            g.PixelOffsetMode = prevOffset;
        }

        if (_group is null)
        {
            return;
        }

        g.TextRenderingHint = TextRenderingHint.AntiAlias;

        float pad = 12f * scale;
        float contentW = Math.Max(40f, Width - pad * 2f);
        var layoutLimit = new SizeF(contentW, float.MaxValue);
        float y = pad;

        using var titleFont = CreateFont(9f, scale);
        using var bodyFont = CreateFont(9f, scale);
        using var footerFont = CreateFont(8f, scale);
        using var textBrush = new SolidBrush(_palette.TextPrimary);
        using var dimBrush = new SolidBrush(_palette.TextDim);
        using var errBrush = new SolidBrush(_palette.ErrorText);

        DateTime now = DateTime.Now;
        var (row5h, rowWk, failureLine, footer, errorText) = BuildTextLines(_group, now);

        float hTitle = g.MeasureString(_group.Name, titleFont, layoutLimit).Height;
        g.DrawString(_group.Name, titleFont, textBrush, new RectangleF(pad, y, contentW, hTitle + 2f));
        y += hTitle + 6f * scale;

        string line5h = $"5-hour: {row5h}";
        float h5h = g.MeasureString(line5h, bodyFont, layoutLimit).Height;
        g.DrawString(line5h, bodyFont, textBrush, new RectangleF(pad, y, contentW, h5h + 2f));
        y += h5h + 3f * scale;

        string lineWk = $"Weekly: {rowWk}";
        float hWk = g.MeasureString(lineWk, bodyFont, layoutLimit).Height;
        g.DrawString(lineWk, bodyFont, textBrush, new RectangleF(pad, y, contentW, hWk + 2f));
        y += hWk;

        if (!string.IsNullOrWhiteSpace(failureLine))
        {
            y += 4f * scale;
            float hFailure = g.MeasureString(failureLine, footerFont, layoutLimit).Height;
            g.DrawString(failureLine, footerFont, errBrush, new RectangleF(pad, y, contentW, hFailure + 2f));
            y += hFailure;
        }

        y += 8f * scale;

        float hFooter = g.MeasureString(footer, footerFont, layoutLimit).Height;
        g.DrawString(footer, footerFont, dimBrush, new RectangleF(pad, y, contentW, hFooter + 2f));
        y += hFooter;

        if (!string.IsNullOrWhiteSpace(errorText))
        {
            y += 4f * scale;
            float errH = Math.Max(20f, Height - y - pad + 4f);
            g.DrawString(errorText, footerFont, errBrush, new RectangleF(pad, y, contentW, errH));
        }
    }

    private (string Row5h, string RowWk, string? FailureLine, string Footer, string? ErrorText) BuildTextLines(QuotaGroup group, DateTime nowLocal)
    {
        string row5h;
        string rowWk;

        if (group.IsLoading)
        {
            row5h = "loading…";
            rowWk = "loading…";
        }
        else if (!group.HasData && group.Error is not null)
        {
            row5h = "error";
            rowWk = "error";
        }
        else
        {
            row5h = UiFormat.FormatWindowDetail(group.FiveHour, group.IsAgy, nowLocal);
            rowWk = UiFormat.FormatWindowDetail(group.Weekly, group.IsAgy, nowLocal);
        }

        string? failureLine = null;
        if (group.FailureStreak > 0)
        {
            string times = group.FailureStreak == 1 ? "time" : "times";
            failureLine = group.NextRetryLocal is DateTime retryLocal
                ? $"Check failed {group.FailureStreak} {times} in a row · next retry {retryLocal.ToString("HH:mm", CultureInfo.InvariantCulture)}"
                : $"Check failed {group.FailureStreak} {times} in a row";
        }

        string footer = UiFormat.FormatPopupFooter(group.UpdatedLocal, _refreshMinutes);
        string? err = string.IsNullOrWhiteSpace(group.Error) ? null : $"Error: {group.Error}";
        return (row5h, rowWk, failureLine, footer, err);
    }

    private static Font CreateFont(float pt, float scale)
    {
        float px = pt * scale * (96f / 72f);
        return AppFonts.CreateRoundedBold(px);
    }
}
