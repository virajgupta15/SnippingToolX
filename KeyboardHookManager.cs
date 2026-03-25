using System.Diagnostics;

namespace MultiSnip;

/// <summary>
/// Installs and manages a WH_KEYBOARD_LL low-level keyboard hook to detect
/// Ctrl+V globally. The hook is only active while the clipboard queue has items.
///
/// ARCHITECTURE: The hook callback does ZERO work beyond setting a flag via
/// the CtrlVDetectedFlag action. A polling timer in App.xaml.cs checks the flag.
/// This ensures the callback returns in microseconds, preventing Windows from
/// silently removing the hook due to timeout (~300ms LowLevelHooksTimeout).
/// </summary>
internal sealed class KeyboardHookManager : IDisposable
{
    private IntPtr _hookId = IntPtr.Zero;
    private bool _isActive;
    private bool _disposed;

    // Must be stored as a field to prevent GC from collecting the delegate
    // while the hook is installed.
    private readonly NativeMethods.LowLevelKeyboardProc _hookCallback;

    /// <summary>
    /// Set by the owner (App.xaml.cs). The hook callback invokes this
    /// action to set a volatile flag. This is the ONLY work done in
    /// the callback — no events, no Dispatcher, no allocations.
    /// </summary>
    public Action? CtrlVDetectedFlag { get; set; }

    public KeyboardHookManager()
    {
        _hookCallback = HookCallback;
    }

    /// <summary>
    /// Installs the low-level keyboard hook. Must be called from the UI thread.
    /// </summary>
    public void Install()
    {
        if (_hookId != IntPtr.Zero) return;

        // CRITICAL: For WH_KEYBOARD_LL in .NET, we must use LoadLibrary("user32.dll")
        // as the module handle. When running via `dotnet run`, the main process is
        // dotnet.exe, and GetModuleHandle(MainModule.ModuleName) returns its handle,
        // which does NOT contain our hook callback. Using user32.dll's handle is the
        // standard workaround — Windows only needs a valid module handle for LL hooks.
        IntPtr hModule = NativeMethods.LoadLibrary("user32.dll");

        _hookId = NativeMethods.SetWindowsHookEx(
            NativeMethods.WH_KEYBOARD_LL,
            _hookCallback,
            hModule,
            0);

        if (_hookId == IntPtr.Zero)
        {
            int error = System.Runtime.InteropServices.Marshal.GetLastWin32Error();
            Debug.WriteLine($"[KeyboardHookManager] SetWindowsHookEx FAILED. Win32 error: {error}");
        }
        else
        {
            _isActive = true;
            Debug.WriteLine($"[KeyboardHookManager] Hook installed successfully. Handle: {_hookId}");
        }
    }

    /// <summary>
    /// Removes the low-level keyboard hook.
    /// </summary>
    public void Uninstall()
    {
        _isActive = false;

        if (_hookId != IntPtr.Zero)
        {
            NativeMethods.UnhookWindowsHookEx(_hookId);
            _hookId = IntPtr.Zero;
            Debug.WriteLine("[KeyboardHookManager] Hook uninstalled.");
        }
    }

    /// <summary>
    /// The low-level keyboard hook callback.
    /// CRITICAL: Returns as fast as possible. Only sets a flag — no
    /// Dispatcher calls, no event invocations, no allocations.
    /// </summary>
    private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && _isActive)
        {
            int msg = wParam.ToInt32();
            if (msg == NativeMethods.WM_KEYDOWN || msg == NativeMethods.WM_SYSKEYDOWN)
            {
                int vkCode = System.Runtime.InteropServices.Marshal.ReadInt32(lParam);

                if (vkCode == NativeMethods.VK_V)
                {
                    short ctrlState = NativeMethods.GetAsyncKeyState(NativeMethods.VK_CONTROL);
                    if ((ctrlState & 0x8000) != 0)
                    {
                        // Just set the flag — nothing else
                        CtrlVDetectedFlag?.Invoke();
                    }
                }
            }
        }

        return NativeMethods.CallNextHookEx(_hookId, nCode, wParam, lParam);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Uninstall();
    }
}
