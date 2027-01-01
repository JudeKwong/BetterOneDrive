using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace BetterOneDrive.Desktop.Services;

/// <summary>Full-screen overlay showing the captured screen so the user can drag a region to keep.</summary>
internal sealed class ScreenshotOverlayWindow : Window
{
    private readonly Border _selection;
    private Point _start;
    private bool _dragging;

    public ScreenshotOverlayWindow(string screenshotPath)
    {
        SystemDecorations = SystemDecorations.None;
        WindowState = WindowState.FullScreen;
        Topmost = true;
        ShowInTaskbar = false;
        CanResize = false;
        Background = Brushes.Black;
        Cursor = new Cursor(StandardCursorType.Cross);

        var bitmap = new Bitmap(screenshotPath);
        var image = new Image { Source = bitmap, Stretch = Stretch.Fill };
        _selection = new Border
        {
            BorderBrush = Brushes.White,
            BorderThickness = new Thickness(2),
            Background = new SolidColorBrush(Color.FromArgb(36, 255, 255, 255)),
            IsVisible = false,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top
        };
        // The huge spread dims everything outside the selection by covering the whole screen with the shadow.
        _selection.BoxShadow = new BoxShadows(new BoxShadow { Blur = 0, Spread = 6000, Color = Color.FromArgb(120, 0, 0, 0), OffsetX = 0, OffsetY = 0, IsInset = false });
        var canvas = new Canvas { Background = Brushes.Transparent };
        canvas.Children.Add(_selection);
        var grid = new Grid();
        grid.Children.Add(image);
        grid.Children.Add(canvas);
        var hint = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(190, 20, 24, 34)),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(14, 8),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 22, 0, 0),
            IsHitTestVisible = false,
            Child = new TextBlock { Text = "拖动鼠标选择截图区域 · Esc 取消", FontSize = 13, Foreground = Brushes.White }
        };
        grid.Children.Add(hint);
        Content = grid;

        PointerPressed += OnPointerPressed;
        PointerMoved += OnPointerMoved;
        PointerReleased += OnPointerReleased;
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                Selection = null;
                Close();
            }
        };
        Opened += (_, _) => Focus();
    }

    public Rect? Selection { get; private set; }

    public double SelectionScale { get; private set; } = 1;

    public void Cancel()
    {
        Selection = null;
        Close();
    }

    private void OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        _start = e.GetPosition(this);
        _dragging = true;
        _selection.IsVisible = true;
        Canvas.SetLeft(_selection, _start.X);
        Canvas.SetTop(_selection, _start.Y);
        _selection.Width = 0;
        _selection.Height = 0;
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    private void OnPointerMoved(object? sender, PointerEventArgs e)
    {
        if (!_dragging)
        {
            return;
        }

        var current = e.GetPosition(this);
        var x = Math.Min(_start.X, current.X);
        var y = Math.Min(_start.Y, current.Y);
        var width = Math.Abs(current.X - _start.X);
        var height = Math.Abs(current.Y - _start.Y);
        Canvas.SetLeft(_selection, x);
        Canvas.SetTop(_selection, y);
        _selection.Width = width;
        _selection.Height = height;
        e.Handled = true;
    }

    private void OnPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (!_dragging)
        {
            return;
        }

        _dragging = false;
        e.Pointer.Capture(null);
        var rect = new Rect(Canvas.GetLeft(_selection), Canvas.GetTop(_selection), _selection.Width, _selection.Height);
        rect = rect.Intersect(new Rect(Bounds.Size));
        if (rect.Width < 6 || rect.Height < 6)
        {
            _selection.IsVisible = false;
            return;
        }

        Selection = rect;
        SelectionScale = RenderScaling;
        Close();
        e.Handled = true;
    }
}
