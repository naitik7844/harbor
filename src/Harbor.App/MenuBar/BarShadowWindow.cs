using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using Harbor.App.Interop;
using Harbor.App.Services;

namespace Harbor.App.MenuBar;

/// <summary>
/// Soft shadow for a popup card. The acrylic card window must be exactly card-sized (the blur
/// covers the whole window), so the shadow lives in this larger layered, click-through window
/// placed just above the card. Its content is clipped to a ring around the rounded card, which
/// keeps the interior fully transparent so the backdrop blur behind the card stays untouched.
/// </summary>
internal sealed class BarShadowWindow : Window
{
    public new const double Margin = 16;

    private readonly Grid _root;
    private readonly Border _shape;
    private readonly TranslateTransform _translate = new();
    private readonly DropShadowEffect _effect;
    private double _cornerRadius = 10;
    private bool _shown;

    public BarShadowWindow()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.Manual;
        Focusable = false;
        IsHitTestVisible = false;
        WindowStartupLocation = WindowStartupLocation.Manual;
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;
        Title = "Harbor Menu Shadow";

        _effect = new DropShadowEffect
        {
            BlurRadius = 24,
            ShadowDepth = 7,
            Direction = 270,
            Opacity = 0.45,
            Color = Colors.Black,
        };
        _shape = new Border
        {
            Margin = new Thickness(Margin),
            Background = Brushes.Black,
            Effect = _effect,
        };
        _root = new Grid
        {
            Background = Brushes.Transparent,
            RenderTransform = _translate,
            IsHitTestVisible = false,
        };
        _root.Children.Add(_shape);
        Content = _root;
        SourceInitialized += OnSourceInitialized;
    }

    public TranslateTransform Translate => _translate;

    public void SetPalette(ThemePalette palette, double cornerRadius)
    {
        _cornerRadius = cornerRadius;
        _shape.CornerRadius = new CornerRadius(cornerRadius);
        _effect.Color = palette.ShadowColor;
        _effect.Opacity = palette.Theme == AppTheme.Light ? 0.26 : 0.48;
        UpdateClip();
    }

    public void Place(double cardLeft, double cardTop, double cardWidth, double cardHeight)
    {
        var width = cardWidth + (2 * Margin);
        var height = cardHeight + (2 * Margin);
        // Note: Window.Width/Height are NaN until first set, and NaN comparisons are always false.
        if (double.IsNaN(Width) || double.IsNaN(Height)
            || Math.Abs(Width - width) > 0.01 || Math.Abs(Height - height) > 0.01)
        {
            Width = width;
            Height = height;
            UpdateClip();
        }

        Left = Math.Round(cardLeft - Margin);
        Top = Math.Round(cardTop - Margin);
    }

    public void ShowShadow()
    {
        if (_shown)
        {
            return;
        }

        _shown = true;
        if (!IsVisible)
        {
            Show();
        }
    }

    public void HideShadow()
    {
        _shown = false;
        if (IsVisible)
        {
            Hide();
        }
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == nint.Zero)
        {
            return;
        }

        // Click-through (WS_EX_TRANSPARENT), never activated and never in Alt+Tab.
        var exStyle = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE).ToInt64();
        exStyle |= NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE | NativeMethods.WS_EX_TRANSPARENT | NativeMethods.WS_EX_LAYERED;
        NativeMethods.SetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE, (nint)exStyle);
    }

    private void UpdateClip()
    {
        if (double.IsNaN(Width) || double.IsNaN(Height) || Width <= 2 * Margin || Height <= 2 * Margin)
        {
            return;
        }

        var outer = new RectangleGeometry(new Rect(0, 0, Width, Height));
        var hole = new RectangleGeometry(new Rect(Margin, Margin, Width - (2 * Margin), Height - (2 * Margin)), _cornerRadius, _cornerRadius);
        var ring = new CombinedGeometry(GeometryCombineMode.Exclude, outer, hole);
        ring.Freeze();
        _root.Clip = ring;
    }
}
