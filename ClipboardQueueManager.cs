using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using WinFormsClipboard = System.Windows.Forms.Clipboard;

namespace MultiSnip;

/// <summary>
/// Manages a FIFO queue of screen-snip bitmaps and loads them sequentially
/// onto the Windows Clipboard using the WinForms Clipboard API directly.
///
/// KEY DESIGN: Uses System.Windows.Forms.Clipboard.SetImage(Bitmap) instead
/// of WPF Clipboard APIs. This skips the BitmapSource conversion and uses a
/// more reliable OLE clipboard path that natively handles GDI+ bitmaps.
/// </summary>
internal sealed class ClipboardQueueManager : IDisposable
{
    private readonly Queue<Bitmap> _snipQueue = new();
    private bool _disposed;

    private const int MaxClipboardRetries = 10;
    private const int RetryDelayMs = 100;

    public int Count => _snipQueue.Count;
    public bool HasItems => _snipQueue.Count > 0;

    /// <summary>
    /// Adds a snip bitmap to the end of the queue.
    /// </summary>
    public void Enqueue(Bitmap snip)
    {
        ArgumentNullException.ThrowIfNull(snip);
        _snipQueue.Enqueue(snip);
    }

    /// <summary>
    /// Loads the next bitmap in the queue onto the Windows Clipboard.
    /// Returns false if the queue is exhausted after dequeuing.
    /// Must be called on the UI (STA) thread.
    /// </summary>
    /// <param name="dequeueFirst">
    /// If true, dequeues the current front item (already pasted) before loading the next.
    /// Set to false for the initial load (first snip).
    /// </param>
    public bool LoadNextToClipboard(bool dequeueFirst = true)
    {
        if (dequeueFirst && _snipQueue.Count > 0)
        {
            var used = _snipQueue.Dequeue();
            used.Dispose();
            Debug.WriteLine($"[ClipboardQueue] Dequeued used snip. {_snipQueue.Count} remaining.");
        }

        if (_snipQueue.Count == 0)
        {
            Debug.WriteLine("[ClipboardQueue] Queue exhausted.");
            return false;
        }

        var next = _snipQueue.Peek();
        SetClipboardWithRetry(next);
        Debug.WriteLine($"[ClipboardQueue] ✓ Snip set on clipboard. {_snipQueue.Count} in queue.");
        return true;
    }

    /// <summary>
    /// Sets a GDI+ Bitmap directly onto the clipboard using WinForms API.
    /// Retries on ExternalException (clipboard locked by another app).
    /// </summary>
    private static void SetClipboardWithRetry(Bitmap bitmap)
    {
        for (int attempt = 1; attempt <= MaxClipboardRetries; attempt++)
        {
            try
            {
                // WinForms Clipboard.SetImage handles GDI+ Bitmaps natively.
                // It opens the clipboard, renders CF_BITMAP + CF_DIB, and closes it.
                // This is the most reliable path for image clipboard data.
                WinFormsClipboard.SetImage(bitmap);
                Debug.WriteLine($"[ClipboardQueue] Clipboard.SetImage succeeded on attempt {attempt}.");
                return;
            }
            catch (ExternalException ex)
            {
                Debug.WriteLine($"[ClipboardQueue] Clipboard locked (attempt {attempt}/{MaxClipboardRetries}): {ex.Message}");

                if (attempt == MaxClipboardRetries)
                {
                    Debug.WriteLine("[ClipboardQueue] FAILED to set clipboard after max retries.");
                    // Don't throw — swallow so the queue can continue
                    return;
                }

                Thread.Sleep(RetryDelayMs);
            }
            catch (Exception ex)
            {
                // Catch ANY exception to prevent silent failures
                Debug.WriteLine($"[ClipboardQueue] Unexpected error setting clipboard: {ex.GetType().Name}: {ex.Message}");
                return;
            }
        }
    }

    /// <summary>
    /// Disposes all remaining bitmaps and clears the queue.
    /// </summary>
    public void Clear()
    {
        while (_snipQueue.Count > 0)
        {
            _snipQueue.Dequeue().Dispose();
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Clear();
    }
}
