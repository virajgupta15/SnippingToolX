using System.Drawing;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Ink;
using Cursors = System.Windows.Input.Cursors;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using RadioButton = System.Windows.Controls.RadioButton;

namespace MultiSnip;

/// <summary>
/// Full-screen overlay window that displays a frozen, dimmed screenshot and
/// allows the user to draw multiple selection rectangles. Includes Pen,
/// Highlighter, Blur, and Eraser markup tools alongside a color palette.
/// </summary>
public partial class OverlayWindow : Window
{
    private readonly Bitmap _screenshot;
    private readonly System.Drawing.Rectangle _virtualBounds;
    private readonly List<Rect> _selections = new();

    // Drag state
    private bool _isDraggingRegion;
    private System.Windows.Point _dragStart;
    private System.Windows.Shapes.Rectangle? _currentRect;
    private System.Windows.Shapes.Rectangle? _currentCutout;

    public event Action<List<Bitmap>>? SelectionsConfirmed;

    public OverlayWindow(Bitmap screenshot, System.Drawing.Rectangle virtualBounds)
    {
        _screenshot = screenshot;
        _virtualBounds = virtualBounds;

        InitializeComponent();

        Left = virtualBounds.Left;
        Top = virtualBounds.Top;
        Width = virtualBounds.Width;
        Height = virtualBounds.Height;

        Loaded += OnLoaded;
        MouseLeftButtonDown += OnMouseLeftButtonDown;
        MouseMove += OnMouseMove;
        MouseLeftButtonUp += OnMouseLeftButtonUp;
        KeyDown += OnKeyDown;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        var bitmapSource = ConvertBitmapToBitmapSource(_screenshot);
        
        ScreenshotImage.Source = bitmapSource;
        ScreenshotImage.Width = _virtualBounds.Width;
        ScreenshotImage.Height = _virtualBounds.Height;
        Canvas.SetLeft(ScreenshotImage, 0);
        Canvas.SetTop(ScreenshotImage, 0);

        BlurredScreenshotImage.Source = bitmapSource;
        BlurredScreenshotImage.Width = _virtualBounds.Width;
        BlurredScreenshotImage.Height = _virtualBounds.Height;
        Canvas.SetLeft(BlurredScreenshotImage, 0);
        Canvas.SetTop(BlurredScreenshotImage, 0);

        DimOverlay.Width = _virtualBounds.Width;
        DimOverlay.Height = _virtualBounds.Height;
        
        BlurCanvas.Width = _virtualBounds.Width;
        BlurCanvas.Height = _virtualBounds.Height;
        
        MarkupCanvas.Width = _virtualBounds.Width;
        MarkupCanvas.Height = _virtualBounds.Height;

        OverlayCanvas.Width = _virtualBounds.Width;
        OverlayCanvas.Height = _virtualBounds.Height;

        Focus();
        Keyboard.Focus(this);
    }

    // ─── Toolbar & Color Handlers ───────────────────────────────────────

    private void OnToolChanged(object sender, RoutedEventArgs e)
    {
        if (MarkupCanvas == null || BlurCanvas == null || ColorPalettePanel == null) return;

        // Reset hit test visibilities
        MarkupCanvas.IsHitTestVisible = false;
        BlurCanvas.IsHitTestVisible = false;
        ColorPalettePanel.Visibility = Visibility.Collapsed;

        if (ToolRectBtn.IsChecked == true)
        {
            MarkupCanvas.EditingMode = InkCanvasEditingMode.None;
            BlurCanvas.EditingMode = InkCanvasEditingMode.None;
            Cursor = Cursors.Cross;
        }
        else if (ToolPenBtn.IsChecked == true)
        {
            MarkupCanvas.IsHitTestVisible = true;
            MarkupCanvas.EditingMode = InkCanvasEditingMode.Ink;
            MarkupCanvas.UseCustomCursor = true;
            MarkupCanvas.Cursor = Cursors.Pen;
            ColorPalettePanel.Visibility = Visibility.Visible;
            UpdateDrawingAttributes(isHighlighter: false);
        }
        else if (ToolHighlightBtn.IsChecked == true)
        {
            MarkupCanvas.IsHitTestVisible = true;
            MarkupCanvas.EditingMode = InkCanvasEditingMode.Ink;
            MarkupCanvas.UseCustomCursor = true;
            MarkupCanvas.Cursor = Cursors.Pen;
            ColorPalettePanel.Visibility = Visibility.Visible;
            UpdateDrawingAttributes(isHighlighter: true);
        }
        else if (ToolBlurBtn.IsChecked == true)
        {
            BlurCanvas.IsHitTestVisible = true;
            BlurCanvas.EditingMode = InkCanvasEditingMode.Ink;
            BlurCanvas.DefaultDrawingAttributes = new DrawingAttributes
            {
                Color = System.Windows.Media.Colors.Black, // Mask color doesn't matter visually, just opacity
                Width = 30,
                Height = 30,
                FitToCurve = true,
                StylusTip = StylusTip.Ellipse
            };
            BlurCanvas.UseCustomCursor = true;
            BlurCanvas.Cursor = Cursors.Pen;
        }
        else if (ToolEraserBtn.IsChecked == true)
        {
            MarkupCanvas.IsHitTestVisible = true;
            MarkupCanvas.EditingMode = InkCanvasEditingMode.EraseByStroke;
            MarkupCanvas.UseCustomCursor = true;
            MarkupCanvas.Cursor = Cursors.Cross;
            
            // Note: We also manually hit-test BlurCanvas in MouseMove to erase blur strokes
        }
    }

