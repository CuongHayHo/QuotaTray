using Microsoft.Win32;

namespace QuotaTray;

internal static class Program
{
    private const string MutexName = @"Local\QuotaTray.SingleInstance";
    public const string ShowMainEventName = @"Local\QuotaTray.ShowMain";

    [STAThread]
    private static void Main(string[] args)
    {
        using var mutex = new Mutex(initiallyOwned: true, MutexName, out bool createdNew);
        if (!createdNew)
        {
            SignalExistingInstance();
            return;
        }

        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => LogError("UI ThreadException", e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            LogError("UnhandledException", e.ExceptionObject as Exception);

        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        var settings = AppSettings.Load();
        SyncStartupSettings(settings);

        bool isAutoStart = args.Any(a => a.Equals("--autostart", StringComparison.OrdinalIgnoreCase));

        using var context = new QuotaAppContext(settings, isAutoStart);
        Application.Run(context);

        GC.KeepAlive(mutex);
    }

    private static void SyncStartupSettings(AppSettings settings)
    {
        if (!settings.FirstRunDone)
        {
            settings.OpenAtLogin = true;
            try
            {
                AutoStart.SetEnabled(true);
            }
            catch (Exception ex)
            {
                LogError("AutoStart.FirstRun", ex);
            }

            settings.FirstRunDone = true;
            settings.Save();
            return;
        }

        try
        {
            AutoStart.SetEnabled(settings.OpenAtLogin);
        }
        catch (Exception ex)
        {
            LogError("AutoStart.Sync", ex);
        }
    }

    private static void SignalExistingInstance()
    {
        try
        {
            if (EventWaitHandle.TryOpenExisting(ShowMainEventName, out var showEvent))
            {
                using (showEvent)
                {
                    // This process was started by the user, so it may hand the foreground
                    // right to the running instance; otherwise its window opens behind others.
                    NativeMethods.AllowSetForegroundWindow(NativeMethods.ASFW_ANY);
                    showEvent.Set();
                }
            }
        }
        catch
        {
            // Ignore signaling errors if the existing instance is shutting down.
        }
    }

    public static void LogError(string source, Exception? ex)
    {
        try
        {
            string dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "QuotaTray");
            Directory.CreateDirectory(dir);
            string logPath = Path.Combine(dir, "error.log");
            string entry = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {source}: {ex}{Environment.NewLine}{Environment.NewLine}";
            File.AppendAllText(logPath, entry);
        }
        catch
        {
            // Ignore logging failures so the app never crashes while logging.
        }
    }
}

public sealed class QuotaAppContext : ApplicationContext
{
    private static readonly TimeSpan ManualRefreshCooldown = TimeSpan.FromSeconds(30);

    private readonly AppSettings _settings;
    private readonly Control _uiInvoker;
    private readonly EventWaitHandle _showMainEvent;
    private RegisteredWaitHandle? _showMainWaitHandle;

    private readonly QuotaFetcher _fetcher;
    private readonly TaskbarStrip _strip;
    private readonly DetailPopup _popup;
    private readonly MainForm _mainForm;
    private readonly TrayIcon _trayIcon;
    private readonly System.Windows.Forms.Timer _schedulerTimer;
    private readonly System.Windows.Forms.Timer _resumeTimer;
    private readonly System.Windows.Forms.Timer _exitTimer;
    private readonly CancellationTokenSource _cts = new();
    private readonly Icon _appIcon;
    private IntPtr _appIconHandle;

    private readonly Dictionary<QuotaSource, SourceHealth> _health = new()
    {
        [QuotaSource.Agy] = new SourceHealth(),
        [QuotaSource.Claude] = new SourceHealth()
    };

    private List<QuotaGroup> _lastGroups;
    private DateTime _lastRefreshCompletedUtc = DateTime.MinValue;
    private SettingsForm? _settingsForm;
    private bool _hideBalloonShown;
    private bool _isRefreshing;
    private bool _isExiting;
    private bool _disposed;

