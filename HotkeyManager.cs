using System.Diagnostics;
using System.Windows.Interop;

namespace MultiSnip;

/// <summary>
/// Manages global hotkey registration using Win32 RegisterHotKey.
/// Uses a hidden WPF message-only window to receive WM_HOTKEY messages.
/// </summary>
internal sealed class HotkeyManager : IDisposable
{
    private const int HOTKEY_ID = 9001;
    private const uint VK_X = 0x58;

    private HwndSource? _hwndSource;
    private bool _disposed;

    /// <summary>
    /// Fires when the registered hotkey (Ctrl+Shift+X) is pressed.
    /// </summary>
    public event Action? HotkeyPressed;

    /// <summary>
    /// Registers the global hotkey. Must be called from the UI thread.
    /// </summary>
    public void Register()
    {
        // Create a hidden message-only window to receive WM_HOTKEY
        var parameters = new HwndSourceParameters("MultiSnipHotkeyWindow")
        {
            Width = 0,
            Height = 0,
            WindowStyle = 0 // invisible
        };

        _hwndSource = new HwndSource(parameters);
        _hwndSource.AddHook(WndProc);

        bool success = NativeMethods.RegisterHotKey(
            _hwndSource.Handle,
            HOTKEY_ID,
            NativeMethods.MOD_CONTROL | NativeMethods.MOD_SHIFT | NativeMethods.MOD_NOREPEAT,
            VK_X);

        if (!success)
        {
            int error = System.Runtime.InteropServices.Marshal.GetLastWin32Error();
            Debug.WriteLine($"[HotkeyManager] RegisterHotKey failed. Error code: {error}");
        }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == NativeMethods.WM_HOTKEY && wParam.ToInt32() == HOTKEY_ID)
        {
            handled = true;
            HotkeyPressed?.Invoke();
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        if (_hwndSource is not null)
        {
            NativeMethods.UnregisterHotKey(_hwndSource.Handle, HOTKEY_ID);
            _hwndSource.RemoveHook(WndProc);
            _hwndSource.Dispose();
            _hwndSource = null;
        }
    }
}
