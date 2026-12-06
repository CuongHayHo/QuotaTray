using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace QuotaTray;

public sealed class TaskbarStrip : Form
{
    private static readonly Color Line2DarkColor = Color.FromArgb(0xCF, 0xCF, 0xCF);
    private static readonly Color Line2LightColor = Color.FromArgb(0x44, 0x44, 0x44);

    private sealed record ItemLayout(
        QuotaGroup Group,
        Rectangle HitRect,
        RectangleF RingRect,
        PointF Line1Pos,
        PointF Line2Pos,
        string Line1Text,
        string Line2Text,
        bool IsVertical);

    private readonly DetailPopup _popup;
    private readonly Func<ContextMenuStrip> _menuFactory;
    private readonly System.Windows.Forms.Timer _topMostTimer;
    private readonly System.Windows.Forms.Timer _hoverTimer;
    private readonly System.Windows.Forms.Timer _hidePopupTimer;
    private readonly uint _taskbarCreatedMsg;

    private ContextMenuStrip? _contextMenu;
    private List<QuotaGroup> _groups = [];
    private List<ItemLayout> _layouts = [];
    private AppTheme _theme;
    private TaskbarEdge _taskbarEdge = TaskbarEdge.Top;
    private Rectangle _taskbarRect = new(0, 0, 800, 32);
    private Rectangle _stripBounds = new(96, 0, 120, 32);
    private int _logicalOffsetX = 96;
    private int _hoveredIndex = -1;
    private bool _visibleBySetting = true;
    private bool _hiddenForFullscreen;
    private bool _mouseDownForDrag;
    private bool _isDragging;
    private bool _suppressNextClick;
    private Point _dragStartScreen;
    private int _dragStartStripPos;
    private Rectangle _dragTaskbarRect;
    private bool _disposed;

    public event Action? OpenMainRequested;
    public event Action<int>? OffsetChanged;

