using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace QuotaTray;

public sealed class SettingsForm : Form
{
    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    private sealed class RoundedCardPanel : Panel
    {
        internal Palette Palette { get; set; } = Palette.Current();

        public RoundedCardPanel()
        {
            DoubleBuffered = true;
            ResizeRedraw = true;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            using (var bgBrush = new SolidBrush(Palette.WindowBack))
            {
                e.Graphics.FillRectangle(bgBrush, ClientRectangle);
            }

            float scale = Math.Max(1f, DeviceDpi / 96f);
            var cardRect = new RectangleF(0f, 0f, ClientSize.Width, Math.Max(1f, ClientSize.Height - 2f));
            EmbossPainter.DrawCard(e.Graphics, cardRect, 12f * scale, Palette, hover: false);
        }
    }

    private readonly Font _dialogFont;
    private readonly TableLayoutPanel _root;
    private readonly FlowLayoutPanel _refreshRow;
    private readonly Label _refreshLabel;
    private readonly NumericUpDown _refreshNumeric;
    private readonly Label _minutesLabel;
    private readonly RoundedCardPanel _closeCard;
    private readonly FlowLayoutPanel _closePanel;
    private readonly Label _closeCaptionLabel;
    private readonly RadioButton _hideToTrayRadio;
    private readonly RadioButton _exitRadio;
    private readonly CheckBox _showOnTaskbarCheck;
    private readonly FlowLayoutPanel _offsetRow;
    private readonly Label _offsetLabel;
    private readonly NumericUpDown _offsetNumeric;
    private readonly EmbossedButton _defaultOffsetButton;
    private readonly Label _hintLabel;
    private readonly CheckBox _openAtLoginCheck;
    private readonly CheckBox _startMinimizedCheck;
    private readonly CheckBox _exitAfterFailuresCheck;
    private readonly FlowLayoutPanel _buttonsPanel;
    private readonly EmbossedButton _saveButton;
    private readonly EmbossedButton _cancelButton;

    private Palette _palette;
    private bool _disposed;

