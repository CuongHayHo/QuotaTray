using System.Drawing.Drawing2D;

namespace QuotaTray;

public static class AppMenu
{
    private sealed class PaletteColorTable : ProfessionalColorTable
    {
        private readonly Palette _palette;

        public PaletteColorTable(Palette palette)
        {
            _palette = palette;
            UseSystemColors = false;
        }

        public override Color ToolStripDropDownBackground => _palette.CardBack;
        public override Color ImageMarginGradientBegin => _palette.CardBack;
        public override Color ImageMarginGradientMiddle => _palette.CardBack;
        public override Color ImageMarginGradientEnd => _palette.CardBack;
        public override Color MenuBorder => _palette.CardBorderBottom;
        public override Color MenuItemBorder => _palette.ButtonBackHover;
        public override Color MenuItemSelected => _palette.ButtonBackHover;
        public override Color MenuItemSelectedGradientBegin => _palette.ButtonBackHover;
        public override Color MenuItemSelectedGradientEnd => _palette.ButtonBackHover;
        public override Color MenuItemPressedGradientBegin => _palette.ButtonBackPressed;
        public override Color MenuItemPressedGradientEnd => _palette.ButtonBackPressed;
        public override Color SeparatorDark => _palette.Divider;
        public override Color SeparatorLight => _palette.Divider;
        public override Color CheckBackground => Color.FromArgb(_palette.IsDark ? 42 : 30, _palette.Accent);
        public override Color CheckSelectedBackground => Color.FromArgb(_palette.IsDark ? 56 : 42, _palette.Accent);
        public override Color CheckPressedBackground => Color.FromArgb(_palette.IsDark ? 72 : 54, _palette.Accent);
        public override Color ButtonSelectedBorder => _palette.Accent;
    }

    private sealed class PaletteMenuRenderer : ToolStripProfessionalRenderer
    {
        private readonly Palette _palette;

        public PaletteMenuRenderer(Palette palette) : base(new PaletteColorTable(palette))
        {
            _palette = palette;
            RoundedEdges = true;
        }

        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
        {
            using var bgBrush = new SolidBrush(_palette.CardBack);
            e.Graphics.FillRectangle(bgBrush, e.AffectedBounds);
        }

        protected override void OnRenderImageMargin(ToolStripRenderEventArgs e)
        {
            using var bgBrush = new SolidBrush(_palette.CardBack);
            e.Graphics.FillRectangle(bgBrush, e.AffectedBounds);
        }

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            var rect = new Rectangle(0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
            if (rect.Width <= 0 || rect.Height <= 0)
            {
                return;
            }

            using var pen = new Pen(_palette.CardBorderBottom, 1f);
            e.Graphics.DrawRectangle(pen, rect);
        }

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            if (!e.Item.Enabled || (!e.Item.Selected && !e.Item.Pressed))
            {
                return;
            }

            var bounds = new RectangleF(4f, 1f, e.Item.Width - 8f, e.Item.Height - 2f);
            if (bounds.Width <= 1f || bounds.Height <= 1f)
            {
                return;
            }

            var g = e.Graphics;
            var prevSmooth = g.SmoothingMode;
            var prevOffset = g.PixelOffsetMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;

            try
            {
                Color fill = e.Item.Pressed ? _palette.ButtonBackPressed : _palette.ButtonBackHover;
                using var path = RingPainter.CreateRoundedRectPath(bounds, 6f);
                using var brush = new SolidBrush(fill);
                g.FillPath(brush, path);
            }
            finally
            {
                g.SmoothingMode = prevSmooth;
                g.PixelOffsetMode = prevOffset;
            }
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = e.Item.Enabled ? _palette.TextPrimary : _palette.TextFaint;
            base.OnRenderItemText(e);
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            int y = e.Item.Height / 2;
            int left = 10;
            int right = Math.Max(left, e.Item.Width - 10);

            using var pen = new Pen(_palette.Divider, 1f);
            e.Graphics.DrawLine(pen, left, y, right, y);
        }

        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            Rectangle r = e.ImageRectangle;
            if (r.Width <= 2 || r.Height <= 2)
            {
                return;
            }

            var g = e.Graphics;
            var prevSmooth = g.SmoothingMode;
            var prevOffset = g.PixelOffsetMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;

