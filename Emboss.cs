using System.ComponentModel;
using System.Drawing.Drawing2D;

namespace QuotaTray;

public static class EmbossPainter
{
    public static void DrawCard(Graphics g, RectangleF r, float radius, Palette p, bool hover)
    {
        if (r.Width <= 1f || r.Height <= 1f)
        {
            return;
        }

        var prevSmooth = g.SmoothingMode;
        var prevOffset = g.PixelOffsetMode;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;

        try
        {
            // Soft shadow spread evenly on all sides (not offset downward, which made the
            // bottom corners look heavier than the top ones).
            using (var shadowPath = RingPainter.CreateRoundedRectPath(
                       RectangleF.FromLTRB(MathF.Round(r.Left) - 1f, MathF.Round(r.Top) - 1f, MathF.Round(r.Right) + 1f, MathF.Round(r.Bottom) + 1f),
                       radius + 1f))
            using (var shadowBrush = new SolidBrush(Color.FromArgb(22, 0, 0, 0)))
            {
                g.FillPath(shadowBrush, shadowPath);
            }

            Color fill = hover ? p.CardBackHover : p.CardBack;
            DrawSoftRoundedSurface(
                g,
                r,
                radius,
                fill,
                p.CardBorderTop,
                p.CardBorderBottom,
                p.Divider);
        }
        finally
        {
            g.SmoothingMode = prevSmooth;
            g.PixelOffsetMode = prevOffset;
        }
    }

    public static void DrawRaised(Graphics g, Rectangle r, Color face)
    {
        if (r.Width <= 1 || r.Height <= 1)
        {
            return;
        }

        Palette p = Palette.Current();
        float scale = Math.Max(1f, g.DpiX / 96f);
        DrawSoftRoundedSurface(
            g,
            new RectangleF(r.X, r.Y, r.Width, r.Height),
            8f * scale,
            face,
            p.ButtonBorderTop,
            p.ButtonBorderBottom,
            p.Divider);
    }

    public static void DrawSunken(Graphics g, Rectangle r, Color face)
    {
        if (r.Width <= 1 || r.Height <= 1)
        {
            return;
        }

        Palette p = Palette.Current();
        float scale = Math.Max(1f, g.DpiX / 96f);
        DrawSoftRoundedSurface(
            g,
            new RectangleF(r.X, r.Y, r.Width, r.Height),
            8f * scale,
            face,
            p.ButtonBorderBottom,
            p.ButtonBorderTop,
            p.Divider);
    }

    public static void DrawEtchedLine(Graphics g, int x1, int x2, int y, Color face)
    {
        int left = Math.Min(x1, x2);
        int width = Math.Abs(x2 - x1);
        if (width <= 0)
        {
            return;
        }

        Palette p = Palette.Current();
        var prevSmooth = g.SmoothingMode;
        var prevOffset = g.PixelOffsetMode;
        g.SmoothingMode = SmoothingMode.None;
        g.PixelOffsetMode = PixelOffsetMode.None;

        try
        {
            using var dividerBrush = new SolidBrush(p.Divider);
            g.FillRectangle(dividerBrush, left, y, width, 1);
        }
        finally
        {
            g.SmoothingMode = prevSmooth;
            g.PixelOffsetMode = prevOffset;
        }
    }