    public SettingsForm(AppSettings settings, Icon appIcon)
    {
        SuspendLayout();

        _palette = Palette.Current();
        _dialogFont = AppFonts.CreateUi(9f);

        Text = "QuotaTray Settings";
        Icon = appIcon;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MinimizeBox = false;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleDimensions = new SizeF(96f, 96f);
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Font = _dialogFont;
        Padding = new Padding(14);

        _root = new TableLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            Dock = DockStyle.Fill,
            Margin = new Padding(0),
            Padding = new Padding(0)
        };
        _root.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        // 1. Refresh interval
        _refreshRow = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.LeftToRight,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = false,
            Margin = new Padding(0, 0, 0, 10)
        };

        _refreshLabel = new Label
        {
            Text = "Refresh every",
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(0, 0, 6, 0)
        };

        _refreshNumeric = new NumericUpDown
        {
            Minimum = 1,
            Maximum = 240,
            Value = Math.Clamp(settings.RefreshMinutes, 1, 240),
            Width = 72,
            BorderStyle = BorderStyle.FixedSingle,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(0, 0, 6, 0)
        };

        _minutesLabel = new Label
        {
            Text = "minutes",
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(0)
        };

        _refreshRow.Controls.Add(_refreshLabel);
        _refreshRow.Controls.Add(_refreshNumeric);
        _refreshRow.Controls.Add(_minutesLabel);
        _root.Controls.Add(_refreshRow);

        // 2. Close button action (rounded card panel)
        _closeCard = new RoundedCardPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Dock = DockStyle.Fill,
            Padding = new Padding(14, 10, 14, 12),
            Margin = new Padding(0, 0, 0, 12)
        };

        _closePanel = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.TopDown,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = false,
            Dock = DockStyle.Fill,
            Margin = new Padding(0)
        };

        _closeCaptionLabel = new Label
        {
            Text = "When closing the window (X)",
            AutoSize = true,
            Margin = new Padding(0, 0, 0, 6)
        };

        _hideToTrayRadio = new RadioButton
        {
            Text = "Hide to system tray",
            AutoSize = true,
            Checked = settings.CloseAction == CloseAction.HideToTray,
            Margin = new Padding(0, 2, 0, 4)
        };

        _exitRadio = new RadioButton
        {
            Text = "Exit application",
            AutoSize = true,
            Checked = settings.CloseAction == CloseAction.Exit,
            Margin = new Padding(0, 0, 0, 2)
        };

        _closePanel.Controls.Add(_closeCaptionLabel);
        _closePanel.Controls.Add(_hideToTrayRadio);
        _closePanel.Controls.Add(_exitRadio);
        _closeCard.Controls.Add(_closePanel);
        _root.Controls.Add(_closeCard);

        // 3. Show on taskbar
        _showOnTaskbarCheck = new CheckBox
        {
            Text = "Show on taskbar",
            AutoSize = true,
            Checked = settings.ShowOnTaskbar,
            Margin = new Padding(0, 0, 0, 8)
        };
        _root.Controls.Add(_showOnTaskbarCheck);

        // 4. Taskbar offset + Default button + hint
        _offsetRow = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.LeftToRight,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = false,
            Margin = new Padding(0, 0, 0, 2)
        };

        _offsetLabel = new Label
        {
            Text = "Position on taskbar (px from left edge)",
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(0, 0, 8, 0)
        };

        _offsetNumeric = new NumericUpDown
        {
            Minimum = 0,
            Maximum = 3000,
            Value = Math.Clamp(settings.StripOffsetX, 0, 3000),
            Width = 76,
            BorderStyle = BorderStyle.FixedSingle,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(0, 0, 6, 0)
        };

        _defaultOffsetButton = new EmbossedButton
        {
            Text = "Default",
            IsPrimary = false,
            Cursor = Cursors.Hand,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(0)
        };
        _defaultOffsetButton.Click += (_, _) => _offsetNumeric.Value = 96;

        _offsetRow.Controls.Add(_offsetLabel);
        _offsetRow.Controls.Add(_offsetNumeric);
        _offsetRow.Controls.Add(_defaultOffsetButton);
        _root.Controls.Add(_offsetRow);

        _hintLabel = new Label
        {
            Text = "You can also drag the rings on the taskbar.",
            AutoSize = true,
            Margin = new Padding(0, 0, 0, 10)
        };
        _root.Controls.Add(_hintLabel);

        // 5. Open at login
        _openAtLoginCheck = new CheckBox
        {
            Text = "Open at login",
            AutoSize = true,
            Checked = settings.OpenAtLogin,
            Margin = new Padding(0, 0, 0, 6)
        };
        _root.Controls.Add(_openAtLoginCheck);

        // 6. Start minimized
        _startMinimizedCheck = new CheckBox
        {
            Text = "Start minimized to tray",
            AutoSize = true,
            Checked = settings.StartMinimized,
            Margin = new Padding(0, 0, 0, 6)
        };
        _root.Controls.Add(_startMinimizedCheck);

        // 7. Exit after 3 failed checks
        _exitAfterFailuresCheck = new CheckBox
        {
            Text = "Exit after 3 failed checks",
            AutoSize = true,
            Checked = settings.ExitAfterFailures,
            Margin = new Padding(0, 0, 0, 14)
        };
        _root.Controls.Add(_exitAfterFailuresCheck);

        // 8. Save / Cancel buttons right-aligned
        _buttonsPanel = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.LeftToRight,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = false,
            Anchor = AnchorStyles.Right,
            Margin = new Padding(0)
        };

        _saveButton = new EmbossedButton
        {
            Text = "Save",
            IsPrimary = true,
            Cursor = Cursors.Hand,
            DialogResult = DialogResult.OK,
            Margin = new Padding(0, 0, 8, 0)
        };

        _cancelButton = new EmbossedButton
        {
            Text = "Cancel",
            IsPrimary = false,
            Cursor = Cursors.Hand,
            DialogResult = DialogResult.Cancel,
            Margin = new Padding(0)
        };

        SizeButtons(forDesignDpi: true);

        _buttonsPanel.Controls.Add(_saveButton);
        _buttonsPanel.Controls.Add(_cancelButton);
        _root.Controls.Add(_buttonsPanel);

        Controls.Add(_root);

        AcceptButton = _saveButton;
        CancelButton = _cancelButton;

        ApplyTheme();
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;

        ResumeLayout(performLayout: true);
    }

    public void ApplyTo(AppSettings settings)
    {
        settings.RefreshMinutes = (int)_refreshNumeric.Value;
        settings.CloseAction = _exitRadio.Checked ? CloseAction.Exit : CloseAction.HideToTray;
        settings.ShowOnTaskbar = _showOnTaskbarCheck.Checked;
        settings.StripOffsetX = (int)_offsetNumeric.Value;
        settings.OpenAtLogin = _openAtLoginCheck.Checked;
        settings.StartMinimized = _startMinimizedCheck.Checked;
        settings.ExitAfterFailures = _exitAfterFailuresCheck.Checked;
        settings.Normalize();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ApplyTitleBarTheme();
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        SizeButtons(forDesignDpi: false);
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        SizeButtons(forDesignDpi: false);
        _closeCard.Invalidate();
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

    private void ApplyTheme()
    {
        BackColor = _palette.WindowBack;
        ForeColor = _palette.TextPrimary;

        _root.BackColor = _palette.WindowBack;
        _refreshRow.BackColor = _palette.WindowBack;
        _offsetRow.BackColor = _palette.WindowBack;
        _buttonsPanel.BackColor = _palette.WindowBack;

        _refreshLabel.BackColor = _palette.WindowBack;
        _refreshLabel.ForeColor = _palette.TextPrimary;
        _minutesLabel.BackColor = _palette.WindowBack;
        _minutesLabel.ForeColor = _palette.TextPrimary;
        _offsetLabel.BackColor = _palette.WindowBack;
        _offsetLabel.ForeColor = _palette.TextPrimary;

        _hintLabel.BackColor = _palette.WindowBack;
        _hintLabel.ForeColor = _palette.TextFaint;

        _refreshNumeric.BackColor = _palette.CardBack;
        _refreshNumeric.ForeColor = _palette.TextPrimary;
        _offsetNumeric.BackColor = _palette.CardBack;
        _offsetNumeric.ForeColor = _palette.TextPrimary;

        _closeCard.Palette = _palette;
        _closeCard.BackColor = _palette.CardBack;
        _closePanel.BackColor = _palette.CardBack;
        _closeCaptionLabel.BackColor = _palette.CardBack;
        _closeCaptionLabel.ForeColor = _palette.TextPrimary;
        _hideToTrayRadio.BackColor = _palette.CardBack;
        _hideToTrayRadio.ForeColor = _palette.TextPrimary;
        _exitRadio.BackColor = _palette.CardBack;
        _exitRadio.ForeColor = _palette.TextPrimary;

        _showOnTaskbarCheck.BackColor = _palette.WindowBack;
        _showOnTaskbarCheck.ForeColor = _palette.TextPrimary;
        _openAtLoginCheck.BackColor = _palette.WindowBack;
        _openAtLoginCheck.ForeColor = _palette.TextPrimary;
        _startMinimizedCheck.BackColor = _palette.WindowBack;
        _startMinimizedCheck.ForeColor = _palette.TextPrimary;
        _exitAfterFailuresCheck.BackColor = _palette.WindowBack;
        _exitAfterFailuresCheck.ForeColor = _palette.TextPrimary;

        _defaultOffsetButton.Palette = _palette;
        _defaultOffsetButton.FaceColor = _palette.ButtonBack;
        _defaultOffsetButton.ForeColor = _palette.TextPrimary;
        _defaultOffsetButton.DisabledForeColor = _palette.TextFaint;

        _saveButton.Palette = _palette;
        _saveButton.FaceColor = _palette.PrimaryButtonBack;
        _saveButton.ForeColor = _palette.PrimaryButtonText;
        _saveButton.DisabledForeColor = _palette.TextFaint;

        _cancelButton.Palette = _palette;
        _cancelButton.FaceColor = _palette.ButtonBack;
        _cancelButton.ForeColor = _palette.TextPrimary;
        _cancelButton.DisabledForeColor = _palette.TextFaint;

        ApplyTitleBarTheme();
        _closeCard.Invalidate();
        Invalidate(true);
    }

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
                ApplyTheme();
            });
        }
        catch
        {
            // Ignore races during shutdown.
        }
    }

    private void SizeButtons(bool forDesignDpi)
    {
        SizeEmbossedButton(_defaultOffsetButton, forDesignDpi);
        SizeEmbossedButton(_saveButton, forDesignDpi);
        SizeEmbossedButton(_cancelButton, forDesignDpi);
    }

    private void SizeEmbossedButton(EmbossedButton button, bool forDesignDpi)
    {
        float scale = Math.Max(1f, DeviceDpi / 96f);
        Size textSize = TextRenderer.MeasureText(
            button.Text,
            _dialogFont,
            new Size(int.MaxValue, int.MaxValue),
            TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);

        if (forDesignDpi)
        {
            int logicalW = (int)Math.Ceiling(textSize.Width / scale) + 24;
            int logicalH = (int)Math.Ceiling(textSize.Height / scale) + 8;
            button.Size = new Size(Math.Max(84, logicalW), Math.Max(28, logicalH));
        }
        else
        {
            int minW = (int)Math.Ceiling(84f * scale);
            int minH = (int)Math.Ceiling(28f * scale);
            int padX = (int)Math.Ceiling(24f * scale);
            int padY = (int)Math.Ceiling(8f * scale);
            button.Size = new Size(Math.Max(minW, textSize.Width + padX), Math.Max(minH, textSize.Height + padY));
        }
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
        }

        base.Dispose(disposing);
        if (disposing)
        {
            _dialogFont.Dispose();
        }
    }
}