    public TaskbarStrip(DetailPopup popup, Func<ContextMenuStrip> menuFactory)
    {
        _popup = popup;
        _menuFactory = menuFactory;
        _theme = AppTheme.Current();
        _taskbarCreatedMsg = NativeMethods.RegisterWindowMessage("TaskbarCreated");

        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        Size = new Size(120, 32);

        _topMostTimer = new System.Windows.Forms.Timer { Interval = 2000 };
        _topMostTimer.Tick += OnTopMostTick;

        _hoverTimer = new System.Windows.Forms.Timer { Interval = 400 };
        _hoverTimer.Tick += OnHoverTimerTick;

        _hidePopupTimer = new System.Windows.Forms.Timer { Interval = 300 };
        _hidePopupTimer.Tick += OnHidePopupTimerTick;

        _popup.MouseEnter += (_, _) => _hidePopupTimer.Stop();
        _popup.MouseLeave += (_, _) => RestartHidePopupTimer();

        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= NativeMethods.WS_EX_LAYERED
                        | NativeMethods.WS_EX_TOOLWINDOW
                        | NativeMethods.WS_EX_NOACTIVATE
                        | NativeMethods.WS_EX_TOPMOST;

            // Owned by the taskbar from creation. WinForms otherwise makes a ShowInTaskbar=false
            // form owned by its hidden parking window, overriding any owner set later.
            IntPtr taskbar = NativeMethods.FindWindow("Shell_TrayWnd", null);
            if (taskbar != IntPtr.Zero)
            {
                cp.Parent = taskbar;
            }

            return cp;
        }
    }

    protected override bool ShowWithoutActivation => true;

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (Visible)
        {
            AttachToTaskbar();
            BringToTopmost();
        }
    }

    // Raise the strip only when it has actually fallen below the taskbar. Calling SetWindowPos
    // unconditionally keeps reshuffling the topmost band, which makes other topmost taskbar
    // widgets (e.g. a mouse-battery indicator) re-raise themselves and flicker.
    private void BringToTopmost()
    {
        if (!IsHandleCreated || !Visible || IsAboveTaskbar())
        {
            return;
        }

        NativeMethods.SetWindowPos(
            Handle,
            NativeMethods.HWND_TOPMOST,
            0,
            0,
            0,
            0,
            NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE);
    }

    // Foreground changes (clicking the taskbar, opening Start/Search, switching apps) can push
    // the taskbar or a shell flyout above the strip. React immediately instead of waiting for
    // the 2-second keep-on-top timer, and repeat briefly because the shell may re-raise itself.
    private IntPtr _winEventHook;
    private NativeMethods.WinEventDelegate? _winEventProc;
    private System.Windows.Forms.Timer? _raiseBurstTimer;
    private int _raiseBurstLeft;

    private void InstallForegroundHook()
    {
        if (_winEventHook != IntPtr.Zero)
        {
            return;
        }

        _winEventProc = OnWinEvent;
        _winEventHook = NativeMethods.SetWinEventHook(
            NativeMethods.EVENT_SYSTEM_FOREGROUND,
            NativeMethods.EVENT_SYSTEM_FOREGROUND,
            IntPtr.Zero,
            _winEventProc,
            0,
            0,
            NativeMethods.WINEVENT_OUTOFCONTEXT | NativeMethods.WINEVENT_SKIPOWNPROCESS);

        _raiseBurstTimer = new System.Windows.Forms.Timer { Interval = 60 };
        _raiseBurstTimer.Tick += (_, _) =>
        {
            BringToTopmost();
            if (--_raiseBurstLeft <= 0)
            {
                _raiseBurstTimer.Stop();
            }
        };
    }

    private void OnWinEvent(IntPtr hook, uint evt, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
    {
        if (_disposed || !_visibleBySetting || _hiddenForFullscreen)
        {
            return;
        }

        BringToTopmost();
        if (_raiseBurstTimer is not null)
        {
            // One follow-up check in case the shell re-raises the taskbar just after the event.
            _raiseBurstLeft = 1;
            _raiseBurstTimer.Interval = 150;
            _raiseBurstTimer.Start();
        }
    }

    private bool IsAboveTaskbar()
    {
        IntPtr taskbar = NativeMethods.FindWindow("Shell_TrayWnd", null);
        if (taskbar == IntPtr.Zero)
        {
            return true;
        }

        // Walk down the z-order from the strip; finding the taskbar means the strip is above it.
        IntPtr h = NativeMethods.GetWindow(Handle, NativeMethods.GW_HWNDNEXT);
        for (int i = 0; h != IntPtr.Zero && i < 2000; i++)
        {
            if (h == taskbar)
            {
                return true;
            }

            h = NativeMethods.GetWindow(h, NativeMethods.GW_HWNDNEXT);
        }

        return false;
    }

    private void RemoveForegroundHook()
    {
        if (_winEventHook != IntPtr.Zero)
        {
            NativeMethods.UnhookWinEvent(_winEventHook);
            _winEventHook = IntPtr.Zero;
        }

        _raiseBurstTimer?.Dispose();
        _raiseBurstTimer = null;
    }

    public void ApplyOffset(int logicalOffsetX)
    {
        _logicalOffsetX = Math.Clamp(logicalOffsetX, 0, 3000);
        if (!_disposed && IsHandleCreated && _visibleBySetting)
        {
            RepositionAndRedraw();
        }
    }

    public void SetVisibleBySetting(bool show)
    {
        _visibleBySetting = show;
        if (_disposed)
        {
            return;
        }

        if (!show)
        {
            _hoverTimer.Stop();
            _hidePopupTimer.Stop();
            _popup.Hide();
            if (Visible)
            {
                Hide();
            }

            return;
        }

        if (IsHandleCreated && IsFullscreenOnTaskbarMonitor())
        {
            _hiddenForFullscreen = true;
            if (Visible)
            {
                Hide();
            }

            return;
        }

        _hiddenForFullscreen = false;
        if (!Visible)
        {
            Show();
        }

        RepositionAndRedraw();
    }

    public void UpdateGroups(List<QuotaGroup> groups)
    {
        _groups = groups;
        if (_hoveredIndex >= _groups.Count)
        {
            _hoveredIndex = -1;
        }

        if (_visibleBySetting)
        {
            RepositionAndRedraw();
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        AttachToTaskbar();
        InstallForegroundHook();
        if (_visibleBySetting)
        {
            RepositionAndRedraw();
        }

        _topMostTimer.Start();
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        if (_visibleBySetting)
        {
            RepositionAndRedraw();
        }
    }

    protected override void WndProc(ref Message m)
    {
        if (_taskbarCreatedMsg != 0 && m.Msg == (int)_taskbarCreatedMsg)
        {
            BeginInvokeSafe(() =>
            {
                AttachToTaskbar();
                if (_visibleBySetting)
                {
                    RepositionAndRedraw();
                }
            });
        }

        base.WndProc(ref m);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);

        if (e.Button == MouseButtons.Left)
        {
            _mouseDownForDrag = true;
            _isDragging = false;
            _suppressNextClick = false;
            _dragStartScreen = Cursor.Position;

            bool isVertical = _taskbarEdge is TaskbarEdge.Left or TaskbarEdge.Right;
            _dragStartStripPos = isVertical ? _stripBounds.Y : _stripBounds.X;
            _dragTaskbarRect = _taskbarRect;
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);

        if (_mouseDownForDrag)
        {
            if ((Control.MouseButtons & MouseButtons.Left) == 0)
            {
                FinishDrag();
                return;
            }

            Point curScreen = Cursor.Position;
            bool isVertical = _taskbarEdge is TaskbarEdge.Left or TaskbarEdge.Right;
            int delta = isVertical
                ? curScreen.Y - _dragStartScreen.Y
                : curScreen.X - _dragStartScreen.X;

            if (!_isDragging && Math.Abs(delta) > 4)
            {
                _isDragging = true;
                _suppressNextClick = true;
                Capture = true;
                _hoverTimer.Stop();
                _hidePopupTimer.Stop();
                _popup.Hide();
                Cursor = isVertical ? Cursors.SizeNS : Cursors.SizeWE;

                if (_hoveredIndex != -1)
                {
                    _hoveredIndex = -1;
                    RedrawOnly();
                }
            }

            if (_isDragging)
            {
                if (!isVertical)
                {
                    int minX = _dragTaskbarRect.Left;
                    int maxX = Math.Max(minX, _dragTaskbarRect.Right - _stripBounds.Width);
                    int newX = Math.Clamp(_dragStartStripPos + delta, minX, maxX);
                    if (newX != _stripBounds.X)
                    {
                        _stripBounds = new Rectangle(newX, _stripBounds.Y, _stripBounds.Width, _stripBounds.Height);
                        Bounds = _stripBounds;
                        RedrawOnly();
                    }
                }
                else
                {
                    int minY = _dragTaskbarRect.Top;
                    int maxY = Math.Max(minY, _dragTaskbarRect.Bottom - _stripBounds.Height);
                    int newY = Math.Clamp(_dragStartStripPos + delta, minY, maxY);
                    if (newY != _stripBounds.Y)
                    {
                        _stripBounds = new Rectangle(_stripBounds.X, newY, _stripBounds.Width, _stripBounds.Height);
                        Bounds = _stripBounds;
                        RedrawOnly();
                    }
                }

                return;
            }

            return;
        }

        int idx = HitTest(e.Location);
        if (idx >= 0)
        {
            _hidePopupTimer.Stop();
        }

        if (idx != _hoveredIndex)
        {
            _hoveredIndex = idx;
            RedrawOnly();
            _hoverTimer.Stop();

            if (_hoveredIndex >= 0)
            {
                if (_popup.Visible)
                {
                    ShowPopupForItem(_hoveredIndex);
                }
                else
                {
                    _hoverTimer.Start();
                }
            }
            else
            {
                RestartHidePopupTimer();
            }
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_isDragging)
        {
            return;
        }

        _hoverTimer.Stop();

        if (_hoveredIndex != -1)
        {
            _hoveredIndex = -1;
            RedrawOnly();
        }

        RestartHidePopupTimer();
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (e.Button == MouseButtons.Left)
        {
            if (_isDragging || _suppressNextClick)
            {
                return;
            }

            int idx = HitTest(e.Location);
            if (idx >= 0)
            {
                _hoverTimer.Stop();
                _hidePopupTimer.Stop();
                ShowPopupForItem(idx);
            }
        }
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        if (e.Button == MouseButtons.Left)
        {
            if (_isDragging || _suppressNextClick)
            {
                return;
            }

            _hoverTimer.Stop();
            _popup.Hide();
            OpenMainRequested?.Invoke();
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);

        if (e.Button == MouseButtons.Left && _mouseDownForDrag)
        {
            FinishDrag();
            return;
        }

        if (e.Button == MouseButtons.Right && !_isDragging)
        {
            _hoverTimer.Stop();
            _popup.Hide();

            var oldMenu = _contextMenu;
            _contextMenu = _menuFactory();
            oldMenu?.Dispose();
            _contextMenu.Show(Cursor.Position);
        }
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        if (_isDragging && !Capture)
        {
            FinishDrag();
        }
    }

    private void FinishDrag()
    {
        bool wasDragging = _isDragging;
        _mouseDownForDrag = false;
        _isDragging = false;
        _suppressNextClick = false;
        Cursor = Cursors.Default;

        if (Capture)
        {
            Capture = false;
        }

        if (wasDragging)
        {
            float scale = Math.Max(1f, DeviceDpi / 96f);
            bool isVertical = _taskbarEdge is TaskbarEdge.Left or TaskbarEdge.Right;
            int pixelOffset = isVertical
                ? _stripBounds.Y - _dragTaskbarRect.Top
                : _stripBounds.X - _dragTaskbarRect.Left;

            int newLogicalOffset = Math.Clamp((int)Math.Round(pixelOffset / scale), 0, 3000);
            _logicalOffsetX = newLogicalOffset;
            OffsetChanged?.Invoke(_logicalOffsetX);
        }
    }

    private void OnHoverTimerTick(object? sender, EventArgs e)
    {
        _hoverTimer.Stop();
        if (!_isDragging && _hoveredIndex >= 0 && _hoveredIndex < _layouts.Count)
        {
            ShowPopupForItem(_hoveredIndex);
        }
    }

    private void OnHidePopupTimerTick(object? sender, EventArgs e)
    {
        _hidePopupTimer.Stop();
        if (!_popup.Visible)
        {
            return;
        }

        Point cursor = Cursor.Position;
        if (_popup.Bounds.Contains(cursor))
        {
            return;
        }

        if (Visible && _stripBounds.Contains(cursor))
        {
            Point clientPt = new(cursor.X - _stripBounds.X, cursor.Y - _stripBounds.Y);
            if (HitTest(clientPt) >= 0)
            {
                return;
            }
        }

        _popup.Hide();
    }

    private void RestartHidePopupTimer()
    {
        _hidePopupTimer.Stop();
        if (_popup.Visible)
        {
            _hidePopupTimer.Start();
        }
    }

    private void ShowPopupForItem(int index)
    {
        if (_isDragging || index < 0 || index >= _layouts.Count)
        {
            return;
        }

        var layout = _layouts[index];
        var anchorScreen = new Rectangle(
            _stripBounds.X + layout.HitRect.X,
            _stripBounds.Y + layout.HitRect.Y,
            layout.HitRect.Width,
            layout.HitRect.Height);

        _popup.ShowForGroup(layout.Group, anchorScreen, _taskbarEdge);
    }

    private int HitTest(Point pt)
    {
        for (int i = 0; i < _layouts.Count; i++)
        {
            if (_layouts[i].HitRect.Contains(pt))
            {
                return i;
            }
        }

        return -1;
    }

    private void OnTopMostTick(object? sender, EventArgs e)
    {
        if (_disposed || !IsHandleCreated || _isDragging)
        {
            return;
        }

        if (!_visibleBySetting)
        {
            if (Visible)
            {
                Hide();
            }

            return;
        }

        bool isFullscreen = IsFullscreenOnTaskbarMonitor();
        if (isFullscreen)
        {
            if (!_hiddenForFullscreen)
            {
                _hiddenForFullscreen = true;
                _hoverTimer.Stop();
                _popup.Hide();
                if (Visible)
                {
                    Hide();
                }
            }

            return;
        }

        if (_hiddenForFullscreen)
        {
            _hiddenForFullscreen = false;
            if (!Visible)
            {
                Show();
            }

            RepositionAndRedraw();
        }

        // Fallback check only; raises the strip just when it is actually below the taskbar.
        BringToTopmost();
    }

    // Make the taskbar the strip's owner window. Windows always keeps an owned window above
    // its owner, so clicking the taskbar (which raises it in the topmost band) no longer
    // covers the strip until the next keep-on-top tick, which caused visible flicker.
    private void AttachToTaskbar()
    {
        IntPtr taskbar = NativeMethods.FindWindow("Shell_TrayWnd", null);
        if (taskbar != IntPtr.Zero && IsHandleCreated)
        {
            NativeMethods.SetWindowLongPtr(Handle, NativeMethods.GWLP_HWNDPARENT, taskbar);
        }
    }

    private bool IsFullscreenOnTaskbarMonitor()
    {
        // Ask the shell whether a real full-screen app (game, D3D, presentation, full-screen
        // video) is running. The old rectangle test also matched Alt+Tab, Task View, Start
        // and Search, which cover the whole monitor, so the strip blinked while switching apps.
        if (NativeMethods.SHQueryUserNotificationState(out int state) == 0)
        {
            return state is NativeMethods.QUNS_BUSY
                or NativeMethods.QUNS_RUNNING_D3D_FULL_SCREEN
                or NativeMethods.QUNS_PRESENTATION_MODE;
        }

        return IsFullscreenByRect();
    }

    private bool IsFullscreenByRect()
    {
        IntPtr fg = NativeMethods.GetForegroundWindow();
        if (fg == IntPtr.Zero || fg == Handle)
        {
            return false;
        }

        if (!_popup.IsDisposed && _popup.IsHandleCreated && fg == _popup.Handle)
        {
            return false;
        }

        var sb = new StringBuilder(256);
        int len = NativeMethods.GetClassName(fg, sb, sb.Capacity);
        string cls = len > 0 ? sb.ToString() : string.Empty;
        if (cls is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd")
        {
            return false;
        }

        if (!NativeMethods.GetWindowRect(fg, out var fgRect))
        {
            return false;
        }

        IntPtr taskbarMon = NativeMethods.MonitorFromWindow(Handle, NativeMethods.MONITOR_DEFAULTTONEAREST);
        IntPtr fgMon = NativeMethods.MonitorFromWindow(fg, NativeMethods.MONITOR_DEFAULTTONEAREST);
        if (taskbarMon == IntPtr.Zero || fgMon != taskbarMon)
        {
            return false;
        }

        var mi = new NativeMethods.MONITORINFO
        {
            cbSize = Marshal.SizeOf<NativeMethods.MONITORINFO>()
        };
        if (!NativeMethods.GetMonitorInfo(taskbarMon, ref mi))
        {
            return false;
        }

        return fgRect.Left <= mi.rcMonitor.Left
            && fgRect.Top <= mi.rcMonitor.Top
            && fgRect.Right >= mi.rcMonitor.Right
            && fgRect.Bottom >= mi.rcMonitor.Bottom;
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        BeginInvokeSafe(() =>
        {
            if (_visibleBySetting)
            {
                RepositionAndRedraw();
            }
        });
    }

    private void OnUserPreferenceChanged(object? sender, UserPreferenceChangedEventArgs e)
    {
        BeginInvokeSafe(() =>
        {
            _theme = AppTheme.Current();
            _popup.RefreshTheme();
            if (_visibleBySetting)
            {
                RepositionAndRedraw();
            }
        });
    }

    private void BeginInvokeSafe(Action action)
    {
        if (_disposed || IsDisposed || !IsHandleCreated)
        {
            return;
        }

        try
        {
            BeginInvoke(action);
        }
        catch
        {
            // Ignore shutdown races.
        }
    }

    private void RepositionAndRedraw()
    {
        if (_disposed || !IsHandleCreated || !_visibleBySetting)
        {
            return;
        }

        float scale = Math.Max(1f, DeviceDpi / 96f);
        var (taskbarRect, edge) = GetTaskbarRectAndEdge(scale);
        _taskbarRect = taskbarRect;
        _taskbarEdge = edge;
        bool isVertical = edge is TaskbarEdge.Left or TaskbarEdge.Right;

        using var line1Font = CreateLine1Font(scale);
        using var line2Font = CreateLine2Font(scale);
        using var measureBmp = new Bitmap(1, 1, PixelFormat.Format32bppPArgb);
        using var measureG = Graphics.FromImage(measureBmp);
        measureG.TextRenderingHint = TextRenderingHint.AntiAlias;
        using var sf = CreateMeasureFormat();

        var layouts = new List<ItemLayout>(_groups.Count);
        int desiredOffsetPx = (int)Math.Round(Math.Max(0, _logicalOffsetX) * scale);

        if (!isVertical)
        {
            int stripHeight = Math.Max(24, taskbarRect.Height);
            float ringSize = Math.Max(16f, stripHeight - 8f * scale);
            float ringTextGap = 6f * scale;
            float itemGap = 16f * scale;
            float padX = 4f * scale;
            float cursorX = padX;

            // Stack the two lines by their ink extents, not by font line height: Nunito's
            // line height is ~1.36 em, which overflows a 32 px taskbar and clips line 2.
            // Reference strings cover parentheses, descenders and Vietnamese marks.
            var (ink1Top, ink1H) = MeasureInk(line1Font, "Gg(y)", sf);
            var (ink2Top, ink2H) = MeasureInk(line2Font, "Wg5%", sf);
            float inkGap = 1.5f * scale;
            float blockTop = (stripHeight - (ink1H + inkGap + ink2H)) / 2f;
            float line1Y = blockTop - ink1Top;
            float line2Y = blockTop + ink1H + inkGap - ink2Top;

            for (int i = 0; i < _groups.Count; i++)
            {
                var g = _groups[i];
                string line1 = g.Name;
                string line2 = UiFormat.FormatStripLine2(g);

                SizeF s1 = MeasureTight(measureG, line1, line1Font, sf);
                SizeF s2 = MeasureTight(measureG, line2, line2Font, sf);

                float textW = Math.Max(s1.Width, s2.Width);

                float ringY = (stripHeight - ringSize) / 2f;
                var ringRect = new RectangleF(cursorX, ringY, ringSize, ringSize);
                float textX = cursorX + ringSize + ringTextGap;

                float itemW = ringSize + ringTextGap + textW;
                var hitRect = new Rectangle(
                    (int)Math.Floor(cursorX - padX),
                    (int)Math.Floor(2f * scale),
                    (int)Math.Ceiling(itemW + padX * 2f),
                    Math.Max(1, stripHeight - (int)Math.Ceiling(4f * scale)));

                layouts.Add(new ItemLayout(
                    g,
                    hitRect,
                    ringRect,
                    new PointF(textX, line1Y),
                    new PointF(textX, line2Y),
                    line1,
                    line2,
                    IsVertical: false));

                cursorX += itemW + itemGap;
            }

            int totalWidth = layouts.Count > 0
                ? (int)Math.Ceiling(cursorX - itemGap + padX)
                : (int)Math.Ceiling(80f * scale);

            int maxWidth = Math.Max(40, taskbarRect.Width);
            totalWidth = Math.Clamp(totalWidth, 40, maxWidth);

            int minX = taskbarRect.Left;
            int maxX = Math.Max(minX, taskbarRect.Right - totalWidth);
            int x = Math.Clamp(taskbarRect.Left + desiredOffsetPx, minX, maxX);

            _stripBounds = new Rectangle(x, taskbarRect.Top, totalWidth, stripHeight);
        }
        else
        {
            int stripWidth = Math.Max(40, taskbarRect.Width);
            float ringSize = Math.Max(16f, Math.Min(stripWidth - 10f * scale, 28f * scale));
            float itemGap = 10f * scale;
            float padY = 4f * scale;
            float cursorY = padY;

            for (int i = 0; i < _groups.Count; i++)
            {
                var g = _groups[i];
                string line1 = g.Name.Length > 8 ? g.Name[..8] : g.Name;
                string line2 = UiFormat.FormatVerticalShort(g);

                SizeF s1 = MeasureTight(measureG, line1, line2Font, sf);
                SizeF s2 = MeasureTight(measureG, line2, line2Font, sf);

                float ringX = (stripWidth - ringSize) / 2f;
                var ringRect = new RectangleF(ringX, cursorY, ringSize, ringSize);

                float line1Y = cursorY + ringSize + 2f * scale;
                float line2Y = line1Y + s1.Height;
                float line1X = Math.Max(1f, (stripWidth - s1.Width) / 2f);
                float line2X = Math.Max(1f, (stripWidth - s2.Width) / 2f);

                float itemH = ringSize + 2f * scale + s1.Height + s2.Height;
                var hitRect = new Rectangle(
                    (int)Math.Floor(2f * scale),
                    (int)Math.Floor(cursorY - padY),
                    Math.Max(1, stripWidth - (int)Math.Ceiling(4f * scale)),
                    (int)Math.Ceiling(itemH + padY * 2f));

                layouts.Add(new ItemLayout(
                    g,
                    hitRect,
                    ringRect,
                    new PointF(line1X, line1Y),
                    new PointF(line2X, line2Y),
                    line1,
                    line2,
                    IsVertical: true));

                cursorY += itemH + itemGap;
            }

            int totalHeight = layouts.Count > 0
                ? (int)Math.Ceiling(cursorY - itemGap + padY)
                : (int)Math.Ceiling(60f * scale);

            int maxHeight = Math.Max(40, taskbarRect.Height);
            totalHeight = Math.Clamp(totalHeight, 40, maxHeight);

            int minY = taskbarRect.Top;
            int maxY = Math.Max(minY, taskbarRect.Bottom - totalHeight);
            int y = Math.Clamp(taskbarRect.Top + desiredOffsetPx, minY, maxY);

            _stripBounds = new Rectangle(taskbarRect.Left, y, stripWidth, totalHeight);
        }

        _layouts = layouts;

        if (Bounds != _stripBounds)
        {
            Bounds = _stripBounds;
        }

        RenderLayered(line1Font, line2Font, scale);
    }

    private void RedrawOnly()
    {
        if (_disposed || !IsHandleCreated)
        {
            return;
        }

        float scale = Math.Max(1f, DeviceDpi / 96f);
        using var line1Font = CreateLine1Font(scale);
        using var line2Font = CreateLine2Font(scale);
        RenderLayered(line1Font, line2Font, scale);
    }

    private void RenderLayered(Font line1Font, Font line2Font, float scale)
    {
        int width = Math.Max(1, _stripBounds.Width);
        int height = Math.Max(1, _stripBounds.Height);

        using var bmp = new Bitmap(width, height, PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.FromArgb(1, 0, 0, 0));
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TextRenderingHint = TextRenderingHint.AntiAlias;

            Color line2Color = _theme.IsDark ? Line2DarkColor : Line2LightColor;
            using var textBrush = new SolidBrush(_theme.TextPrimary);
            using var dimBrush = new SolidBrush(line2Color);
            using var hoverBrush = new SolidBrush(_theme.HoverBack);
            using var sf = CreateMeasureFormat();

            for (int i = 0; i < _layouts.Count; i++)
            {
                var item = _layouts[i];

                if (i == _hoveredIndex)
                {
                    using var path = RingPainter.CreateRoundedRectPath(item.HitRect, 4f * scale);
                    g.FillPath(hoverBrush, path);
                }

                int? fh = item.Group.IsLoading ? null : item.Group.FiveHour?.RemainingPercent;
                int? wk = item.Group.IsLoading ? null : item.Group.Weekly?.RemainingPercent;

                RingPainter.DrawRings(g, item.RingRect, fh, wk, _theme.IsDark, item.Group.IsAlert);

                Font topFont = item.IsVertical ? line2Font : line1Font;
                FillText(g, item.Line1Text, topFont, textBrush, item.Line1Pos, sf);
                FillText(g, item.Line2Text, line2Font, dimBrush, item.Line2Pos, sf);
            }
        }

        IntPtr screenDc = NativeMethods.GetDC(IntPtr.Zero);
        IntPtr memDc = NativeMethods.CreateCompatibleDC(screenDc);
        IntPtr hBitmap = IntPtr.Zero;
        IntPtr oldBitmap = IntPtr.Zero;

        try
        {
            hBitmap = bmp.GetHbitmap(Color.FromArgb(0));
            oldBitmap = NativeMethods.SelectObject(memDc, hBitmap);

            var size = new NativeMethods.SIZE(width, height);
            var srcPt = new NativeMethods.POINT(0, 0);
            var dstPt = new NativeMethods.POINT(_stripBounds.X, _stripBounds.Y);
            var blend = new NativeMethods.BLENDFUNCTION
            {
                BlendOp = NativeMethods.AC_SRC_OVER,
                BlendFlags = 0,
                SourceConstantAlpha = 255,
                AlphaFormat = NativeMethods.AC_SRC_ALPHA
            };

            NativeMethods.UpdateLayeredWindow(
                Handle,
                screenDc,
                ref dstPt,
                ref size,
                memDc,
                ref srcPt,
                0,
                ref blend,
                NativeMethods.ULW_ALPHA);
        }
        finally
        {
            if (oldBitmap != IntPtr.Zero)
            {
                NativeMethods.SelectObject(memDc, oldBitmap);
            }

            if (hBitmap != IntPtr.Zero)
            {
                NativeMethods.DeleteObject(hBitmap);
            }

            NativeMethods.DeleteDC(memDc);
            NativeMethods.ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    private static (Rectangle Rect, TaskbarEdge Edge) GetTaskbarRectAndEdge(float scale)
    {
        var abd = new NativeMethods.APPBARDATA
        {
            cbSize = Marshal.SizeOf<NativeMethods.APPBARDATA>()
        };

        IntPtr res = NativeMethods.SHAppBarMessage(NativeMethods.ABM_GETTASKBARPOS, ref abd);
        if (res != IntPtr.Zero)
        {
            var rect = abd.rc.ToRectangle();
            if (rect.Width > 0 && rect.Height > 0)
            {
                var edge = abd.uEdge <= 3 ? (TaskbarEdge)abd.uEdge : TaskbarEdge.Bottom;
                return (rect, edge);
            }
        }

        var screen = Screen.PrimaryScreen ?? Screen.AllScreens.FirstOrDefault();
        if (screen is not null)
        {
            var bounds = screen.Bounds;
            var work = screen.WorkingArea;

            if (work.Top > bounds.Top)
            {
                return (new Rectangle(bounds.Left, bounds.Top, bounds.Width, work.Top - bounds.Top), TaskbarEdge.Top);
            }

            if (work.Bottom < bounds.Bottom)
            {
                return (new Rectangle(bounds.Left, work.Bottom, bounds.Width, bounds.Bottom - work.Bottom), TaskbarEdge.Bottom);
            }

            if (work.Left > bounds.Left)
            {
                return (new Rectangle(bounds.Left, bounds.Top, work.Left - bounds.Left, bounds.Height), TaskbarEdge.Left);
            }

            if (work.Right < bounds.Right)
            {
                return (new Rectangle(work.Right, bounds.Top, bounds.Right - work.Right, bounds.Height), TaskbarEdge.Right);
            }

            int fallbackH = (int)Math.Round(40f * scale);
            return (new Rectangle(bounds.Left, bounds.Bottom - fallbackH, bounds.Width, fallbackH), TaskbarEdge.Bottom);
        }

        return (new Rectangle(0, 0, 800, (int)Math.Round(32f * scale)), TaskbarEdge.Top);
    }

    // Rounded Nunito Black for both lines; line 2 is smaller and dimmer for hierarchy.
    private static Font CreateLine1Font(float scale) => AppFonts.CreateRoundedBold(10f * scale * (96f / 72f));

    private static Font CreateLine2Font(float scale) => AppFonts.CreateRoundedBold(9f * scale * (96f / 72f));

    // Text is filled as a path: DrawString on a near-transparent layered bitmap loses edge
    // coverage and looks thin, while a filled path keeps full, solid antialiased glyphs.
    private static void FillText(Graphics g, string text, Font font, Brush brush, PointF origin, StringFormat sf)
    {
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        using var path = new GraphicsPath();
        path.AddString(text, font.FontFamily, (int)font.Style, font.Size, origin, sf);
        g.FillPath(brush, path);
    }

    // Vertical ink extent of a reference string relative to its draw origin.
    private static (float Top, float Height) MeasureInk(Font font, string reference, StringFormat sf)
    {
        using var path = new GraphicsPath();
        path.AddString(reference, font.FontFamily, (int)font.Style, font.Size, PointF.Empty, sf);
        RectangleF b = path.GetBounds();
        return (b.Top, b.Height);
    }

    private static StringFormat CreateMeasureFormat()
    {
        var sf = new StringFormat(StringFormat.GenericTypographic);
        sf.FormatFlags |= StringFormatFlags.NoWrap | StringFormatFlags.MeasureTrailingSpaces;
        return sf;
    }

    private static SizeF MeasureTight(Graphics g, string text, Font font, StringFormat sf)
    {
        SizeF size = g.MeasureString(text, font, int.MaxValue, sf);
        return new SizeF(size.Width + 1f, size.Height);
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
            RemoveForegroundHook();
            SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
            SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
            _topMostTimer.Dispose();
            _hoverTimer.Dispose();
            _hidePopupTimer.Dispose();
            _contextMenu?.Dispose();
            _contextMenu = null;
        }

        base.Dispose(disposing);
    }
}