    internal static void DrawSoftRoundedSurface(
        Graphics g,
        RectangleF r,
        float radius,
        Color fill,
        Color topHighlight,
        Color bottomShadow,
        Color sideBorder)
    {
        if (r.Width <= 1f || r.Height <= 1f)
        {
            return;
        }

        var prevSmooth = g.SmoothingMode;
        var prevOffset = g.PixelOffsetMode;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;

        try
        {
            // Symmetric geometry so all four corners render identically: snap to whole
            // pixels, no half-pixel offset mode, and one continuous 1 px border path.
            g.PixelOffsetMode = PixelOffsetMode.None;
            var rr = RectangleF.FromLTRB(MathF.Round(r.Left), MathF.Round(r.Top), MathF.Round(r.Right), MathF.Round(r.Bottom));
            float rad = Math.Min(radius, Math.Min(rr.Width, rr.Height) / 2f);

            using (var fillPath = RingPainter.CreateRoundedRectPath(rr, rad))
            using (var fillBrush = new SolidBrush(fill))
            {
                g.FillPath(fillBrush, fillPath);
            }

            var borderRect = new RectangleF(rr.X + 0.5f, rr.Y + 0.5f, rr.Width - 1f, rr.Height - 1f);
            if (borderRect.Width <= 0.5f || borderRect.Height <= 0.5f)
            {
                return;
            }

            float borderRad = Math.Max(0f, rad - 0.5f);
            using (var perimeterPath = RingPainter.CreateRoundedRectPath(borderRect, borderRad))
            using (var borderPen = new Pen(bottomShadow, 1f))
            {
                g.DrawPath(borderPen, perimeterPath);
            }

            // Soft emboss: a straight inner highlight along the top edge, kept between the
            // corner arcs so it never distorts the corners.
            if (borderRect.Width > rad * 2f + 2f)
            {
                using var topPen = new Pen(topHighlight, 1f);
                float y = borderRect.Top + 1f;
                g.DrawLine(topPen, borderRect.Left + rad, y, borderRect.Right - rad, y);
            }
        }
        finally
        {
            g.SmoothingMode = prevSmooth;
            g.PixelOffsetMode = prevOffset;
        }
    }

    internal static int GetBevelThickness(Graphics g) =>
        Math.Max(g.DpiX, g.DpiY) >= 168f ? 2 : 1;

    internal static Color Blend(Color from, Color to, float amount)
    {
        float t = Math.Clamp(amount, 0f, 1f);
        int r = (int)Math.Round(from.R + (to.R - from.R) * t);
        int g = (int)Math.Round(from.G + (to.G - from.G) * t);
        int b = (int)Math.Round(from.B + (to.B - from.B) * t);
        return Color.FromArgb(from.A, Math.Clamp(r, 0, 255), Math.Clamp(g, 0, 255), Math.Clamp(b, 0, 255));
    }
}

public sealed class EmbossedButton : Control, IButtonControl
{
    private const TextFormatFlags ButtonTextFlags =
        TextFormatFlags.HorizontalCenter
        | TextFormatFlags.VerticalCenter
        | TextFormatFlags.SingleLine
        | TextFormatFlags.EndEllipsis
        | TextFormatFlags.NoPrefix;

    private Color _faceColor = SystemColors.Control;
    private Color _disabledForeColor = Color.Empty;
    private DialogResult _dialogResult = DialogResult.None;
    private bool _isPrimary;
    private Palette? _palette;
    private bool _isDefault;
    private bool _hovered;
    private bool _mouseDown;
    private bool _mouseInsideWhileDown;
    private bool _spaceDown;

    public EmbossedButton()
    {
        SetStyle(
            ControlStyles.AllPaintingInWmPaint
            | ControlStyles.OptimizedDoubleBuffer
            | ControlStyles.UserPaint
            | ControlStyles.ResizeRedraw
            | ControlStyles.Selectable,
            true);
        SetStyle(ControlStyles.StandardClick | ControlStyles.StandardDoubleClick, false);
        TabStop = true;
        AccessibleRole = AccessibleRole.PushButton;
    }

    // Expose the owner-drawn button to screen readers and UI Automation as a real
    // push button whose default action ("Press") clicks it.
    protected override AccessibleObject CreateAccessibilityInstance() => new EmbossedButtonAccessibleObject(this);

    private sealed class EmbossedButtonAccessibleObject(EmbossedButton owner) : ControlAccessibleObject(owner)
    {
        public override string DefaultAction => "Press";

        public override AccessibleRole Role => AccessibleRole.PushButton;