    private void OnColorChanged(object sender, RoutedEventArgs e)
    {
        if (MarkupCanvas == null) return;
        UpdateDrawingAttributes(isHighlighter: ToolHighlightBtn.IsChecked == true);
    }

    private void UpdateDrawingAttributes(bool isHighlighter)
    {
        // Find the checked color radio button
        var checkedBtn = ColorPalettePanel.Children.OfType<RadioButton>().FirstOrDefault(r => r.IsChecked == true);
        if (checkedBtn?.Tag is not string hexColor) return;

        var color = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(hexColor);

        if (isHighlighter)
        {
            // Make semi-transparent and thicker
            MarkupCanvas.DefaultDrawingAttributes = new DrawingAttributes
            {
                Color = System.Windows.Media.Color.FromArgb(128, color.R, color.G, color.B),
                Width = 24,
                Height = 24,
                IsHighlighter = true,
                StylusTip = StylusTip.Rectangle
            };
        }
        else
        {
            // Solid pen
            MarkupCanvas.DefaultDrawingAttributes = new DrawingAttributes
            {
                Color = color,
                Width = 4,
                Height = 4,
                FitToCurve = true,
                StylusTip = StylusTip.Ellipse
            };
        }
    }

    // ─── Mouse Handlers ─────────────────────────────────────────────────

    private void OnMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        // 1. Eraser Tool: Manually erase BlurCanvas strokes (MarkupCanvas erases itself natively)
        if (ToolEraserBtn.IsChecked == true)
        {
            EraseBlurStrokes(e.GetPosition(BlurCanvas));
            // Let the event continue to MarkupCanvas natively
        }

        // 2. Stop processing if any InkCanvas is active (Pen/Highlighter/Blur/Eraser)
        if (MarkupCanvas.IsHitTestVisible || BlurCanvas.IsHitTestVisible) return;

        // 3. Prevent dragging from toolbar
        if (e.OriginalSource is DependencyObject src && GetParent<StackPanel>(src) == ToolbarPanel)
            return;

        // 4. Start Selection Region Grid Drawing
        _isDraggingRegion = true;
        _dragStart = e.GetPosition(OverlayCanvas);

        _currentCutout = new System.Windows.Shapes.Rectangle
        {
            Fill = new ImageBrush
            {
                ImageSource = ScreenshotImage.Source,
                ViewboxUnits = BrushMappingMode.Absolute,
                Viewbox = new Rect(0, 0, _virtualBounds.Width, _virtualBounds.Height),
                Viewport = new Rect(0, 0, _virtualBounds.Width, _virtualBounds.Height),
                ViewportUnits = BrushMappingMode.Absolute,
                Stretch = Stretch.None,
                AlignmentX = AlignmentX.Left,
                AlignmentY = AlignmentY.Top,
                Transform = new TranslateTransform()
            },
            IsHitTestVisible = false
        };
        CutoutCanvas.Children.Add(_currentCutout);

