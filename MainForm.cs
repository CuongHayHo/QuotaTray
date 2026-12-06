using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace QuotaTray;

public sealed class MainForm : Form
{
    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    private const TextFormatFlags MeasureFlags =
        TextFormatFlags.SingleLine
        | TextFormatFlags.NoPrefix
        | TextFormatFlags.NoPadding;

    private const TextFormatFlags DrawFlags =
        TextFormatFlags.SingleLine
        | TextFormatFlags.NoPrefix
        | TextFormatFlags.NoPadding
        | TextFormatFlags.EndEllipsis;

    private sealed class DoubleBufferedPanel : Panel
    {
        public DoubleBufferedPanel()
        {
            DoubleBuffered = true;
            ResizeRedraw = true;
        }
    }

    private readonly record struct RowData(
        QuotaGroup Group,
        string Name,
        string Value5h,
        string Reset5h,
        int? Percent5h,
        string ValueWk,
        string ResetWk,
        int? PercentWk,
        string? Error);

    private readonly record struct LayoutMetrics(
        List<RowData> Rows,
        int Margin,
        int BaseRowH,
        int RingSize,
        int LeftPad,
        int RightPad,
        int RingTextGap,
        int LegendSize,
        int LegendGap,
        int ColGapAB,
        int ColGapBC,
        int ColAW,
        int ColBW,
        int ColCW,
        int NameLineH,
        int RowLineH,
        int ErrLineH,
        int Gap12,
        int Gap23,
        int ErrGap,
        int ErrExtraH,
        int BottomBarH,
        int TargetClientW,
        int TargetClientH);

    private readonly AppSettings _settings;
    private readonly DoubleBufferedPanel _cardsPanel;
    private readonly DoubleBufferedPanel _bottomBar;
    private readonly Label _updatedLabel;
    private readonly EmbossedButton _settingsButton;
    private readonly EmbossedButton _refreshButton;
    private readonly System.Windows.Forms.Timer _cooldownTimer;
    private readonly List<Rectangle> _cardBounds = [];
    private Font? _uiFont;

    private List<QuotaGroup> _groups = [];
    private Palette _palette;
    private int _hoveredRowIndex = -1;
    private bool _isRefreshing;
    private int _cooldownSecondsLeft;
    private bool _disposed;
    private bool _restoring;

    public bool AllowRealClose { get; set; }
    public event Action? RefreshRequested;
    public event Action? SettingsRequested;
    public event Action? ExitRequested;
    public event Action? HiddenToTray;

    public MainForm(Icon appIcon, AppSettings settings)
    {
        _settings = settings;
        _palette = Palette.Current();

        Text = "Quota Monitor";
        Icon = appIcon;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        MinimizeBox = true;
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.None;

        _bottomBar = new DoubleBufferedPanel
        {
            Dock = DockStyle.Bottom,
            Height = 52
        };
        _bottomBar.Paint += OnBottomBarPaint;

        _updatedLabel = new Label
        {
            AutoSize = true,
            Text = UiFormat.FormatMainUpdated(default)
        };

        _settingsButton = new EmbossedButton
        {
            Text = "Settings",
            IsPrimary = false,
            Cursor = Cursors.Hand
        };
        _settingsButton.Click += (_, _) => SettingsRequested?.Invoke();

        _refreshButton = new EmbossedButton
        {
            Text = "Refresh",
            IsPrimary = true,
            Cursor = Cursors.Hand
        };
        _refreshButton.Click += (_, _) => RefreshRequested?.Invoke();

        _cooldownTimer = new System.Windows.Forms.Timer
        {
            Interval = 1000
        };
        _cooldownTimer.Tick += OnCooldownTimerTick;

        _bottomBar.Controls.Add(_updatedLabel);
        _bottomBar.Controls.Add(_settingsButton);
        _bottomBar.Controls.Add(_refreshButton);

        _cardsPanel = new DoubleBufferedPanel
        {
            Dock = DockStyle.Fill
        };
        _cardsPanel.Paint += OnCardsPanelPaint;
        _cardsPanel.MouseMove += OnCardsPanelMouseMove;
        _cardsPanel.MouseLeave += OnCardsPanelMouseLeave;

        Controls.Add(_cardsPanel);
        Controls.Add(_bottomBar);

        ApplyScaleAndSize();
        ApplyTheme();

        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
    }

