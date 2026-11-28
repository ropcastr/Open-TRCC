using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using WatercoolerLcd.Core;

namespace WatercoolerLcd.App;

/// <summary>
/// Janela WPF borderless em tela cheia posicionada exatamente sobre o monitor secundário Windows
/// de 2560x720 ou 720x2560 pixels correspondente ao display ultrawide Thermalright 0418:5304
/// (equivalente moderno e limpo a TRCC.LCD.FormLCD).
/// </summary>
public sealed class UltrawideDisplayWindow : Window
{
    private readonly System.Windows.Controls.Image _displayImage;
    private WriteableBitmap? _bitmap;
    private LcdMonitorRect _currentBounds;

    public bool IsClosed { get; private set; }

    public UltrawideDisplayWindow()
    {
        Title = "Open-TRCC Ultrawide Output (0418:5304)";
        WindowStartupLocation = WindowStartupLocation.Manual;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Background = System.Windows.Media.Brushes.Black;
        Topmost = false;

        _displayImage = new System.Windows.Controls.Image
        {
            Stretch = System.Windows.Media.Stretch.Fill,
            SnapsToDevicePixels = true
        };
        System.Windows.Media.RenderOptions.SetBitmapScalingMode(
            _displayImage,
            System.Windows.Media.BitmapScalingMode.NearestNeighbor);
        Content = _displayImage;
    }

    protected override void OnClosed(EventArgs e)
    {
        IsClosed = true;
        base.OnClosed(e);
    }

    public void PresentFrame(byte[] bgraPixels, int width, int height, LcdMonitorRect monitorBounds)
    {
        if (IsClosed || bgraPixels.Length < width * height * 4)
        {
            return;
        }

        bool boundsChanged = _currentBounds != monitorBounds;
        if (boundsChanged)
        {
            _currentBounds = monitorBounds;
            PositionOnPhysicalMonitor(monitorBounds);
        }

        if (!IsVisible)
        {
            Show();
            // Reaplica SetWindowPos após Show() para travar coordenadas físicas em PerMonitorV2 DPI
            PositionOnPhysicalMonitor(monitorBounds);
        }

        if (_bitmap == null || _bitmap.PixelWidth != width || _bitmap.PixelHeight != height)
        {
            _bitmap = new WriteableBitmap(
                width,
                height,
                96.0,
                96.0,
                System.Windows.Media.PixelFormats.Bgra32,
                null);
            _displayImage.Source = _bitmap;
        }

        _bitmap.WritePixels(
            new Int32Rect(0, 0, width, height),
            bgraPixels,
            width * 4,
            0);
    }

    private void PositionOnPhysicalMonitor(LcdMonitorRect bounds)
    {
        var hwnd = new WindowInteropHelper(this).EnsureHandle();
        if (hwnd != IntPtr.Zero)
        {
            const uint SWP_NOACTIVATE = 0x0010;
            const uint SWP_NOZORDER = 0x0004;
            SetWindowPos(hwnd, IntPtr.Zero, bounds.X, bounds.Y, bounds.Width, bounds.Height, SWP_NOACTIVATE | SWP_NOZORDER);
        }
        else
        {
            Left = bounds.X;
            Top = bounds.Y;
            Width = bounds.Width;
            Height = bounds.Height;
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(
        IntPtr hWnd,
        IntPtr hWndInsertAfter,
        int X,
        int Y,
        int cx,
        int cy,
        uint uFlags);
}