            try
            {
                var badgeRect = new RectangleF(r.X, r.Y, r.Width, r.Height);
                using (var badgePath = RingPainter.CreateRoundedRectPath(badgeRect, 4f))
                using (var badgeBrush = new SolidBrush(Color.FromArgb(_palette.IsDark ? 42 : 30, _palette.Accent)))
                {
                    g.FillPath(badgeBrush, badgePath);
                }

                float stroke = Math.Max(1.6f, r.Width * 0.14f);
                using var pen = new Pen(_palette.Accent, stroke)
                {
                    StartCap = LineCap.Round,
                    EndCap = LineCap.Round,
                    LineJoin = LineJoin.Round
                };

                PointF p1 = new(r.X + r.Width * 0.24f, r.Y + r.Height * 0.52f);
                PointF p2 = new(r.X + r.Width * 0.43f, r.Y + r.Height * 0.70f);
                PointF p3 = new(r.X + r.Width * 0.76f, r.Y + r.Height * 0.30f);
                g.DrawLines(pen, [p1, p2, p3]);
            }
            finally
            {
                g.SmoothingMode = prevSmooth;
                g.PixelOffsetMode = prevOffset;
            }
        }
    }

    public static ContextMenuStrip Build(
        Action onRefresh,
        Action onOpenMain,
        Action onOpenSettings,
        Func<bool> getShowOnTaskbar,
        Action<bool> onToggleShowOnTaskbar,
        Action onExit,
        Func<int>? getCooldownSeconds = null)
    {
        var menu = new ContextMenuStrip
        {
            Font = AppFonts.MenuFont,
            Padding = new Padding(0, 4, 0, 4)
        };

        var refreshItem = new ToolStripMenuItem("Refresh now");
        refreshItem.Click += (_, _) => onRefresh();

        var openItem = new ToolStripMenuItem("Open details");
        openItem.Click += (_, _) => onOpenMain();

        var settingsItem = new ToolStripMenuItem("Settings…");
        settingsItem.Click += (_, _) => onOpenSettings();

        var showOnTaskbarItem = new ToolStripMenuItem("Show on taskbar")
        {
            CheckOnClick = true,
            Checked = getShowOnTaskbar()
        };
        showOnTaskbarItem.Click += (_, _) => onToggleShowOnTaskbar(showOnTaskbarItem.Checked);

        var exitItem = new ToolStripMenuItem("Exit");
        exitItem.Click += (_, _) => onExit();

        menu.Items.Add(refreshItem);
        menu.Items.Add(openItem);
        menu.Items.Add(settingsItem);
        menu.Items.Add(showOnTaskbarItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(exitItem);

        ApplyMenuPalette(menu, Palette.Current());

        menu.Opening += (_, _) =>
        {
            ApplyMenuPalette(menu, Palette.Current());
            showOnTaskbarItem.Checked = getShowOnTaskbar();

            int waitSeconds = getCooldownSeconds?.Invoke() ?? 0;
            if (waitSeconds > 0)
            {
                refreshItem.Text = $"Refresh now (wait {waitSeconds}s)";
                refreshItem.Enabled = false;
            }
            else
            {
                refreshItem.Text = "Refresh now";
                refreshItem.Enabled = true;
            }
        };

        return menu;
    }

    private static void ApplyMenuPalette(ContextMenuStrip menu, Palette palette)
    {
        menu.BackColor = palette.CardBack;
        menu.ForeColor = palette.TextPrimary;
        menu.Renderer = new PaletteMenuRenderer(palette);
        foreach (ToolStripItem item in menu.Items)
        {
            item.ForeColor = palette.TextPrimary;
        }
    }
}

public sealed class TrayIcon : IDisposable
{
    private readonly NotifyIcon _notifyIcon;
    private readonly Func<ContextMenuStrip> _menuFactory;
    private ContextMenuStrip? _contextMenu;
    private Icon? _currentIcon;
    private IntPtr _currentIconHandle;
    private bool _disposed;

    public event Action? OpenMainRequested;

    public TrayIcon(Func<ContextMenuStrip> menuFactory)
    {
        _menuFactory = menuFactory;
        _notifyIcon = new NotifyIcon
        {
            Text = "QuotaTray",
            Visible = false
        };

        _notifyIcon.MouseClick += OnMouseClick;
        _notifyIcon.MouseDoubleClick += OnMouseDoubleClick;

        RebuildMenu();
        UpdateIcon(fiveHour: 80, weekly: 60);
        _notifyIcon.Visible = true;
    }

