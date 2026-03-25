using System.Drawing;
using System.Drawing.Imaging;
using WinFormsScreen = System.Windows.Forms.Screen;

namespace MultiSnip;

/// <summary>
/// Captures a screenshot of the entire virtual desktop (all monitors)
/// using GDI BitBlt. Returns a single System.Drawing.Bitmap.
/// </summary>
internal static class ScreenCaptureService
{
    /// <summary>
    /// Captures all connected monitors into a single bitmap.
    /// The bitmap's origin is at the top-left of the virtual screen
    /// (which may be negative for monitors to the left/above the primary).
    /// </summary>
    public static Bitmap CaptureAllScreens()
    {
        // SystemInformation gives the virtual screen bounds across all monitors
        var virtualBounds = System.Windows.Forms.SystemInformation.VirtualScreen;

        var bitmap = new Bitmap(virtualBounds.Width, virtualBounds.Height, PixelFormat.Format32bppArgb);

        using var graphics = Graphics.FromImage(bitmap);
        graphics.CopyFromScreen(
            virtualBounds.Left,
            virtualBounds.Top,
            0, 0,
            virtualBounds.Size,
            CopyPixelOperation.SourceCopy);

        return bitmap;
    }

    /// <summary>
    /// Returns the bounding rectangle of the entire virtual desktop.
    /// </summary>
    public static Rectangle GetVirtualScreenBounds()
    {
        return System.Windows.Forms.SystemInformation.VirtualScreen;
    }

    /// <summary>
    /// Crops a region from the full-desktop bitmap.
    /// The crop rect is in virtual-screen coordinates (matching the overlay window).
    /// </summary>
    public static Bitmap CropRegion(Bitmap fullScreenshot, Rectangle virtualScreenBounds, System.Windows.Rect selectionRect)
    {
        // Convert from WPF overlay coordinates to bitmap pixel coordinates.
        // The overlay window is positioned at virtualScreenBounds.Left, virtualScreenBounds.Top
        // but the bitmap starts at (0,0), so we offset.
        int x = (int)selectionRect.X;
        int y = (int)selectionRect.Y;
        int width = Math.Max(1, (int)selectionRect.Width);
        int height = Math.Max(1, (int)selectionRect.Height);

        // Clamp to bitmap bounds
        x = Math.Max(0, Math.Min(x, fullScreenshot.Width - 1));
        y = Math.Max(0, Math.Min(y, fullScreenshot.Height - 1));
        width = Math.Min(width, fullScreenshot.Width - x);
        height = Math.Min(height, fullScreenshot.Height - y);

        var cropRect = new Rectangle(x, y, width, height);
        return fullScreenshot.Clone(cropRect, fullScreenshot.PixelFormat);
    }
}