        _currentRect = new System.Windows.Shapes.Rectangle
        {
            Stroke = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0, 200, 255)),
            StrokeThickness = 1.5,
            Fill = System.Windows.Media.Brushes.Transparent,
            IsHitTestVisible = false
        };
        CutoutCanvas.Children.Add(_currentRect);

        CaptureMouse();
    }

    private void OnMouseMove(object sender, MouseEventArgs e)
    {
        // Eraser Tool manual track for Blur strokes
        if (ToolEraserBtn.IsChecked == true && e.LeftButton == MouseButtonState.Pressed)
        {
            EraseBlurStrokes(e.GetPosition(BlurCanvas));
        }

        if (!_isDraggingRegion || _currentRect == null || _currentCutout == null) return;

        var pos = e.GetPosition(OverlayCanvas);
        var rect = MakeRect(_dragStart, pos);

        Canvas.SetLeft(_currentRect, rect.X);
        Canvas.SetTop(_currentRect, rect.Y);
        _currentRect.Width = rect.Width;
        _currentRect.Height = rect.Height;

        Canvas.SetLeft(_currentCutout, rect.X);
        Canvas.SetTop(_currentCutout, rect.Y);
        _currentCutout.Width = rect.Width;
        _currentCutout.Height = rect.Height;

        if (_currentCutout.Fill is ImageBrush brush)
        {
            brush.Transform = new TranslateTransform(-rect.X, -rect.Y);
        }
    }

    private void OnMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isDraggingRegion) return;
        _isDraggingRegion = false;
        ReleaseMouseCapture();

        var pos = e.GetPosition(OverlayCanvas);
        var rect = MakeRect(_dragStart, pos);

        if (rect.Width > 5 && rect.Height > 5)
        {
            _selections.Add(rect);
            _currentRect = null;
            _currentCutout = null;
        }
        else
        {
            if (_currentCutout != null) CutoutCanvas.Children.Remove(_currentCutout);
            if (_currentRect != null) CutoutCanvas.Children.Remove(_currentRect);
            _currentRect = null;
            _currentCutout = null;
        }
    }

    private void EraseBlurStrokes(System.Windows.Point pos)
    {
        if (BlurCanvas.Strokes.Count == 0) return;
        var hitStrokes = BlurCanvas.Strokes.HitTest(pos, 10);
        foreach (var stroke in hitStrokes)
        {
            BlurCanvas.Strokes.Remove(stroke);
        }
    }

    // ─── Keyboard Handlers & Compositing ────────────────────────────────

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Enter:
                if (_selections.Count > 0)
                {
                    var compositedSnips = GenerateCompositeSnips();
                    SelectionsConfirmed?.Invoke(compositedSnips);
                }
                Close();
                break;

            case Key.Escape:
                _selections.Clear();
                Close();
                break;
        }
    }

    /// <summary>
    /// Renders the completely composited Screen + Blur + Ink from the visual tree.
    /// </summary>
    private List<Bitmap> GenerateCompositeSnips()
    {
        var snips = new List<Bitmap>();

        // 1. Hide UI elements we don't want in the final crop
        DimOverlay.Visibility = Visibility.Hidden;
        ToolbarPanel.Visibility = Visibility.Hidden;
        CutoutCanvas.Visibility = Visibility.Hidden; // Hides selection borders and cutout images

        // Force a synchronous layout pass so the hidden elements disappear
        OverlayCanvas.UpdateLayout();

        // 2. Extract each requested rectangle
        foreach (var region in _selections)
        {
            var visual = new DrawingVisual();
            using (var context = visual.RenderOpen())
            {
                var croppedRect = new Rect(0, 0, region.Width, region.Height);

                var visualBrush = new VisualBrush(OverlayCanvas)
                {
                    Viewbox = region,
                    ViewboxUnits = BrushMappingMode.Absolute,
                    Viewport = croppedRect,
                    ViewportUnits = BrushMappingMode.Absolute,
                    Stretch = Stretch.None
                };
                context.DrawRectangle(visualBrush, null, croppedRect);
            }

            var rtb = new RenderTargetBitmap(
                (int)Math.Round(region.Width),
                (int)Math.Round(region.Height),
                96, 96, PixelFormats.Pbgra32);
            rtb.Render(visual);

            snips.Add(ConvertBitmapSourceToBitmap(rtb));
        }

        return snips;
    }

    // ─── Utility Helpers ────────────────────────────────────────────────

    private static Rect MakeRect(System.Windows.Point a, System.Windows.Point b)
    {
        double x = Math.Min(a.X, b.X);
        double y = Math.Min(a.Y, b.Y);
        double w = Math.Abs(a.X - b.X);
        double h = Math.Abs(a.Y - b.Y);
        return new Rect(x, y, w, h);
    }

    private static BitmapSource ConvertBitmapToBitmapSource(Bitmap bitmap)
    {
        using var ms = new MemoryStream();
        bitmap.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
        ms.Position = 0;

        var bitmapImage = new BitmapImage();
        bitmapImage.BeginInit();
        bitmapImage.CacheOption = BitmapCacheOption.OnLoad;
        bitmapImage.StreamSource = ms;
        bitmapImage.EndInit();
        bitmapImage.Freeze();
        return bitmapImage;
    }

    private static Bitmap ConvertBitmapSourceToBitmap(BitmapSource source)
    {
        using var ms = new MemoryStream();
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(source));
        encoder.Save(ms);
        ms.Position = 0;
        return new Bitmap(ms);
    }

    private static T? GetParent<T>(DependencyObject child) where T : DependencyObject
    {
        var parentObject = VisualTreeHelper.GetParent(child);
        if (parentObject == null) return null;
        if (parentObject is T parent) return parent;
        return GetParent<T>(parentObject);
    }
}