    public QuotaAppContext(AppSettings settings, bool isAutoStart)
    {
        _settings = settings;

        _uiInvoker = new Control();
        _uiInvoker.CreateControl();
        _ = _uiInvoker.Handle;

        _showMainEvent = new EventWaitHandle(false, EventResetMode.AutoReset, Program.ShowMainEventName);
        _showMainWaitHandle = ThreadPool.RegisterWaitForSingleObject(
            _showMainEvent,
            OnShowMainSignaled,
            state: null,
            millisecondsTimeOutInterval: Timeout.Infinite,
            executeOnlyOnce: false);

        (_appIcon, _appIconHandle) = RingPainter.CreateAppIcon();

        var initialGroups = CreateLoadingPlaceholders();
        _lastGroups = initialGroups;
        _fetcher = new QuotaFetcher(initialGroups);

        _popup = new DetailPopup();
        _popup.SetRefreshMinutes(_settings.RefreshMinutes);

        _strip = new TaskbarStrip(_popup, BuildContextMenu);
        _strip.ApplyOffset(_settings.StripOffsetX);

        _mainForm = new MainForm(_appIcon, _settings);
        _trayIcon = new TrayIcon(BuildContextMenu);

        PushGroupsToUi(initialGroups);

        _strip.OpenMainRequested += ShowMainForm;
        _strip.OffsetChanged += OnStripOffsetChanged;

        _mainForm.RefreshRequested += RequestManualRefresh;
        _mainForm.SettingsRequested += OpenSettings;
        _mainForm.ExitRequested += ExitApplication;
        _mainForm.HiddenToTray += OnMainFormHiddenToTray;

        _trayIcon.OpenMainRequested += ShowMainForm;

        _schedulerTimer = new System.Windows.Forms.Timer
        {
            Interval = (int)TimeSpan.FromSeconds(30).TotalMilliseconds
        };
        _schedulerTimer.Tick += OnSchedulerTick;
        _schedulerTimer.Start();

        _resumeTimer = new System.Windows.Forms.Timer
        {
            Interval = (int)TimeSpan.FromSeconds(10).TotalMilliseconds
        };
        _resumeTimer.Tick += (_, _) =>
        {
            try
            {
                _resumeTimer.Stop();
                _ = RefreshAsync(fetchAgy: true, fetchClaude: true);
            }
            catch (Exception ex)
            {
                Program.LogError("ResumeTimer", ex);
            }
        };

        _exitTimer = new System.Windows.Forms.Timer
        {
            Interval = (int)TimeSpan.FromSeconds(3).TotalMilliseconds
        };
        _exitTimer.Tick += (_, _) =>
        {
            try
            {
                _exitTimer.Stop();
                ExitApplication();
            }
            catch (Exception ex)
            {
                Program.LogError("ExitTimer", ex);
            }
        };

        SystemEvents.PowerModeChanged += OnPowerModeChanged;

        _strip.SetVisibleBySetting(_settings.ShowOnTaskbar);

        _ = isAutoStart;
        if (!_settings.StartMinimized)
        {
            ShowMainForm();
        }

        _ = RefreshAsync(fetchAgy: true, fetchClaude: true);
    }

    public int GetCooldownSecondsRemaining()
    {
        if (_lastRefreshCompletedUtc == DateTime.MinValue)
        {
            return 0;
        }

        TimeSpan elapsed = DateTime.UtcNow - _lastRefreshCompletedUtc;
        if (elapsed < TimeSpan.Zero)
        {
            return 0;
        }

        double remaining = (ManualRefreshCooldown - elapsed).TotalSeconds;
        return remaining > 0 ? (int)Math.Ceiling(remaining) : 0;
    }

    private ContextMenuStrip BuildContextMenu()
    {
        return AppMenu.Build(
            onRefresh: RequestManualRefresh,
            onOpenMain: ShowMainForm,
            onOpenSettings: OpenSettings,
            getShowOnTaskbar: () => _settings.ShowOnTaskbar,
            onToggleShowOnTaskbar: SetShowOnTaskbar,
            onExit: ExitApplication,
            getCooldownSeconds: GetCooldownSecondsRemaining);
    }

