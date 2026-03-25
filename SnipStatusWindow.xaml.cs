using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Color = System.Windows.Media.Color;

namespace MultiSnip;

/// <summary>
/// A small, always-on-top floating status window that shows how many snips
/// remain in the paste queue. Positioned in the bottom-right corner of the
/// primary screen above the taskbar.
/// </summary>
public partial class SnipStatusWindow : Window
{
    private int _totalSnips;

    public SnipStatusWindow()
    {
        InitializeComponent();
        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        // Position bottom-right of the primary monitor work area (above taskbar)
        var workArea = SystemParameters.WorkArea;
        Left = workArea.Right - Width - 16;
        Top = workArea.Bottom - Height - 16;
    }

    /// <summary>
    /// Shows the window with the initial snip count.
    /// </summary>
    public void ShowWithCount(int total)
    {
        _totalSnips = total;
        StatusText.Text = $"{total} of {total} snip{(total != 1 ? "s" : "")} — paste with Ctrl+V";
        Show();
    }

    /// <summary>
    /// Updates the displayed snip count.
    /// </summary>
    public void UpdateStatus(int remaining)
    {
        if (remaining <= 0)
        {
            StatusText.Text = "All snips pasted ✓";
            StatusBorder.Background = new SolidColorBrush(Color.FromArgb(238, 15, 60, 30));
            StatusBorder.BorderBrush = new SolidColorBrush(Color.FromArgb(180, 0, 200, 80));
        }
        else
        {
            StatusText.Text = $"{remaining} of {_totalSnips} remaining — Ctrl+V";
            StatusBorder.Background = new SolidColorBrush(Color.FromArgb(238, 26, 26, 46));
            StatusBorder.BorderBrush = new SolidColorBrush(Color.FromArgb(102, 0, 200, 255));
        }

        // Brief opacity pulse to draw attention
        PulseAnimation();
    }

    /// <summary>
    /// Shows the "done" state and auto-closes after 2 seconds.
    /// </summary>
    public void ShowDoneAndClose()
    {
        StatusText.Text = "All snips pasted ✓";
        StatusBorder.Background = new SolidColorBrush(Color.FromArgb(238, 15, 60, 30));
        StatusBorder.BorderBrush = new SolidColorBrush(Color.FromArgb(180, 0, 200, 80));

        // Fade out after 2 seconds
        var fadeOut = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(500))
        {
            BeginTime = TimeSpan.FromSeconds(2)
        };
        fadeOut.Completed += (_, _) => Close();
        BeginAnimation(OpacityProperty, fadeOut);
    }

    private void PulseAnimation()
    {
        var pulse = new DoubleAnimation(0.6, 1.0, TimeSpan.FromMilliseconds(200));
        BeginAnimation(OpacityProperty, pulse);
    }
}
