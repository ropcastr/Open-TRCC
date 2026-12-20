using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;

namespace WatercoolerLcd.App.Controls;

public partial class StudioColorPickerPopup : Window
{
    private const int SvWidth = 200;
    private const int SvHeight = 140;
    private const int HueWidth = 22;
    private const int HueHeight = 140;

    private readonly WriteableBitmap _svBitmap = new(SvWidth, SvHeight, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null);
    private readonly WriteableBitmap _hueBitmap = new(HueWidth, HueHeight, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null);
    private readonly byte[] _svPixels = new byte[SvWidth * SvHeight * 4];
    private readonly Func<IReadOnlyList<string>>? _extractBgColors;

    private double _hue; // 0..360
    private double _sat = 1.0; // 0..1
    private double _val = 1.0; // 0..1
    private bool _suppressHexChange;
    private bool _draggingSv;
    private bool _draggingHue;

    public string SelectedHex { get; private set; } = "#00F0FF";

    public StudioColorPickerPopup(
        string initialHex,
        IReadOnlyList<string> themeColors,
        Func<IReadOnlyList<string>>? extractBgColors = null)
    {
        _extractBgColors = extractBgColors;
        InitializeComponent();

        TxtPickerTitle.Text = App.Translate("Seletor de Cores");
        TxtThemePaletteLabel.Text = App.Translate("Cores em uso no tema");
        TxtBgDominantLabel.Text = App.Translate("Cores do fundo atual");
        BtnExtractBgColors.Content = App.Translate("Extrair do fundo");
        BtnCancel.Content = App.Translate("Cancelar");
        BtnConfirm.Content = App.Translate("Aplicar Cor");

        ImgSvPlane.Source = _svBitmap;
        ImgHueBar.Source = _hueBitmap;
        RenderHueBar();

        var initial = ParseHexOrDefault(initialHex, System.Windows.Media.Color.FromRgb(0, 240, 255));
        BdOldColor.Background = new System.Windows.Media.SolidColorBrush(initial);
        SetColorFromRgb(initial.R, initial.G, initial.B, updateHexBox: true);

        PopulateSwatchRow(PnlThemeColors, themeColors);
        if (_extractBgColors != null)
        {
            PopulateSwatchRow(PnlDominantColors, _extractBgColors());
        }
        else
        {
            BtnExtractBgColors.Visibility = Visibility.Collapsed;
        }
    }