    public void UpdateGroups(List<QuotaGroup> groups)
    {
        _groups = groups;
        if (_hoveredRowIndex >= _groups.Count)
        {
            _hoveredRowIndex = -1;
        }

        DateTime latest = groups
            .Where(g => g.UpdatedLocal != default)
            .Select(g => g.UpdatedLocal)
            .DefaultIfEmpty(default)
            .Max();

        _updatedLabel.Text = UiFormat.FormatMainUpdated(latest);

        ApplyScaleAndSize();
        _cardsPanel.Invalidate();
    }

    public void SetRefreshing(bool isRefreshing)
    {
        _isRefreshing = isRefreshing;
        UpdateRefreshButtonState();
    }

    public void SetRefreshCooldown(int secondsLeft)
    {
        _cooldownSecondsLeft = Math.Max(0, secondsLeft);
        if (_cooldownSecondsLeft > 0)
        {
            _cooldownTimer.Stop();
            _cooldownTimer.Start();
        }
        else
        {
            _cooldownTimer.Stop();
        }

        UpdateRefreshButtonState();
    }

    private void OnCooldownTimerTick(object? sender, EventArgs e)
    {
        if (_disposed || IsDisposed)
        {
            _cooldownTimer.Stop();
            return;
        }

        if (_cooldownSecondsLeft > 0)
        {
            _cooldownSecondsLeft--;
        }

        if (_cooldownSecondsLeft <= 0)
        {
            _cooldownSecondsLeft = 0;
            _cooldownTimer.Stop();
        }

        UpdateRefreshButtonState();
    }

    private void UpdateRefreshButtonState()
    {
        if (_isRefreshing)
        {
            _refreshButton.Enabled = false;
            _refreshButton.Text = "Loading…";
        }
        else if (_cooldownSecondsLeft > 0)
        {
            _refreshButton.Enabled = false;
            _refreshButton.Text = $"Wait {_cooldownSecondsLeft}s";
        }
        else
        {
            _refreshButton.Enabled = true;
            _refreshButton.Text = "Refresh";
        }
    }

    public void ShowAndActivate()
    {
        _palette = Palette.Current();
        ApplyScaleAndSize();
        ApplyTheme();

        // A form hidden after being minimized stays iconic at the Win32 level; setting
        // WindowState while hidden does not restore it, so Show() would re-trigger the
        // minimize-to-tray Hide() in OnResize. Restore it explicitly instead.
        _restoring = true;
        try
        {
            if (IsHandleCreated && NativeMethods.IsIconic(Handle))
            {
                NativeMethods.ShowWindow(Handle, NativeMethods.SW_RESTORE);
            }

            if (WindowState == FormWindowState.Minimized)
            {
                WindowState = FormWindowState.Normal;
            }

            Show();
        }
        finally
        {
            _restoring = false;
        }

        Activate();
        BringToFront();
        NativeMethods.SetForegroundWindow(Handle);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ApplyTitleBarTheme();
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        ApplyScaleAndSize();
        ApplyTheme();
        _cardsPanel.Invalidate();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (WindowState == FormWindowState.Minimized && !_restoring)
        {
            Hide();
            HiddenToTray?.Invoke();
            return;
        }

        LayoutBottomBar();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!AllowRealClose && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            if (_settings.CloseAction == CloseAction.Exit)
            {
                BeginInvoke(() => ExitRequested?.Invoke());
            }
            else
            {
                Hide();
                HiddenToTray?.Invoke();
            }

            return;
        }