    public void RebuildMenu()
    {
        if (_disposed)
        {
            return;
        }

        var oldMenu = _contextMenu;
        var newMenu = _menuFactory();
        _contextMenu = newMenu;
        _notifyIcon.ContextMenuStrip = newMenu;
        oldMenu?.Dispose();
    }

    public void UpdateGroups(List<QuotaGroup> groups)
    {
        if (_disposed)
        {
            return;
        }

        int? fh;
        int? wk;

        var lowestFiveHour = groups
            .Where(g => !g.IsLoading && g.HasData && g.FiveHour?.RemainingPercent is not null)
            .OrderBy(g => g.FiveHour!.RemainingPercent!.Value)
            .FirstOrDefault();

        if (lowestFiveHour is not null)
        {
            fh = lowestFiveHour.FiveHour?.RemainingPercent;
            wk = lowestFiveHour.Weekly?.RemainingPercent;
        }
        else
        {
            var anyWithData = groups
                .Where(g => !g.IsLoading && g.HasData)
                .OrderBy(g => g.Weekly?.RemainingPercent ?? int.MaxValue)
                .FirstOrDefault();

            if (anyWithData is not null)
            {
                fh = anyWithData.FiveHour?.RemainingPercent;
                wk = anyWithData.Weekly?.RemainingPercent;
            }
            else if (groups.Count == 0 || groups.Any(g => g.IsLoading))
            {
                fh = 80;
                wk = 60;
            }
            else
            {
                fh = null;
                wk = null;
            }
        }

        bool anyAlert = groups.Any(g => g.IsAlert);
        UpdateIcon(fh, wk, anyAlert);
        _notifyIcon.Text = BuildTooltipText(groups);
    }

    public void ShowBalloonTip(string title, string text, int timeoutMs = 2000)
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            _notifyIcon.BalloonTipTitle = title;
            _notifyIcon.BalloonTipText = text;
            _notifyIcon.BalloonTipIcon = ToolTipIcon.Info;
            _notifyIcon.ShowBalloonTip(timeoutMs);
        }
        catch
        {
            // Ignore balloon failures on restricted shells.
        }
    }

    private void OnMouseClick(object? sender, MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left)
        {
            OpenMainRequested?.Invoke();
        }
    }

    private void OnMouseDoubleClick(object? sender, MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left)
        {
            OpenMainRequested?.Invoke();
        }
    }

    private void UpdateIcon(int? fiveHour, int? weekly, bool alert = false)
    {
        if (_disposed)
        {
            return;
        }

        var (newIcon, newHandle) = RingPainter.CreateRingsIcon(fiveHour, weekly, darkBackground: true, alert: alert);
        var oldIcon = _currentIcon;
        var oldHandle = _currentIconHandle;

        _notifyIcon.Icon = newIcon;
        _currentIcon = newIcon;
        _currentIconHandle = newHandle;

        oldIcon?.Dispose();
        if (oldHandle != IntPtr.Zero)
        {
            NativeMethods.DestroyIcon(oldHandle);
        }
    }

    private static string BuildTooltipText(List<QuotaGroup> groups)
    {
        if (groups.Count == 0)
        {
            return "QuotaTray";
        }

        string text = string.Join("\n", groups.Select(g => $"{g.Name} {UiFormat.FormatStripLine2(g)}"));
        if (text.Length <= 127)
        {
            return text;
        }

        int cut = 126;
        if (char.IsHighSurrogate(text[cut - 1]))
        {
            cut--;
        }

        return text[..cut] + "…";
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _notifyIcon.Visible = false;
        _notifyIcon.ContextMenuStrip = null;
        _notifyIcon.Icon = null;
        _notifyIcon.Dispose();

        _contextMenu?.Dispose();
        _contextMenu = null;

        _currentIcon?.Dispose();
        _currentIcon = null;

        if (_currentIconHandle != IntPtr.Zero)
        {
            NativeMethods.DestroyIcon(_currentIconHandle);
            _currentIconHandle = IntPtr.Zero;
        }
    }
}