    private static List<QuotaGroup> CreateLoadingPlaceholders()
    {
        return
        [
            new QuotaGroup { Name = "Gemini", IsLoading = true, IsAgy = true },
            new QuotaGroup { Name = "Claude/GPT (agy)", IsLoading = true, IsAgy = true },
            new QuotaGroup { Name = "Claude Pro", IsLoading = true, IsAgy = false }
        ];
    }

    private void OnSchedulerTick(object? sender, EventArgs e)
    {
        try
        {
            if (_isExiting || _isRefreshing)
            {
                return;
            }

            DateTime nowUtc = DateTime.UtcNow;
            bool fetchAgy = _health[QuotaSource.Agy].NextAttemptUtc <= nowUtc;
            bool fetchClaude = _health[QuotaSource.Claude].NextAttemptUtc <= nowUtc;

            if (!fetchAgy && !fetchClaude)
            {
                return;
            }

            _ = RefreshAsync(fetchAgy, fetchClaude);
        }
        catch (Exception ex)
        {
            Program.LogError("SchedulerTick", ex);
        }
    }

    private void RequestManualRefresh()
    {
        try
        {
            if (_isExiting || _isRefreshing || GetCooldownSecondsRemaining() > 0)
            {
                return;
            }

            _ = RefreshAsync(fetchAgy: true, fetchClaude: true);
        }
        catch (Exception ex)
        {
            Program.LogError("RequestManualRefresh", ex);
        }
    }

    private void OnShowMainSignaled(object? state, bool timedOut)
    {
        if (_isExiting || _disposed)
        {
            return;
        }

        try
        {
            if (!_uiInvoker.IsDisposed && _uiInvoker.IsHandleCreated)
            {
                _uiInvoker.BeginInvoke(ShowMainForm);
            }
        }
        catch
        {
            // Ignore invoke races during shutdown.
        }
    }

    private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        if (_isExiting || e.Mode != PowerModes.Resume)
        {
            return;
        }

