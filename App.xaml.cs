using System.Diagnostics;
using System.Drawing;
using System.Windows;
using System.Windows.Threading;
using WinForms = System.Windows.Forms;
using Application = System.Windows.Application;

namespace MultiSnip;

/// <summary>
/// Application entry point. Manages the system tray icon, global hotkey,
/// and orchestrates the snipping session ↔ clipboard queue lifecycle.
///
/// KEY ARCHITECTURE: The keyboard hook callback only sets a volatile flag.
/// A DispatcherTimer polls the flag every 50ms. This completely decouples
/// the hook callback from clipboard work, ensuring the hook never stalls.
/// </summary>
public partial class App : Application
{
    private WinForms.NotifyIcon? _trayIcon;
    private HotkeyManager? _hotkeyManager;
    private KeyboardHookManager? _keyboardHookManager;
    private ClipboardQueueManager? _clipboardQueueManager;

    private Bitmap? _currentScreenshot;
    private System.Drawing.Rectangle _virtualBounds;
    private bool _isSessionActive;

    // Flag-based Ctrl+V detection (set by hook, consumed by timer)
    private volatile bool _ctrlVDetected;
    private DispatcherTimer? _pasteMonitorTimer;
    private bool _isAdvancing;

    // Status overlay
    private SnipStatusWindow? _statusWindow;
    private int _totalSnips;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        InitializeTrayIcon();
        InitializeHotkeyManager();

        _keyboardHookManager = new KeyboardHookManager();
        // Hook callback sets _ctrlVDetected = true (no event dispatch)
        _keyboardHookManager.CtrlVDetectedFlag = () => _ctrlVDetected = true;

        _clipboardQueueManager = new ClipboardQueueManager();

