using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Harbor.App.Interop;
using Harbor.App.Services;

namespace Harbor.App;

/// <summary>
/// Acrylic glass behind the Dock pill. The hook that enables real backdrop blur applies to the
/// whole window, so the blur lives in this separate pill-sized window whose rounded window
/// region clips the glass to the Dock outline. It sits directly below the Dock window (which
/// draws the icons, border and shadow) and is click-through. Without Windows transparency
/// effects the Dock window paints the pill itself and this window stays hidden.
/// </summary>
internal sealed class DockBackplateWindow : Window
{
    private static readonly Brush HitCarrier = Frozen(0x01, 0x00, 0x00, 0x00);

    private readonly ThemeService _theme;
    private readonly Border _frame;
    private nint _hwnd;
    private double _radius = 12;
    private bool _shown;
    private bool _disposed;

    public DockBackplateWindow(ThemeService theme)
    {
        _theme = theme;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.Manual;
        Focusable = false;
        WindowStartupLocation = WindowStartupLocation.Manual;
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;
        Title = "Harbor Dock Backplate";

        _frame = new Border
        {
            Background = HitCarrier,
            IsHitTestVisible = false,
        };
        Content = _frame;

        _theme.Changed += OnThemeChanged;
        SourceInitialized += OnSourceInitialized;
    }

    public nint Handle => _hwnd;

    /// <summary>
    /// Shows the backplate if needed and moves/resizes it to the pill's screen rectangle (DIPs).
    /// Returns true when the window was shown by this call, so the caller can restore z-order.
    /// </summary>
    public bool ShowAt(double left, double top, double width, double height, double radius)
    {
        if (_disposed)
        {
            return false;
        }

        width = Math.Max(1, width);
        height = Math.Max(1, height);
        left = Math.Round(left);
        top = Math.Round(top);

        var sizeChanged = false;
        var radiusChanged = Math.Abs(_radius - radius) > 0.01;
        if (!_shown)
        {
            // Apply the first geometry before showing so the very first frame is already right.
            Width = width;
            Height = height;
            Left = left;
            Top = top;
            _radius = radius;
            _frame.CornerRadius = new CornerRadius(radius);
            _shown = true;
            Show();
            ApplyBackdrop();
            ApplyRegion();
            return true;
        }

        if (Math.Abs(Width - width) > 0.05 || Math.Abs(Height - height) > 0.05)
        {
            Width = width;
            Height = height;
            sizeChanged = true;
        }

        if (Math.Abs(Left - left) > 0.01 || Math.Abs(Top - top) > 0.01)
        {
            Left = left;
            Top = top;
        }

        if (sizeChanged || radiusChanged)
        {
            _radius = radius;
            _frame.CornerRadius = new CornerRadius(radius);
            ApplyRegion();
        }

        return false;
    }

    public void HideBackplate()
    {
        if (!_shown)
        {
            return;
        }

        _shown = false;
        if (IsVisible)
        {
            Hide();
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _theme.Changed -= OnThemeChanged;
        _shown = false;
        try
        {
            Close();
        }
        catch (Exception)
        {
        }

        GC.SuppressFinalize(this);
    }

    private void OnThemeChanged()
    {
        if (_disposed)
        {
            return;
        }

        ApplyBackdrop();
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        _hwnd = new WindowInteropHelper(this).Handle;
        if (_hwnd == nint.Zero)
        {
            return;
        }

        // Click-through (WS_EX_TRANSPARENT), never activated and never in Alt+Tab. The Dock
        // window above owns every click on the pill and on the icons.
        var exStyle = NativeMethods.GetWindowLongPtr(_hwnd, NativeMethods.GWL_EXSTYLE).ToInt64();
        exStyle |= NativeMethods.WS_EX_TOOLWINDOW
            | NativeMethods.WS_EX_NOACTIVATE
            | NativeMethods.WS_EX_TRANSPARENT;
        NativeMethods.SetWindowLongPtr(_hwnd, NativeMethods.GWL_EXSTYLE, (nint)exStyle);
        ApplyBackdrop();
        ApplyRegion();
    }

    private void ApplyBackdrop()
    {
        if (_hwnd == nint.Zero)
        {
            return;
        }

        var palette = _theme.Palette;
        BackdropNative.ApplyAcrylic(_hwnd, palette.UseAcrylic, palette.DockTint);
    }

    /// <summary>Clip the acrylic to the rounded pill outline, matching the Dock's border radius.</summary>
    private void ApplyRegion()
    {
        if (_hwnd == nint.Zero || double.IsNaN(Width) || double.IsNaN(Height) || Width < 1 || Height < 1)
        {
            return;
        }

        // GetDpiForWindow is reliable even during SourceInitialized, when the visual tree is not
        // attached yet.
        var dpi = NativeMethods.GetDpiForWindow(_hwnd);
        var scale = dpi > 0 ? dpi / 96.0 : VisualTreeHelper.GetDpi(this).DpiScaleX;
        if (scale <= 0)
        {
            scale = 1;
        }

        var widthPx = (int)Math.Round(Width * scale);
        var heightPx = (int)Math.Round(Height * scale);
        var radiusPx = (int)Math.Round(_radius * scale);
        BackdropNative.ApplyRoundedRegion(_hwnd, widthPx, heightPx, radiusPx);
    }

    private static Brush Frozen(byte a, byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
        brush.Freeze();
        return brush;
    }
}