        public override void DoDefaultAction() => owner.PerformClick();
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool IsPrimary
    {
        get => _isPrimary;
        set
        {
            if (_isPrimary != value)
            {
                _isPrimary = value;
                Invalidate();
            }
        }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Palette? Palette
    {
        get => _palette;
        set
        {
            if (_palette != value)
            {
                _palette = value;
                Invalidate();
            }
        }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Color FaceColor
    {
        get => _faceColor;
        set
        {
            if (_faceColor != value)
            {
                _faceColor = value;
                Invalidate();
            }
        }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Color DisabledForeColor
    {
        get => _disabledForeColor;
        set
        {
            if (_disabledForeColor != value)
            {
                _disabledForeColor = value;
                Invalidate();
            }
        }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public DialogResult DialogResult
    {
        get => _dialogResult;
        set => _dialogResult = value;
    }

    public void NotifyDefault(bool value)
    {
        if (_isDefault != value)
        {
            _isDefault = value;
            Invalidate();
        }
    }

    public void PerformClick()
    {
        if (!Enabled || !Visible)
        {
            return;
        }

        OnClick(EventArgs.Empty);
    }

    protected override void OnClick(EventArgs e)
    {
        if (_dialogResult != DialogResult.None)
        {
            Form? form = FindForm();
            if (form is not null)
            {
                form.DialogResult = _dialogResult;
            }
        }

        base.OnClick(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Rectangle rect = ClientRectangle;
        if (rect.Width <= 0 || rect.Height <= 0)
        {
            return;
        }

        var g = e.Graphics;
        Palette p = _palette ?? QuotaTray.Palette.Current();
        float scale = Math.Max(1f, DeviceDpi / 96f);
        float radius = 8f * scale;

        Color parentBack = ResolveParentBackColor(p);
        using (var bgBrush = new SolidBrush(parentBack))
        {
            g.FillRectangle(bgBrush, rect);
        }

        bool isPressed = Enabled && ((_mouseDown && _mouseInsideWhileDown) || _spaceDown);
        bool isHovered = Enabled && _hovered && !isPressed;

        Color fill;
        Color topBorder;
        Color bottomBorder;
        Color sideBorder;
        Color textColor;

        if (!Enabled)
        {
            fill = p.ButtonBack;
            topBorder = p.ButtonBorderTop;
            bottomBorder = p.ButtonBorderBottom;
            sideBorder = p.Divider;
            textColor = _disabledForeColor != Color.Empty ? _disabledForeColor : p.TextFaint;
        }
        else if (_isPrimary)
        {
            fill = isPressed
                ? p.PrimaryButtonPressed
                : isHovered
                    ? p.PrimaryButtonHover
                    : p.PrimaryButtonBack;

            Color primaryTop = EmbossPainter.Blend(fill, Color.White, 0.22f);
            Color primaryBottom = EmbossPainter.Blend(fill, Color.Black, 0.28f);
            topBorder = isPressed ? primaryBottom : primaryTop;
            bottomBorder = isPressed ? primaryTop : primaryBottom;
            sideBorder = EmbossPainter.Blend(fill, Color.Black, 0.14f);
            textColor = p.PrimaryButtonText;
        }
        else
        {
            fill = isPressed
                ? p.ButtonBackPressed
                : isHovered
                    ? p.ButtonBackHover
                    : p.ButtonBack;

            topBorder = isPressed ? p.ButtonBorderBottom : p.ButtonBorderTop;
            bottomBorder = isPressed ? p.ButtonBorderTop : p.ButtonBorderBottom;
            sideBorder = p.Divider;
            textColor = p.TextPrimary;
        }

        EmbossPainter.DrawSoftRoundedSurface(
            g,
            new RectangleF(0f, 0f, rect.Width, rect.Height),
            radius,
            fill,
            topBorder,
            bottomBorder,
            sideBorder);

        int insetX = (int)Math.Round(6f * scale);
        Rectangle textRect = Rectangle.Inflate(rect, -insetX, -2);
        if (textRect.Width < 1 || textRect.Height < 1)
        {
            textRect = rect;
        }

        if (isPressed)
        {
            textRect.Offset(0, 1);
        }

        TextRenderer.DrawText(g, Text, Font, textRect, textColor, ButtonTextFlags);

        if (Focused && Enabled)
        {
            var focusRect = new RectangleF(2f, 2f, rect.Width - 4f, rect.Height - 4f);
            if (focusRect.Width > 2f && focusRect.Height > 2f)
            {
                var prevSmooth = g.SmoothingMode;
                var prevOffset = g.PixelOffsetMode;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;

                try
                {
                    Color focusColor = _isPrimary && p.Accent.ToArgb() == fill.ToArgb()
                        ? EmbossPainter.Blend(p.Accent, Color.White, 0.72f)
                        : p.Accent;

                    float focusRadius = Math.Max(1f, radius - 2f);
                    using var focusPath = RingPainter.CreateRoundedRectPath(focusRect, focusRadius);
                    using var focusPen = new Pen(focusColor, 2f);
                    g.DrawPath(focusPen, focusPath);
                }
                finally
                {
                    g.SmoothingMode = prevSmooth;
                    g.PixelOffsetMode = prevOffset;
                }
            }
        }
    }

    private Color ResolveParentBackColor(Palette p)
    {
        Control? current = Parent;
        while (current is not null)
        {
            if (current.BackColor != Color.Transparent && current.BackColor.A == 255)
            {
                return current.BackColor;
            }

            current = current.Parent;
        }

        return p.WindowBack;
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        base.OnMouseEnter(e);
        _hovered = true;
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        _hovered = false;
        if (_mouseDown)
        {
            _mouseInsideWhileDown = false;
        }

        Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button == MouseButtons.Left && Enabled)
        {
            Focus();
            _mouseDown = true;
            _mouseInsideWhileDown = true;
            Capture = true;
            Invalidate();
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_mouseDown)
        {
            bool inside = ClientRectangle.Contains(e.Location);
            if (inside != _mouseInsideWhileDown)
            {
                _mouseInsideWhileDown = inside;
                Invalidate();
            }
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button == MouseButtons.Left && _mouseDown)
        {
            bool shouldClick = Enabled && ClientRectangle.Contains(e.Location);
            _mouseDown = false;
            _mouseInsideWhileDown = false;
            Capture = false;
            Invalidate();
            if (shouldClick)
            {
                PerformClick();
            }
        }
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        if (_mouseDown && !Capture)
        {
            _mouseDown = false;
            _mouseInsideWhileDown = false;
            Invalidate();
        }
    }

    protected override bool ProcessDialogKey(Keys keyData)
    {
        if (Focused && Enabled && keyData == Keys.Enter)
        {
            PerformClick();
            return true;
        }

        return base.ProcessDialogKey(keyData);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (!Enabled)
        {
            return;
        }

        if (e.KeyCode == Keys.Space && !_spaceDown)
        {
            _spaceDown = true;
            e.Handled = true;
            Invalidate();
        }
        else if (e.KeyCode == Keys.Enter)
        {
            e.Handled = true;
            PerformClick();
        }
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        base.OnKeyUp(e);
        if (e.KeyCode == Keys.Space && _spaceDown)
        {
            _spaceDown = false;
            e.Handled = true;
            Invalidate();
            if (Enabled)
            {
                PerformClick();
            }
        }
    }

    protected override bool ProcessMnemonic(char charCode)
    {
        if (CanSelect && IsMnemonic(charCode, Text))
        {
            PerformClick();
            return true;
        }

        return base.ProcessMnemonic(charCode);
    }

    protected override void OnGotFocus(EventArgs e)
    {
        base.OnGotFocus(e);
        Invalidate();
    }

    protected override void OnLostFocus(EventArgs e)
    {
        base.OnLostFocus(e);
        _spaceDown = false;
        _mouseDown = false;
        _mouseInsideWhileDown = false;
        Invalidate();
    }

    protected override void OnEnabledChanged(EventArgs e)
    {
        base.OnEnabledChanged(e);
        if (!Enabled)
        {
            _spaceDown = false;
            _mouseDown = false;
            _mouseInsideWhileDown = false;
            _hovered = false;
        }

        Invalidate();
    }

    protected override void OnTextChanged(EventArgs e)
    {
        base.OnTextChanged(e);
        Invalidate();
    }

    protected override void OnFontChanged(EventArgs e)
    {
        base.OnFontChanged(e);
        Invalidate();
    }

    protected override void OnForeColorChanged(EventArgs e)
    {
        base.OnForeColorChanged(e);
        Invalidate();
    }
}