        // Polling timer — checks the flag every 50ms
        _pasteMonitorTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(50)
        };
        _pasteMonitorTimer.Tick += OnPasteMonitorTick;

        Debug.WriteLine("[App] MultiSnip started. Waiting for Ctrl+Shift+X...");
    }

    // ─── System Tray ────────────────────────────────────────────────────

    private void InitializeTrayIcon()
    {
        var contextMenu = new WinForms.ContextMenuStrip();

        // Header item (disabled, just for display)
        var headerItem = new WinForms.ToolStripLabel("MultiSnip")
        {
            Font = new Font("Segoe UI", 9, System.Drawing.FontStyle.Bold),
            ForeColor = System.Drawing.Color.FromArgb(100, 180, 255)
        };
        contextMenu.Items.Add(headerItem);
        contextMenu.Items.Add(new WinForms.ToolStripSeparator());

        // Snip action
        var snipItem = new WinForms.ToolStripMenuItem("New Snip Session (Ctrl+Shift+X)");
        snipItem.Click += (_, _) => StartSnippingSession();
        contextMenu.Items.Add(snipItem);

        contextMenu.Items.Add(new WinForms.ToolStripSeparator());

        // Exit action
        var exitItem = new WinForms.ToolStripMenuItem("Exit");
        exitItem.Click += (_, _) => Shutdown();
        contextMenu.Items.Add(exitItem);

        _trayIcon = new WinForms.NotifyIcon
        {
            Icon = LoadTrayIcon(),
            Text = "MultiSnip — Ctrl+Shift+X to snip",
            Visible = true,
            ContextMenuStrip = contextMenu
        };

        _trayIcon.DoubleClick += (_, _) => StartSnippingSession();
    }

    private static System.Drawing.Icon LoadTrayIcon()
    {
        try
        {
            // Try to load the embedded resource icon
            var uri = new Uri("pack://application:,,,/tray.ico", UriKind.Absolute);
            var stream = GetResourceStream(uri)?.Stream;
            if (stream is not null)
            {
                return new System.Drawing.Icon(stream);
            }
        }
        catch
        {
            Debug.WriteLine("[App] Could not load tray.ico resource, using default.");
        }

        // Fallback: use the application's own icon or SystemIcons
        return SystemIcons.Application;
    }

    // ─── Hotkey ─────────────────────────────────────────────────────────

    private void InitializeHotkeyManager()
    {
        _hotkeyManager = new HotkeyManager();
        _hotkeyManager.HotkeyPressed += OnHotkeyPressed;
        _hotkeyManager.Register();
    }

    private void OnHotkeyPressed()
    {
        Dispatcher.BeginInvoke(StartSnippingSession);
    }

    // ─── Snipping Session ───────────────────────────────────────────────

    private void StartSnippingSession()
    {
        if (_isSessionActive) return;
        _isSessionActive = true;

        try
        {
            // Capture the full virtual desktop
            _virtualBounds = ScreenCaptureService.GetVirtualScreenBounds();
            _currentScreenshot = ScreenCaptureService.CaptureAllScreens();

            // Display the overlay
            var overlay = new OverlayWindow(_currentScreenshot, _virtualBounds);
            overlay.SelectionsConfirmed += OnSelectionsConfirmed;
            overlay.Closed += (_, _) =>
            {
                _isSessionActive = false;
            };
            overlay.Show();
            overlay.Activate();
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[App] Error starting snipping session: {ex.Message}");
            _isSessionActive = false;
            _currentScreenshot?.Dispose();
            _currentScreenshot = null;
        }
    }

    private void OnSelectionsConfirmed(List<Bitmap> compositedSnips)
    {
        if (_currentScreenshot == null || compositedSnips.Count == 0) return;

        Debug.WriteLine($"[App] {compositedSnips.Count} selection(s) confirmed. Building queue...");

        // Clear any previous queue
        _clipboardQueueManager!.Clear();

        // Enqueue the fully composited snips generated by the overlay
        foreach (var snip in compositedSnips)
        {
            _clipboardQueueManager.Enqueue(snip);
        }

        // Dispose the full screenshot — we've extracted what we need
        _currentScreenshot.Dispose();
        _currentScreenshot = null;

        // Load the first snip onto the clipboard
        _clipboardQueueManager.LoadNextToClipboard(dequeueFirst: false);

        // Install the keyboard hook + start the polling timer
        _ctrlVDetected = false;
        _keyboardHookManager!.Install();
        _pasteMonitorTimer!.Start();

        Debug.WriteLine("[App] Queue active. Hook installed. Paste monitor started.");

        // Show the floating status overlay
        _totalSnips = compositedSnips.Count;
        _statusWindow?.Close();
        _statusWindow = new SnipStatusWindow();
        _statusWindow.ShowWithCount(_totalSnips);
    }

    // ─── Paste Monitor (polling timer) ──────────────────────────────────

    private void OnPasteMonitorTick(object? sender, EventArgs e)
    {
        // Check if the hook set the Ctrl+V flag
        if (!_ctrlVDetected || _isAdvancing) return;

        // Consume the flag
        _ctrlVDetected = false;
        _isAdvancing = true;

        Debug.WriteLine("[App] Ctrl+V detected by hook. Scheduling clipboard advance...");

        // Stop the timer briefly, wait 200ms, then advance
        _pasteMonitorTimer!.Stop();

        var delayTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(200)
        };
        delayTimer.Tick += (_, _) =>
        {
            delayTimer.Stop();
            AdvanceClipboardQueue();
            _isAdvancing = false;

            // Restart the paste monitor if the queue still has items
            if (_clipboardQueueManager!.HasItems)
            {
                _pasteMonitorTimer!.Start();
            }
        };
        delayTimer.Start();
    }

    private void AdvanceClipboardQueue()
    {
        if (_clipboardQueueManager == null) return;

        try
        {
            bool hasMore = _clipboardQueueManager.LoadNextToClipboard(dequeueFirst: true);

            if (!hasMore)
            {
                // Queue exhausted — unhook and stop monitoring
                _keyboardHookManager!.Uninstall();
                _pasteMonitorTimer!.Stop();

                // Show done and auto-close
                _statusWindow?.ShowDoneAndClose();
                _statusWindow = null;

                Debug.WriteLine("[App] All snips pasted. Hook removed.");
            }
            else
            {
                // Update the floating counter
                _statusWindow?.UpdateStatus(_clipboardQueueManager.Count);

                Debug.WriteLine($"[App] ✓ Next snip loaded. {_clipboardQueueManager.Count} remaining.");
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[App] ERROR advancing queue: {ex.GetType().Name}: {ex.Message}");
        }
    }

    // ─── Shutdown ───────────────────────────────────────────────────────

    protected override void OnExit(ExitEventArgs e)
    {
        _pasteMonitorTimer?.Stop();
        _statusWindow?.Close();
        _hotkeyManager?.Dispose();
        _keyboardHookManager?.Dispose();
        _clipboardQueueManager?.Dispose();
        _currentScreenshot?.Dispose();

        if (_trayIcon is not null)
        {
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
        }

        base.OnExit(e);
    }
}
