using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using OpenCvSharp;
using Point = System.Windows.Point;

namespace Undistortion.GUI;

public static class MatBitmap
{
    public static BitmapSource ToBitmapSource(Mat mat)
    {
        if (mat.Empty()) throw new ArgumentException("图像为空", nameof(mat));
        if (mat.Type() != MatType.CV_8UC1)
            throw new ArgumentException($"仅支持 CV_8UC1，实际 {mat.Type()}", nameof(mat));
        using Mat continuous = mat.Clone();
        var bytes = new byte[continuous.Width * continuous.Height];
        Marshal.Copy(continuous.Data, bytes, 0, bytes.Length);
        BitmapSource bmp = BitmapSource.Create(
            continuous.Width, continuous.Height, 96, 96,
            PixelFormats.Gray8, null, bytes, continuous.Width);
        bmp.Freeze();
        return bmp;
    }
}

/// <summary>左侧图像区：原图/结果切换、适应窗口、1:1、缩放与平移。</summary>
public sealed class ImageViewer : UserControl
{
    private readonly Image _image = new()
    {
        Stretch = Stretch.Uniform,
        RenderTransformOrigin = new Point(0.5, 0.5),
    };
    private readonly ScaleTransform _scale = new(1, 1);
    private readonly TranslateTransform _translate = new(0, 0);
    private readonly Button _originalButton = new() { Content = "原图", Margin = new Thickness(0, 0, 6, 0), IsEnabled = false };
    private readonly Button _resultButton = new() { Content = "结果", Margin = new Thickness(0, 0, 6, 0), IsEnabled = false };
    private readonly Grid _viewport = new() { ClipToBounds = true, Background = new SolidColorBrush(Color.FromRgb(18, 28, 43)) };
    private BitmapSource? _original;
    private BitmapSource? _result;
    private Point _last;
    private bool _dragging;

    public ImageViewer()
    {
        var toolbar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 6, 8, 6) };
        toolbar.Children.Add(_originalButton);
        toolbar.Children.Add(_resultButton);
        var fit = new Button { Content = "适应窗口", Margin = new Thickness(0, 0, 6, 0) };
        var actual = new Button { Content = "1:1" };
        fit.Click += (_, _) => Fit();
        actual.Click += (_, _) => ActualSize();
        toolbar.Children.Add(fit);
        toolbar.Children.Add(actual);

        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.Children.Add(toolbar);
        Grid.SetRow(_viewport, 1);
        root.Children.Add(_viewport);
        _viewport.Children.Add(_image);
        _image.RenderTransform = new TransformGroup { Children = { _scale, _translate } };
        _viewport.MouseWheel += OnWheel;
        _viewport.MouseLeftButtonDown += OnMouseDown;
        _viewport.MouseMove += OnMouseMove;
        _viewport.MouseLeftButtonUp += OnMouseUp;
        _originalButton.Click += (_, _) => ShowOriginal();
        _resultButton.Click += (_, _) => ShowResult();
        Content = root;
        _originalButton.IsEnabled = false;
        _resultButton.IsEnabled = false;
    }

    public void SetImages(BitmapSource? original, BitmapSource? result)
    {
        _original = original;
        _result = result;
        _originalButton.IsEnabled = original is not null;
        _resultButton.IsEnabled = result is not null;
        if (result is not null) ShowResult();
        else if (original is not null) ShowOriginal();
        else Clear();
    }

    public void Clear()
    {
        _original = null;
        _result = null;
        _originalButton.IsEnabled = false;
        _resultButton.IsEnabled = false;
        _image.Source = null;
        Fit();
    }

    public void ShowOriginal()
    {
        if (_original is null) return;
        _image.Source = _original;
        Fit();
    }

    public void ShowResult()
    {
        if (_result is null) return;
        _image.Source = _result;
        Fit();
    }

    public void Fit()
    {
        _scale.ScaleX = _scale.ScaleY = 1;
        _translate.X = _translate.Y = 0;
    }

    public void ActualSize()
    {
        if (_image.Source is not BitmapSource bmp || _image.ActualWidth <= 0) return;
        double factor = bmp.PixelWidth / _image.ActualWidth;
        _scale.ScaleX = _scale.ScaleY = factor;
        _translate.X = _translate.Y = 0;
    }

    private void OnWheel(object sender, MouseWheelEventArgs e)
    {
        if (_image.Source is null) return;
        double current = _scale.ScaleX;
        double factor = e.Delta > 0 ? 1.12 : 1.0 / 1.12;
        double next = Math.Clamp(current * factor, 0.05, 40.0);
        _scale.ScaleX = _scale.ScaleY = next;
        e.Handled = true;
    }

    private void OnMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (_image.Source is null) return;
        _dragging = true;
        _last = e.GetPosition(_viewport);
        _viewport.CaptureMouse();
        e.Handled = true;
    }

    private void OnMouseMove(object sender, MouseEventArgs e)
    {
        if (!_dragging) return;
        Point p = e.GetPosition(_viewport);
        _translate.X += p.X - _last.X;
        _translate.Y += p.Y - _last.Y;
        _last = p;
    }

    private void OnMouseUp(object sender, MouseButtonEventArgs e)
    {
        _dragging = false;
        _viewport.ReleaseMouseCapture();
    }
}