    private void PopulateSwatchRow(System.Windows.Controls.WrapPanel panel, IReadOnlyList<string> hexColors)
    {
        panel.Children.Clear();
        for (int i = 0; i < hexColors.Count; i++)
        {
            string hex = hexColors[i];
            var col = ParseHexOrDefault(hex, System.Windows.Media.Colors.White);
            var btn = new System.Windows.Controls.Button
            {
                Width = 22,
                Height = 22,
                Margin = new Thickness(0, 0, 5, 4),
                Padding = new Thickness(0),
                Background = new System.Windows.Media.SolidColorBrush(col),
                BorderBrush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x47, 0x55, 0x69)),
                BorderThickness = new Thickness(1),
                ToolTip = hex,
                Cursor = System.Windows.Input.Cursors.Hand
            };
            btn.Click += (_, _) =>
            {
                var c = ParseHexOrDefault(hex, System.Windows.Media.Colors.White);
                SetColorFromRgb(c.R, c.G, c.B, updateHexBox: true);
            };
            panel.Children.Add(btn);
        }
    }

    private void BtnExtractBgColors_Click(object sender, RoutedEventArgs e)
    {
        if (_extractBgColors != null)
        {
            PopulateSwatchRow(PnlDominantColors, _extractBgColors());
        }
    }

    private void RenderHueBar()
    {
        byte[] pixels = new byte[HueWidth * HueHeight * 4];
        for (int y = 0; y < HueHeight; y++)
        {
            double h = (y / (double)(HueHeight - 1)) * 360.0;
            var (r, g, b) = HsvToRgb(h, 1.0, 1.0);
            for (int x = 0; x < HueWidth; x++)
            {
                int idx = (y * HueWidth + x) * 4;
                pixels[idx] = b;
                pixels[idx + 1] = g;
                pixels[idx + 2] = r;
                pixels[idx + 3] = 255;
            }
        }
        _hueBitmap.WritePixels(new Int32Rect(0, 0, HueWidth, HueHeight), pixels, HueWidth * 4, 0);
    }

    private void RenderSvPlane()
    {
        for (int y = 0; y < SvHeight; y++)
        {
            double v = 1.0 - (y / (double)(SvHeight - 1));
            for (int x = 0; x < SvWidth; x++)
            {
                double s = x / (double)(SvWidth - 1);
                var (r, g, b) = HsvToRgb(_hue, s, v);
                int idx = (y * SvWidth + x) * 4;
                _svPixels[idx] = b;
                _svPixels[idx + 1] = g;
                _svPixels[idx + 2] = r;
                _svPixels[idx + 3] = 255;
            }
        }
        _svBitmap.WritePixels(new Int32Rect(0, 0, SvWidth, SvHeight), _svPixels, SvWidth * 4, 0);
    }

    private void UpdateCursorsAndPreview(bool updateHexBox)
    {
        double svX = Math.Clamp(_sat, 0, 1) * Math.Max(1, ImgSvPlane.ActualWidth > 0 ? ImgSvPlane.ActualWidth : SvWidth) - 5;
        double svY = (1.0 - Math.Clamp(_val, 0, 1)) * Math.Max(1, ImgSvPlane.ActualHeight > 0 ? ImgSvPlane.ActualHeight : SvHeight) - 5;
        Canvas.SetLeft(SvCursor, svX);
        Canvas.SetTop(SvCursor, svY);

        double hueY = (Math.Clamp(_hue, 0, 360) / 360.0) * Math.Max(1, ImgHueBar.ActualHeight > 0 ? ImgHueBar.ActualHeight : HueHeight) - 1.5;
        Canvas.SetTop(HueCursor, hueY);

        var (r, g, b) = HsvToRgb(_hue, _sat, _val);
        SelectedHex = $"#{r:X2}{g:X2}{b:X2}";
        BdNewColor.Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(r, g, b));
        if (updateHexBox)
        {
            _suppressHexChange = true;
            TxtHexInput.Text = SelectedHex;
            _suppressHexChange = false;
        }
    }

    private void SetColorFromRgb(byte r, byte g, byte b, bool updateHexBox)
    {
        RgbToHsv(r, g, b, out _hue, out _sat, out _val);
        RenderSvPlane();
        UpdateCursorsAndPreview(updateHexBox);
    }

    private void ImgSvPlane_MouseDown(object sender, MouseButtonEventArgs e)
    {
        _draggingSv = true;
        ImgSvPlane.CaptureMouse();
        UpdateSvFromPoint(e.GetPosition(ImgSvPlane));
    }

    private void ImgSvPlane_MouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (_draggingSv && e.LeftButton == MouseButtonState.Pressed)
        {
            UpdateSvFromPoint(e.GetPosition(ImgSvPlane));
        }
    }

    private void ImgSvPlane_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_draggingSv)
        {
            _draggingSv = false;
            ImgSvPlane.ReleaseMouseCapture();
        }
    }

    private void UpdateSvFromPoint(System.Windows.Point pt)
    {
        double w = Math.Max(1, ImgSvPlane.ActualWidth);
        double h = Math.Max(1, ImgSvPlane.ActualHeight);
        _sat = Math.Clamp(pt.X / w, 0, 1);
        _val = 1.0 - Math.Clamp(pt.Y / h, 0, 1);
        UpdateCursorsAndPreview(updateHexBox: true);
    }

    private void ImgHueBar_MouseDown(object sender, MouseButtonEventArgs e)
    {
        _draggingHue = true;
        ImgHueBar.CaptureMouse();
        UpdateHueFromPoint(e.GetPosition(ImgHueBar));
    }

    private void ImgHueBar_MouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (_draggingHue && e.LeftButton == MouseButtonState.Pressed)
        {
            UpdateHueFromPoint(e.GetPosition(ImgHueBar));
        }
    }

    private void ImgHueBar_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_draggingHue)
        {
            _draggingHue = false;
            ImgHueBar.ReleaseMouseCapture();
        }
    }

    private void UpdateHueFromPoint(System.Windows.Point pt)
    {
        double h = Math.Max(1, ImgHueBar.ActualHeight);
        _hue = Math.Clamp(pt.Y / h, 0, 1) * 359.9;
        RenderSvPlane();
        UpdateCursorsAndPreview(updateHexBox: true);
    }

    private void TxtHexInput_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_suppressHexChange) return;
        string raw = TxtHexInput.Text?.Trim() ?? "";
        if (!raw.StartsWith('#')) raw = "#" + raw;
        if (raw.Length == 7 && TryParseHex(raw, out var col))
        {
            SetColorFromRgb(col.R, col.G, col.B, updateHexBox: false);
        }
    }

    private void BtnConfirm_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
        Close();
    }

    private void BtnCancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private static bool TryParseHex(string hex, out System.Windows.Media.Color color)
    {
        color = System.Windows.Media.Colors.White;
        if (string.IsNullOrWhiteSpace(hex)) return false;
        string s = hex.Trim().TrimStart('#');
        if (s.Length == 6 &&
            byte.TryParse(s[0..2], System.Globalization.NumberStyles.HexNumber, null, out byte r) &&
            byte.TryParse(s[2..4], System.Globalization.NumberStyles.HexNumber, null, out byte g) &&
            byte.TryParse(s[4..6], System.Globalization.NumberStyles.HexNumber, null, out byte b))
        {
            color = System.Windows.Media.Color.FromRgb(r, g, b);
            return true;
        }
        return false;
    }

    private static System.Windows.Media.Color ParseHexOrDefault(string? hex, System.Windows.Media.Color fallback)
        => hex != null && TryParseHex(hex, out var parsed) ? parsed : fallback;

    private static (byte r, byte g, byte b) HsvToRgb(double h, double s, double v)
    {
        double c = v * s;
        double x = c * (1 - Math.Abs((h / 60.0) % 2 - 1));
        double m = v - c;
        double r1 = 0, g1 = 0, b1 = 0;

        if (h < 60) { r1 = c; g1 = x; }
        else if (h < 120) { r1 = x; g1 = c; }
        else if (h < 180) { g1 = c; b1 = x; }
        else if (h < 240) { g1 = x; b1 = c; }
        else if (h < 300) { r1 = x; b1 = c; }
        else { r1 = c; b1 = x; }

        return (
            (byte)Math.Clamp(Math.Round((r1 + m) * 255), 0, 255),
            (byte)Math.Clamp(Math.Round((g1 + m) * 255), 0, 255),
            (byte)Math.Clamp(Math.Round((b1 + m) * 255), 0, 255));
    }

    private static void RgbToHsv(byte r, byte g, byte b, out double h, out double s, out double v)
    {
        double rd = r / 255.0;
        double gd = g / 255.0;
        double bd = b / 255.0;
        double max = Math.Max(rd, Math.Max(gd, bd));
        double min = Math.Min(rd, Math.Min(gd, bd));
        double d = max - min;

        h = 0;
        if (d > 1e-6)
        {
            if (max == rd) h = 60.0 * (((gd - bd) / d) % 6.0);
            else if (max == gd) h = 60.0 * (((bd - rd) / d) + 2.0);
            else h = 60.0 * (((rd - gd) / d) + 4.0);
            if (h < 0) h += 360.0;
        }
        s = max <= 1e-6 ? 0 : d / max;
        v = max;
    }
}
