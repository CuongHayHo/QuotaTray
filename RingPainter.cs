using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace QuotaTray;

public static class RingPainter
{
    private static readonly Color ColorHigh = Color.FromArgb(0x3D, 0xD6, 0x8C);
    private static readonly Color ColorMedium = Color.FromArgb(0xF5, 0xB8, 0x3D);
    private static readonly Color ColorLow = Color.FromArgb(0xFF, 0x6B, 0x6B);
    private static readonly Color ColorAlertGray = Color.FromArgb(0x9A, 0x9A, 0x9A);
    private static readonly Color ColorAlertBadge = Color.FromArgb(0xE5, 0x48, 0x4D);
    private static readonly Color ColorAlertOutlineDark = Color.FromArgb(0x20, 0x20, 0x20);
    private static readonly Color ColorAlertOutlineLight = Color.FromArgb(0xFF, 0xFF, 0xFF);

    public static void DrawRings(
        Graphics g,
        RectangleF box,
        int? fiveHour,
        int? weekly,
        bool darkBackground,
        bool alert = false)
    {
        float s = Math.Min(box.Width, box.Height);
        if (s <= 2f)
        {
            return;
        }

        var prevSmooth = g.SmoothingMode;
        var prevOffset = g.PixelOffsetMode;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;

        try
        {
            float cx = box.X + box.Width / 2f;
            float cy = box.Y + box.Height / 2f;

            float wo = 0.11f * s;
            float ro = s / 2f - wo / 2f - 0.5f;

            float gap = 0.07f * s;
            float wi = 0.15f * s;
            float ri = ro - wo / 2f - gap - wi / 2f;

            Color trackColor = Palette.ForMode(darkBackground).RingTrack;

            if (ro > 0.5f && wo > 0.2f)
            {
                DrawSingleRing(g, cx, cy, ro, wo, fiveHour, trackColor, alert);
            }

            if (ri > 0.5f && wi > 0.2f)
            {
                DrawSingleRing(g, cx, cy, ri, wi, weekly, trackColor, alert);
            }

            if (alert)
            {
                DrawAlertBadge(g, box, s, darkBackground);
            }
        }
        finally
        {
            g.SmoothingMode = prevSmooth;
            g.PixelOffsetMode = prevOffset;
        }
    }

    public static Color GetArcColor(int percent)
    {
        if (percent >= 50)
        {
            return ColorHigh;
        }

        if (percent >= 20)
        {
            return ColorMedium;
        }

        return ColorLow;
    }

    private static void DrawSingleRing(
        Graphics g,
        float cx,
        float cy,
        float radius,
        float strokeWidth,
        int? remainingPercent,
        Color trackColor,
        bool alert)
    {
        var rect = new RectangleF(cx - radius, cy - radius, radius * 2f, radius * 2f);

        using (var trackPen = new Pen(trackColor, strokeWidth))
        {
            g.DrawEllipse(trackPen, rect);
        }

        if (!remainingPercent.HasValue)
        {
            return;
        }

        int pct = Math.Clamp(remainingPercent.Value, 0, 100);
        if (pct <= 0)
        {
            return;
        }

        Color arcColor = alert ? ColorAlertGray : GetArcColor(pct);
        using var arcPen = new Pen(arcColor, strokeWidth);

        if (pct >= 100)
        {
            g.DrawEllipse(arcPen, rect);
        }
        else
        {
            arcPen.StartCap = LineCap.Round;
            arcPen.EndCap = LineCap.Round;
            float sweep = 360f * pct / 100f;
            g.DrawArc(arcPen, rect, -90f, sweep);
        }
    }

    private static void DrawAlertBadge(Graphics g, RectangleF box, float s, bool darkBackground)
    {
        float d = 0.46f * s;
        if (d < 4f)
        {
            return;
        }

        float r = d / 2f;
        float bx = box.Right - 0.23f * s;
        float by = box.Bottom - 0.23f * s;

        var badgeRect = new RectangleF(bx - r, by - r, d, d);
        var drawRect = RectangleF.Inflate(badgeRect, -0.5f, -0.5f);
        if (drawRect.Width <= 1f || drawRect.Height <= 1f)
        {
            return;
        }

        Color outlineColor = darkBackground ? ColorAlertOutlineDark : ColorAlertOutlineLight;

        using (var fillBrush = new SolidBrush(ColorAlertBadge))
        {
            g.FillEllipse(fillBrush, drawRect);
        }

        using (var outlinePen = new Pen(outlineColor, 1f))
        {
            g.DrawEllipse(outlinePen, drawRect);
        }

        float w = Math.Max(1.5f, 0.15f * d);
        float barY1 = by - 0.31f * d + w / 2f;
        float barY2 = by + 0.02f * d - w / 2f;
        if (barY2 > barY1)
        {
            using var barPen = new Pen(Color.White, w)
            {
                StartCap = LineCap.Round,
                EndCap = LineCap.Round
            };
            g.DrawLine(barPen, bx, barY1, bx, barY2);
        }

        float dotCy = by + 0.31f * d - w / 2f;
        using var dotBrush = new SolidBrush(Color.White);
        g.FillEllipse(dotBrush, bx - w / 2f, dotCy - w / 2f, w, w);
    }

    public static (Icon Icon, IntPtr Handle) CreateRingsIcon(
        int? fiveHour,
        int? weekly,
        bool darkBackground = true,
        bool alert = false)
    {
        using var bmp = new Bitmap(32, 32, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.Transparent);
            DrawRings(g, new RectangleF(0, 0, 32, 32), fiveHour, weekly, darkBackground, alert);
        }

        IntPtr hIcon = bmp.GetHicon();
        Icon icon = Icon.FromHandle(hIcon);
        return (icon, hIcon);
    }

    public static (Icon Icon, IntPtr Handle) CreateAppIcon()
    {
        return CreateRingsIcon(fiveHour: 80, weekly: 60, darkBackground: true);
    }

    public static GraphicsPath CreateRoundedRectPath(RectangleF bounds, float radius)
    {
        var path = new GraphicsPath();
        float r = Math.Min(radius, Math.Min(bounds.Width, bounds.Height) / 2f);
        if (r <= 0.1f)
        {
            path.AddRectangle(bounds);
            path.CloseFigure();
            return path;
        }

        float d = r * 2f;
        path.AddArc(bounds.X, bounds.Y, d, d, 180, 90);
        path.AddArc(bounds.Right - d, bounds.Y, d, d, 270, 90);
        path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
        path.AddArc(bounds.X, bounds.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}