        base.OnFormClosing(e);
    }

    private void ApplyTitleBarTheme()
    {
        if (!IsHandleCreated)
        {
            return;
        }

        int dark = _palette.IsDark ? 1 : 0;
        try
        {
            _ = DwmSetWindowAttribute(Handle, DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));
        }
        catch
        {
            // Ignore on unsupported Windows versions.
        }
    }

    private void ApplyScaleAndSize()
    {
        float scale = Math.Max(1f, DeviceDpi / 96f);
        LayoutMetrics metrics = ComputeLayout(scale, DateTime.Now);

        _bottomBar.Height = metrics.BottomBarH;

        // Replace the font only when its size changes. Control.Font ignores an assignment
        // whose value Equals() the current font, so swapping in an "equal" new font and
        // disposing the old one would leave the controls painting with a disposed font.
        // Also never dispose the ambient font the controls report before the first call.
        var newUiFont = CreateFont(9f, scale);
        if (_uiFont is not null && _uiFont.Equals(newUiFont))
        {
            newUiFont.Dispose();
        }
        else
        {
            var oldUiFont = _uiFont;
            _uiFont = newUiFont;
            _updatedLabel.Font = _uiFont;
            _settingsButton.Font = _uiFont;
            _refreshButton.Font = _uiFont;
            oldUiFont?.Dispose();
        }

        _settingsButton.Size = new Size(ScalePx(96, scale), ScalePx(32, scale));
        _refreshButton.Size = new Size(ScalePx(96, scale), ScalePx(32, scale));

        if (ClientSize.Width != metrics.TargetClientW || ClientSize.Height != metrics.TargetClientH)
        {
            ClientSize = new Size(metrics.TargetClientW, metrics.TargetClientH);
        }

        LayoutBottomBar();
    }

    private void LayoutBottomBar()
    {
        float scale = Math.Max(1f, DeviceDpi / 96f);
        int sidePad = ScalePx(12, scale);
        int gap = ScalePx(8, scale);
        int dividerH = 1;
        int contentTop = dividerH;
        int contentH = Math.Max(0, _bottomBar.Height - contentTop);

        _updatedLabel.Location = new Point(
            sidePad,
            contentTop + Math.Max(0, (contentH - _updatedLabel.Height) / 2));

        _refreshButton.Location = new Point(
            Math.Max(sidePad, _bottomBar.Width - _refreshButton.Width - sidePad),
            contentTop + Math.Max(0, (contentH - _refreshButton.Height) / 2));

        _settingsButton.Location = new Point(
            Math.Max(sidePad, _refreshButton.Left - _settingsButton.Width - gap),
            contentTop + Math.Max(0, (contentH - _settingsButton.Height) / 2));
    }

    private void ApplyTheme()
    {
        BackColor = _palette.WindowBack;
        ForeColor = _palette.TextPrimary;
        _cardsPanel.BackColor = _palette.WindowBack;
        _bottomBar.BackColor = _palette.WindowBack;

        _updatedLabel.BackColor = _palette.WindowBack;
        _updatedLabel.ForeColor = _palette.TextFaint;

        _settingsButton.Palette = _palette;
        _settingsButton.FaceColor = _palette.ButtonBack;
        _settingsButton.ForeColor = _palette.TextPrimary;
        _settingsButton.DisabledForeColor = _palette.TextFaint;

        _refreshButton.Palette = _palette;
        _refreshButton.FaceColor = _palette.PrimaryButtonBack;
        _refreshButton.ForeColor = _palette.PrimaryButtonText;
        _refreshButton.DisabledForeColor = _palette.TextFaint;

        ApplyTitleBarTheme();

        _bottomBar.Invalidate();
        _cardsPanel.Invalidate();
    }

    private void OnBottomBarPaint(object? sender, PaintEventArgs e)
    {
        using var dividerPen = new Pen(_palette.Divider, 1f);
        e.Graphics.DrawLine(dividerPen, 0, 0, _bottomBar.Width, 0);
    }

    private void OnCardsPanelMouseMove(object? sender, MouseEventArgs e)
    {
        int hovered = -1;
        for (int i = 0; i < _cardBounds.Count; i++)
        {
            if (_cardBounds[i].Contains(e.Location))
            {
                hovered = i;
                break;
            }
        }

        if (hovered != _hoveredRowIndex)
        {
            _hoveredRowIndex = hovered;
            _cardsPanel.Invalidate();
        }
    }

    private void OnCardsPanelMouseLeave(object? sender, EventArgs e)
    {
        if (_hoveredRowIndex != -1)
        {
            _hoveredRowIndex = -1;
            _cardsPanel.Invalidate();
        }
    }

    private void OnCardsPanelPaint(object? sender, PaintEventArgs e)
    {
        var g = e.Graphics;

        using (var bgBrush = new SolidBrush(_palette.WindowBack))
        {
            g.FillRectangle(bgBrush, _cardsPanel.ClientRectangle);
        }

        _cardBounds.Clear();
        if (_groups.Count == 0)
        {
            return;
        }

        float scale = Math.Max(1f, DeviceDpi / 96f);
        LayoutMetrics m = ComputeLayout(scale, DateTime.Now);

        using var nameFont = CreateFont(11f, scale);
        using var rowFont = CreateFont(9f, scale);
        using var errFont = CreateFont(8f, scale);

        int cardW = Math.Max(1, _cardsPanel.ClientSize.Width - m.Margin * 2);
        int y = m.Margin;
        float cardRadius = 12f * scale;

        for (int i = 0; i < m.Rows.Count; i++)
        {
            RowData row = m.Rows[i];
            int rowH = m.BaseRowH + (row.Error is not null ? m.ErrExtraH : 0);
            var cardRect = new Rectangle(m.Margin, y, cardW, rowH);
            _cardBounds.Add(cardRect);

            EmbossPainter.DrawCard(g, cardRect, cardRadius, _palette, hover: i == _hoveredRowIndex);

            float ringX = cardRect.Left + m.LeftPad;
            float ringY = cardRect.Top + (rowH - m.RingSize) / 2f;
            var ringRect = new RectangleF(ringX, ringY, m.RingSize, m.RingSize);
            RingPainter.DrawRings(g, ringRect, row.Percent5h, row.PercentWk, _palette.IsDark, row.Group.IsAlert);

            int textX = cardRect.Left + m.LeftPad + m.RingSize + m.RingTextGap;
            int textRight = cardRect.Right - m.RightPad;
            int textAvailW = Math.Max(1, textRight - textX);

            int textBlockH = m.NameLineH + m.Gap12 + m.RowLineH + m.Gap23 + m.RowLineH;
            if (row.Error is not null)
            {
                textBlockH += m.ErrGap + m.ErrLineH;
            }

            int lineY = cardRect.Top + Math.Max(ScalePx(4, scale), (rowH - textBlockH) / 2);

            // Line 1: group name
            var nameRect = new Rectangle(textX, lineY, textAvailW, m.NameLineH);
            TextRenderer.DrawText(g, row.Name, nameFont, nameRect, _palette.TextPrimary, DrawFlags);
            lineY += m.NameLineH + m.Gap12;

            // Columns X positions
            int colAX = textX + m.LegendSize + m.LegendGap;
            int colBX = colAX + m.ColAW + m.ColGapAB;
            int colCX = colBX + m.ColBW + m.ColGapBC;

            // Line 2: 5-hour
            DrawMetricRow(
                g,
                rowFont,
                textX,
                colAX,
                colBX,
                colCX,
                textRight,
                lineY,
                m.RowLineH,
                m.LegendSize,
                m.ColAW,
                m.ColBW,
                isOuter: true,
                label: "5-hour",
                value: row.Value5h,
                reset: row.Reset5h,
                percent: row.Percent5h);
            lineY += m.RowLineH + m.Gap23;

            // Line 3: Weekly
            DrawMetricRow(
                g,
                rowFont,
                textX,
                colAX,
                colBX,
                colCX,
                textRight,
                lineY,
                m.RowLineH,
                m.LegendSize,
                m.ColAW,
                m.ColBW,
                isOuter: false,
                label: "Weekly",
                value: row.ValueWk,
                reset: row.ResetWk,
                percent: row.PercentWk);
            lineY += m.RowLineH;

            // Optional Line 4: error
            if (row.Error is not null)
            {
                lineY += m.ErrGap;
                var errRect = new Rectangle(textX, lineY, textAvailW, m.ErrLineH);
                TextRenderer.DrawText(g, row.Error, errFont, errRect, _palette.ErrorText, DrawFlags);
            }

            y += rowH + m.Margin;
        }
    }

    private void DrawMetricRow(
        Graphics g,
        Font rowFont,
        int legendX,
        int colAX,
        int colBX,
        int colCX,
        int textRight,
        int lineY,
        int lineH,
        int legendSize,
        int colAW,
        int colBW,
        bool isOuter,
        string label,
        string value,
        string reset,
        int? percent)
    {
        float markY = lineY + (lineH - legendSize) / 2f;
        DrawLegendMark(g, legendX, markY, legendSize, isOuter, percent);

        int availA = Math.Max(0, Math.Min(colAW, textRight - colAX));
        if (availA > 0)
        {
            TextRenderer.DrawText(
                g,
                label,
                rowFont,
                new Rectangle(colAX, lineY, availA, lineH),
                _palette.TextDim,
                DrawFlags);
        }

        int availB = Math.Max(0, Math.Min(colBW, textRight - colBX));
        if (availB > 0)
        {
            TextRenderer.DrawText(
                g,
                value,
                rowFont,
                new Rectangle(colBX, lineY, availB, lineH),
                _palette.TextPrimary,
                DrawFlags);
        }

        int availC = Math.Max(0, textRight - colCX);
        if (availC > 0 && !string.IsNullOrEmpty(reset))
        {
            TextRenderer.DrawText(
                g,
                reset,
                rowFont,
                new Rectangle(colCX, lineY, availC, lineH),
                _palette.TextDim,
                DrawFlags);
        }
    }

    private void DrawLegendMark(Graphics g, float x, float y, float size, bool isOuter, int? percent)
    {
        var prevSmooth = g.SmoothingMode;
        var prevOffset = g.PixelOffsetMode;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;

        try
        {
            Color ringColor = percent.HasValue
                ? RingPainter.GetArcColor(Math.Clamp(percent.Value, 0, 100))
                : _palette.TextDim;

            float stroke = Math.Max(1f, isOuter ? size * 0.14f : size * 0.27f);
            float inset = isOuter ? stroke / 2f + 0.3f : stroke / 2f + size * 0.06f;
            float diameter = Math.Max(2f, size - inset * 2f);
            var rect = new RectangleF(x + inset, y + inset, diameter, diameter);

            using var pen = new Pen(ringColor, stroke);
            g.DrawEllipse(pen, rect);
        }
        finally
        {
            g.SmoothingMode = prevSmooth;
            g.PixelOffsetMode = prevOffset;
        }
    }

    private LayoutMetrics ComputeLayout(float scale, DateTime now)
    {
        int margin = ScalePx(12, scale);
        int ringSize = ScalePx(64, scale);
        int leftPad = ScalePx(14, scale);
        int rightPad = ScalePx(14, scale);
        int ringTextGap = ScalePx(14, scale);
        int legendSize = ScalePx(10, scale);
        int legendGap = ScalePx(6, scale);
        int colGapAB = ScalePx(12, scale);
        int gap12 = ScalePx(4, scale);
        int gap23 = ScalePx(3, scale);
        int errGap = ScalePx(3, scale);
        int bottomBarH = ScalePx(52, scale);

        using var nameFont = CreateFont(11f, scale);
        using var rowFont = CreateFont(9f, scale);
        using var errFont = CreateFont(8f, scale);

        int nameLineH = MeasureText("Ag", nameFont).Height;
        Size label5hSize = MeasureText("5-hour", rowFont);
        Size labelWkSize = MeasureText("Weekly", rowFont);
        int rowLineH = Math.Max(label5hSize.Height, labelWkSize.Height);
        int errLineH = MeasureText("Ag", errFont).Height;
        int errExtraH = errGap + errLineH;

        int minContentH = Math.Max(ringSize, nameLineH + gap12 + rowLineH + gap23 + rowLineH);
        int baseRowH = Math.Max(ScalePx(92, scale), minContentH + ScalePx(28, scale));

        int colAW = Math.Max(label5hSize.Width, labelWkSize.Width);
        int colBW = 0;
        int colCW = 0;
        int maxNameW = 0;

        var rows = new List<RowData>(_groups.Count);
        foreach (QuotaGroup group in _groups)
        {
            RowData row = BuildRowData(group, now);
            rows.Add(row);

            maxNameW = Math.Max(maxNameW, MeasureText(row.Name, nameFont).Width);
            colBW = Math.Max(colBW, MeasureText(row.Value5h, rowFont).Width);
            colBW = Math.Max(colBW, MeasureText(row.ValueWk, rowFont).Width);
            colCW = Math.Max(colCW, MeasureText(row.Reset5h, rowFont).Width);
            colCW = Math.Max(colCW, MeasureText(row.ResetWk, rowFont).Width);
        }

        int colGapBC = colCW > 0 ? ScalePx(14, scale) : 0;
        int tableW = legendSize + legendGap + colAW + colGapAB + colBW + colGapBC + colCW;
        int textBlockW = Math.Max(maxNameW, tableW);
        int naturalCardW = leftPad + ringSize + ringTextGap + textBlockW + rightPad;
        int naturalClientW = margin + naturalCardW + margin;

        Screen screen = IsHandleCreated
            ? Screen.FromHandle(Handle)
            : (Screen.PrimaryScreen ?? Screen.AllScreens[0]);
        int maxClientW = Math.Max(1, (int)Math.Floor(screen.WorkingArea.Width * 0.90));
        int minClientW = Math.Min(ScalePx(460, scale), maxClientW);
        int targetClientW = Math.Clamp(naturalClientW, minClientW, maxClientW);

        int rowsAreaH;
        if (rows.Count == 0)
        {
            rowsAreaH = margin + baseRowH + margin;
        }
        else
        {
            rowsAreaH = margin;
            foreach (RowData row in rows)
            {
                rowsAreaH += baseRowH + (row.Error is not null ? errExtraH : 0) + margin;
            }
        }

        int targetClientH = rowsAreaH + bottomBarH;

        return new LayoutMetrics(
            Rows: rows,
            Margin: margin,
            BaseRowH: baseRowH,
            RingSize: ringSize,
            LeftPad: leftPad,
            RightPad: rightPad,
            RingTextGap: ringTextGap,
            LegendSize: legendSize,
            LegendGap: legendGap,
            ColGapAB: colGapAB,
            ColGapBC: colGapBC,
            ColAW: colAW,
            ColBW: colBW,
            ColCW: colCW,
            NameLineH: nameLineH,
            RowLineH: rowLineH,
            ErrLineH: errLineH,
            Gap12: gap12,
            Gap23: gap23,
            ErrGap: errGap,
            ErrExtraH: errExtraH,
            BottomBarH: bottomBarH,
            TargetClientW: targetClientW,
            TargetClientH: targetClientH);
    }

    private static RowData BuildRowData(QuotaGroup group, DateTime now)
    {
        string val5h;
        string reset5h;
        string valWk;
        string resetWk;
        int? pct5h;
        int? pctWk;

        if (group.IsLoading)
        {
            val5h = "loading…";
            reset5h = string.Empty;
            valWk = "loading…";
            resetWk = string.Empty;
            pct5h = null;
            pctWk = null;
        }
        else if (!group.HasData && group.Error is not null)
        {
            val5h = "error";
            reset5h = string.Empty;
            valWk = "error";
            resetWk = string.Empty;
            pct5h = null;
            pctWk = null;
        }
        else
        {
            (val5h, reset5h, pct5h) = FormatWindowColumns(group.FiveHour, group.IsAgy, now);
            (valWk, resetWk, pctWk) = FormatWindowColumns(group.Weekly, group.IsAgy, now);
        }

        string? error = string.IsNullOrWhiteSpace(group.Error) ? null : group.Error.Trim();
        return new RowData(group, group.Name, val5h, reset5h, pct5h, valWk, resetWk, pctWk, error);
    }

    private static (string Value, string Reset, int? Percent) FormatWindowColumns(
        QuotaWindow? window,
        bool isAgy,
        DateTime nowLocal)
    {
        if (window is null)
        {
            return ("–", string.Empty, null);
        }

        string val = window.RemainingPercent.HasValue
            ? $"{window.RemainingPercent.Value}% left"
            : "–";
        string reset = UiFormat.FormatReset(window, isAgy, nowLocal) ?? string.Empty;
        return (val, reset, window.RemainingPercent);
    }

    private static Size MeasureText(string text, Font font)
    {
        if (string.IsNullOrEmpty(text))
        {
            return Size.Empty;
        }

        Size size = TextRenderer.MeasureText(text, font, new Size(int.MaxValue, int.MaxValue), MeasureFlags);
        return new Size(size.Width + 2, size.Height);
    }

    private static int ScalePx(int logicalPx, float scale) =>
        (int)Math.Round(logicalPx * scale);

    private void OnUserPreferenceChanged(object? sender, UserPreferenceChangedEventArgs e)
    {
        if (_disposed || IsDisposed || !IsHandleCreated)
        {
            return;
        }

        try
        {
            BeginInvoke(() =>
            {
                if (_disposed || IsDisposed)
                {
                    return;
                }

                _palette = Palette.Current();
                ApplyScaleAndSize();
                ApplyTheme();
            });
        }
        catch
        {
            // Ignore races during shutdown.
        }
    }

    private static Font CreateFont(float pt, float scale)
    {
        float px = pt * scale * (96f / 72f);
        return AppFonts.CreateRoundedBold(px);
    }

    protected override void Dispose(bool disposing)
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (disposing)
        {
            SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
            _cooldownTimer.Stop();
            _cooldownTimer.Dispose();
        }

        base.Dispose(disposing);
        if (disposing)
        {
            _uiFont?.Dispose();
            _uiFont = null;
        }
    }
}