        try
        {
            if (!_uiInvoker.IsDisposed && _uiInvoker.IsHandleCreated)
            {
                _uiInvoker.BeginInvoke(() =>
                {
                    if (!_isExiting)
                    {
                        _resumeTimer.Stop();
                        _resumeTimer.Start();
                    }
                });
            }
        }
        catch
        {
            // Ignore invoke races during shutdown.
        }
    }

    private void OnStripOffsetChanged(int logicalOffsetX)
    {
        _settings.StripOffsetX = Math.Clamp(logicalOffsetX, 0, 3000);
        _settings.Save();
    }

    private void SetShowOnTaskbar(bool show)
    {
        if (_isExiting)
        {
            return;
        }

        _settings.ShowOnTaskbar = show;
        _settings.Save();
        _strip.SetVisibleBySetting(show);
        _trayIcon.RebuildMenu();
    }

    private void OnMainFormHiddenToTray()
    {
        if (_hideBalloonShown || _isExiting)
        {
            return;
        }

        _hideBalloonShown = true;
        _trayIcon.ShowBalloonTip(
            "QuotaTray",
            "QuotaTray is still running in the background. Click the tray icon to reopen it.",
            2000);
    }

    private void OpenSettings()
    {
        if (_isExiting)
        {
            return;
        }

        if (_settingsForm is not null && !_settingsForm.IsDisposed)
        {
            if (_settingsForm.WindowState == FormWindowState.Minimized)
            {
                _settingsForm.WindowState = FormWindowState.Normal;
            }

            _settingsForm.Activate();
            _settingsForm.BringToFront();
            return;
        }

        int oldRefreshMinutes = _settings.RefreshMinutes;
        using var form = new SettingsForm(_settings, _appIcon);
        _settingsForm = form;
        try
        {
            IWin32Window? owner = !_mainForm.IsDisposed && _mainForm.Visible ? _mainForm : null;
            DialogResult result = owner is not null ? form.ShowDialog(owner) : form.ShowDialog();
            if (result == DialogResult.OK)
            {
                form.ApplyTo(_settings);
                ApplyAndSaveSettings(refreshMinutesChanged: _settings.RefreshMinutes != oldRefreshMinutes);
            }
        }
        finally
        {
            _settingsForm = null;
        }
    }

    private void ApplyAndSaveSettings(bool refreshMinutesChanged)
    {
        _settings.Save();

        if (refreshMinutesChanged)
        {
            DateTime nowUtc = DateTime.UtcNow;
            foreach (SourceHealth health in _health.Values)
            {
                if (health.ConsecutiveFailures < 3)
                {
                    health.NextAttemptUtc = nowUtc.AddMinutes(_settings.RefreshMinutes);
                }
            }

            ApplyHealthToGroups(_lastGroups);
            PushGroupsToUi(_lastGroups);
        }

        _popup.SetRefreshMinutes(_settings.RefreshMinutes);
        _strip.ApplyOffset(_settings.StripOffsetX);
        _strip.SetVisibleBySetting(_settings.ShowOnTaskbar);
        _trayIcon.RebuildMenu();

        try
        {
            AutoStart.SetEnabled(_settings.OpenAtLogin);
        }
        catch (Exception ex)
        {
            Program.LogError("AutoStart.SetEnabled", ex);
            string msg = $"Could not update the open-at-login setting:\n{ex.Message}";
            IWin32Window? owner = !_mainForm.IsDisposed && _mainForm.Visible ? _mainForm : null;
            if (owner is not null)
            {
                MessageBox.Show(owner, msg, "QuotaTray Settings", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            else
            {
                MessageBox.Show(msg, "QuotaTray Settings", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
    }

    private async Task RefreshAsync(bool fetchAgy, bool fetchClaude)
    {
        if (_isRefreshing || _isExiting || (!fetchAgy && !fetchClaude))
        {
            return;
        }

        _isRefreshing = true;
        if (!_mainForm.IsDisposed)
        {
            _mainForm.SetRefreshing(true);
        }

        try
        {
            FetchOutcome outcome = await _fetcher.FetchAsync(fetchAgy, fetchClaude, _cts.Token);
            if (_isExiting)
            {
                return;
            }

            DateTime nowUtc = DateTime.UtcNow;
            _lastRefreshCompletedUtc = nowUtc;

            if (outcome.AgyFetched)
            {
                UpdateSourceHealth(QuotaSource.Agy, outcome.AgyError, nowUtc);
            }

            if (outcome.ClaudeFetched)
            {
                UpdateSourceHealth(QuotaSource.Claude, outcome.ClaudeError, nowUtc);
            }

            ApplyHealthToGroups(outcome.Groups);
            _lastGroups = outcome.Groups;
            PushGroupsToUi(outcome.Groups);
        }
        catch (OperationCanceledException)
        {
            // Expected when exiting.
        }
        catch (Exception ex)
        {
            Program.LogError("RefreshAsync", ex);
        }
        finally
        {
            _isRefreshing = false;
            if (!_isExiting && !_mainForm.IsDisposed)
            {
                _mainForm.SetRefreshCooldown(GetCooldownSecondsRemaining());
                _mainForm.SetRefreshing(false);
            }
        }
    }

    private void UpdateSourceHealth(QuotaSource source, string? error, DateTime nowUtc)
    {
        SourceHealth health = _health[source];
        string sourceName = source == QuotaSource.Agy ? "agy" : "Claude";

        if (error is null)
        {
            if (health.Alerted)
            {
                _trayIcon.ShowBalloonTip("QuotaTray", $"{sourceName} usage check is back online.", 4000);
            }

            health.ConsecutiveFailures = 0;
            health.LastError = null;
            health.Alerted = false;
            health.NextAttemptUtc = nowUtc.AddMinutes(_settings.RefreshMinutes);
            return;
        }

        health.ConsecutiveFailures++;
        health.LastError = error;

        int delayMinutes;
        if (health.ConsecutiveFailures < 3)
        {
            delayMinutes = _settings.RefreshMinutes;
        }
        else
        {
            int shift = Math.Min(health.ConsecutiveFailures - 3, 10);
            int backoff = Math.Min(60, 5 * (1 << shift));
            delayMinutes = Math.Max(_settings.RefreshMinutes, backoff);
        }

        health.NextAttemptUtc = nowUtc.AddMinutes(delayMinutes);

        if (health.ConsecutiveFailures == 3 && !health.Alerted)
        {
            string reason = ShortenForBalloon(health.LastError, 100);
            _trayIcon.ShowBalloonTip("QuotaTray", $"{sourceName} usage check failed 3 times: {reason}", 4000);
            health.Alerted = true;

            if (_settings.ExitAfterFailures && !_isExiting && !_exitTimer.Enabled)
            {
                _exitTimer.Start();
            }
        }
    }

    private void ApplyHealthToGroups(List<QuotaGroup> groups)
    {
        foreach (QuotaGroup group in groups)
        {
            SourceHealth health = group.IsAgy ? _health[QuotaSource.Agy] : _health[QuotaSource.Claude];
            group.FailureStreak = health.ConsecutiveFailures;
            group.NextRetryLocal = health.ConsecutiveFailures > 0
                ? health.NextAttemptUtc.ToLocalTime()
                : null;
        }
    }

    private void PushGroupsToUi(List<QuotaGroup> groups)
    {
        if (!_strip.IsDisposed)
        {
            _strip.UpdateGroups(groups);
        }

        if (!_popup.IsDisposed)
        {
            _popup.UpdateGroups(groups);
        }

        if (!_mainForm.IsDisposed)
        {
            _mainForm.UpdateGroups(groups);
        }

        _trayIcon.UpdateGroups(groups);
    }

    private static string ShortenForBalloon(string? text, int maxLength)
    {
        string trimmed = string.IsNullOrWhiteSpace(text) ? "unknown error" : text.Trim();
        return trimmed.Length <= maxLength ? trimmed : trimmed[..maxLength];
    }

    private void ShowMainForm()
    {
        if (_isExiting || _mainForm.IsDisposed)
        {
            return;
        }

        _mainForm.ShowAndActivate();
    }

    private void ExitApplication()
    {
        if (_isExiting)
        {
            return;
        }

        _isExiting = true;
        try
        {
            _cts.Cancel();
        }
        catch
        {
            // Ignore cancellation errors.
        }

        var waitHandle = Interlocked.Exchange(ref _showMainWaitHandle, null);
        waitHandle?.Unregister(null);

        _schedulerTimer.Stop();
        _resumeTimer.Stop();
        _exitTimer.Stop();

        if (_settingsForm is not null && !_settingsForm.IsDisposed)
        {
            _settingsForm.Close();
        }

        if (!_mainForm.IsDisposed)
        {
            _mainForm.AllowRealClose = true;
            _mainForm.Close();
        }

        if (!_popup.IsDisposed)
        {
            _popup.Hide();
            _popup.Close();
        }

        if (!_strip.IsDisposed)
        {
            _strip.Hide();
            _strip.Close();
        }

        _trayIcon.Dispose();

        ExitThread();
        Application.Exit();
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
            SystemEvents.PowerModeChanged -= OnPowerModeChanged;

            var waitHandle = Interlocked.Exchange(ref _showMainWaitHandle, null);
            waitHandle?.Unregister(null);
            _showMainEvent.Dispose();

            try { _cts.Cancel(); } catch { }
            _cts.Dispose();

            _schedulerTimer.Dispose();
            _resumeTimer.Dispose();
            _exitTimer.Dispose();

            _trayIcon.Dispose();

            if (!_mainForm.IsDisposed)
            {
                _mainForm.AllowRealClose = true;
                _mainForm.Dispose();
            }

            if (!_popup.IsDisposed)
            {
                _popup.Dispose();
            }

            if (!_strip.IsDisposed)
            {
                _strip.Dispose();
            }

            if (!_uiInvoker.IsDisposed)
            {
                _uiInvoker.Dispose();
            }

            _appIcon.Dispose();
        }

        if (_appIconHandle != IntPtr.Zero)
        {
            NativeMethods.DestroyIcon(_appIconHandle);
            _appIconHandle = IntPtr.Zero;
        }

        base.Dispose(disposing);
    }
}
