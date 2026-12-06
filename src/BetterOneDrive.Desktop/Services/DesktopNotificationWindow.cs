using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace BetterOneDrive.Desktop.Services;

internal sealed class DesktopNotificationWindow : Window
{
    public DesktopNotificationWindow(string title, string message)
    {
        Width = 360;
        Height = 116;
        CanResize = false;
        ShowInTaskbar = false;
        Topmost = true;
        SystemDecorations = SystemDecorations.None;
        Background = new SolidColorBrush(Color.Parse("#18202B"));
        Content = new Border
        {
            BorderBrush = new SolidColorBrush(Color.Parse("#35506B")),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(16),
            Child = new StackPanel
            {
                Spacing = 6,
                Children =
                {
                    new TextBlock { Text = title, FontSize = 13, FontWeight = FontWeight.SemiBold, Foreground = Brushes.White },
                    new TextBlock { Text = message, FontSize = 11.5, Foreground = new SolidColorBrush(Color.Parse("#AFC2D9")), TextWrapping = TextWrapping.Wrap, MaxHeight = 46 }
                }
            }
        };

        var workArea = Screens.Primary?.WorkingArea ?? new PixelRect(0, 0, 1920, 1080);
        Position = new PixelPoint(workArea.Right - (int)Width - 24, workArea.Bottom - (int)Height - 24);
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        timer.Tick += (_, _) => { timer.Stop(); Close(); };
        Opened += (_, _) => timer.Start();
        Closed += (_, _) => timer.Stop();
    }
}