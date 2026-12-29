using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using Harbor.App.Interop;
using Harbor.App.Services;

namespace Harbor.App.MenuBar;

public enum PopupAlign
{
    Left,
    Right,
    Center,
}

/// <summary>
/// Reusable dropdown surface for the menu bar: a layered, non-activating, topmost card with
/// acrylic blur, rounded corners and (in a companion click-through window) a soft shadow. It
/// dismisses itself on Escape, on a press outside (clicks on its anchor button are exempt so
/// the button can toggle it) or when another window becomes foreground - all without ever
/// taking focus from the app underneath.
/// </summary>
public sealed class BarPopup : Window, IDisposable
{
    private const int VkEscape = 0x1B;
    private const int VkLButton = 0x01;
    private const int VkRButton = 0x02;
    private static readonly Brush HoverSecondary = CreateFrozen(0xCC, 0xFF, 0xFF, 0xFF);

    // Windows hit-tests layered (per-pixel alpha) windows per pixel and lets the mouse through
    // wherever alpha is zero. The acrylic tint comes from the composition attribute and leaves
    // WPF pixels fully transparent, so the card needs an (almost invisible) carrier alpha for
    // the whole surface to be clickable - not just the glyphs.
    private static readonly Brush HitCarrier = CreateFrozen(0x01, 0x00, 0x00, 0x00);

    private readonly ThemeService _theme;
    private readonly Border _frame;
    private readonly BarShadowWindow _shadow;
    private readonly TranslateTransform _translate = new();
    private readonly DispatcherTimer _watch;
    private nint _hwnd;
    private FrameworkElement? _anchor;
    private Rect _anchorDip;
    private PopupAlign _align;
    private double _offsetX;
    private double _offsetY = 1;
    private bool _beside;
    private bool _shown;
    private bool _closing;
    private bool _mouseWasDown;
    private bool _escWasDown;
    private nint _foregroundAtOpen;
    private bool _disposed;

    public BarPopup(ThemeService theme)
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
        Title = "Harbor Menu";

        _frame = new Border
        {
            CornerRadius = new CornerRadius(10),
            BorderThickness = new Thickness(1),
            RenderTransform = _translate,
        };
        Content = _frame;

        _shadow = new BarShadowWindow();
        _theme.Changed += OnThemeChanged;
        SourceInitialized += OnSourceInitialized;
        _watch = new DispatcherTimer(DispatcherPriority.Input)
        {
            Interval = TimeSpan.FromMilliseconds(45),
        };
        _watch.Tick += (_, _) => Watch();
        ApplyTheme();
    }

    public event Action? Dismissed;

    /// <summary>True while the popup is visible and not fading out.</summary>
    public bool IsOpen => _shown && !_closing;

    public FrameworkElement? AnchorVisual => _anchor;

    /// <summary>Close when another window becomes foreground (root popups); submenus follow their parent.</summary>
    public bool CloseOnDeactivate { get; set; } = true;

    /// <summary>Ignore presses on the anchor visual (the bar button that toggles this popup).</summary>
    public bool ExemptAnchor { get; set; } = true;

    /// <summary>
    /// Optional extra exemption for outside presses, called with the cursor position in screen
    /// pixels. While a popup belongs to a cluster of buttons (the bar's right-hand icons), presses
    /// on any of those buttons must reach their own Click handlers instead of dismissing the
    /// popup first - otherwise switching panels would race the fade-out.
    /// </summary>
    public Func<Point, bool>? PressExempt { get; set; }

    public void SetContent(FrameworkElement content, double cornerRadius = 10)
    {
        _frame.CornerRadius = new CornerRadius(cornerRadius);
        _frame.Child = content;
        _shadow.SetPalette(_theme.Palette, cornerRadius);
        ApplyRegion();
    }

    /// <summary>Show below <paramref name="anchorVisual"/>, aligned to its left, right or centre.</summary>
    public void ShowFor(FrameworkElement anchorVisual, PopupAlign align, double offsetX = 0, double offsetY = 1, bool animate = true, Rect? anchorRectDip = null)
    {
        if (_disposed)
        {
            return;
        }

        _anchor = anchorVisual;
        _anchorDip = anchorRectDip ?? ScreenRectDip(anchorVisual);
        _align = align;
        _offsetX = offsetX;
        _offsetY = offsetY;
        _beside = false;
        ExemptAnchor = true;
        MeasureCard();
        PlaceCard(AlignedLeft(), _anchorDip.Bottom + offsetY);
        Present(animate);
    }

    /// <summary>
    /// Re-measures the content while the popup is open and, if its natural size changed (a list
    /// grew or collapsed), resizes and re-anchors the card without re-animating.
    /// </summary>
    public void Refit()
    {
        if (_disposed || !_shown || _closing || _beside || _anchor is null)
        {
            return;
        }

        _frame.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var desired = _frame.DesiredSize;
        var width = Math.Max(60, Math.Ceiling(desired.Width));
        var height = Math.Max(36, Math.Ceiling(desired.Height));
        if (Math.Abs(width - Width) < 0.5 && Math.Abs(height - Height) < 0.5)
        {
            return;
        }

        Width = width;
        Height = height;
        ApplyRegion();
        PlaceCard(AlignedLeft(), _anchorDip.Bottom + _offsetY);
    }

    private double AlignedLeft() => _align switch
    {
        PopupAlign.Left => _anchorDip.Left + _offsetX,
        PopupAlign.Right => _anchorDip.Right - _offsetX - Width,
        _ => _anchorDip.Left + (_anchorDip.Width / 2) - (Width / 2),
    };

    /// <summary>Show a submenu beside the row that opened it.</summary>
    public void ShowBeside(FrameworkElement rowVisual, double overlap = 4, double topInset = 5, bool animate = true)
    {
        if (_disposed)
        {
            return;
        }

        _anchor = rowVisual;
        _anchorDip = ScreenRectDip(rowVisual);
        _beside = true;
        ExemptAnchor = false;
        MeasureCard();
        PlaceCard(_anchorDip.Right - overlap, _anchorDip.Top - topInset);
        Present(animate);
    }

    /// <summary>
    /// Stop an in-flight fade-out without hiding the popup, so content can be swapped in place
    /// (e.g. switching from one panel to another) without the old dismissal completing midway.
    /// </summary>
    public void Hold()
    {
        if (_disposed || !_shown || !_closing)
        {
            return;
        }

        _closing = false;
        BeginAnimation(OpacityProperty, null);
        _translate.BeginAnimation(TranslateTransform.YProperty, null);
        _shadow.BeginAnimation(OpacityProperty, null);
        _shadow.Translate.BeginAnimation(TranslateTransform.YProperty, null);
        Opacity = 1;
        _translate.Y = 0;
        _shadow.Opacity = 1;
        _shadow.Translate.Y = 0;
    }

    /// <summary>Fade out, hide and raise <see cref="Dismissed"/>.</summary>
    public void Dismiss()
    {
        if (!_shown || _closing || _disposed)
        {
            return;
        }

        _closing = true;
        _watch.Stop();
        var duration = TimeSpan.FromMilliseconds(85);
        var fade = new DoubleAnimation(1, 0, duration)
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn },
        };
        fade.Completed += (_, _) => FinishDismiss();
        BeginAnimation(OpacityProperty, fade);
        _shadow.BeginAnimation(OpacityProperty, new DoubleAnimation(1, 0, duration));
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _watch.Stop();
        _theme.Changed -= OnThemeChanged;
        _shown = false;
        _closing = false;
        try
        {
            _shadow.Close();
        }
        catch (Exception)
        {
        }

        try
        {
            Close();
        }
        catch (Exception)
        {
        }

        GC.SuppressFinalize(this);
    }

    /// <summary>Screen rectangle of a visual in DIPs, using the DPI of the monitor it is on.</summary>
    public static Rect ScreenRectDip(FrameworkElement element)
    {
        var source = PresentationSource.FromVisual(element);
        var transform = source?.CompositionTarget?.TransformFromDevice ?? Matrix.Identity;
        var topLeft = transform.Transform(element.PointToScreen(new Point(0, 0)));
        var bottomRight = transform.Transform(element.PointToScreen(new Point(element.ActualWidth, element.ActualHeight)));
        return new Rect(topLeft, bottomRight);
    }

    private static Brush CreateFrozen(byte a, byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
        brush.Freeze();
        return brush;
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        _hwnd = new WindowInteropHelper(this).Handle;
        if (_hwnd == nint.Zero)
        {
            return;
        }

        var exStyle = NativeMethods.GetWindowLongPtr(_hwnd, NativeMethods.GWL_EXSTYLE).ToInt64();
        exStyle |= NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE;
        NativeMethods.SetWindowLongPtr(_hwnd, NativeMethods.GWL_EXSTYLE, (nint)exStyle);
        ApplyBackdrop();
        ApplyRegion();
    }

    private void OnThemeChanged()
    {
        if (_disposed)
        {
            return;
        }

        ApplyTheme();
    }

    private void ApplyTheme()
    {
        var palette = _theme.Palette;
        _frame.BorderBrush = palette.PopupBorder;
        _frame.Background = palette.UseAcrylic ? HitCarrier : palette.PopupOpaque;
        _shadow.SetPalette(palette, _frame.CornerRadius.TopLeft);
        ApplyBackdrop();
    }

    private void ApplyBackdrop()
    {
        if (_hwnd == nint.Zero)
        {
            return;
        }

        var palette = _theme.Palette;
        BackdropNative.ApplyAcrylic(_hwnd, palette.UseAcrylic, palette.PopupTint);
    }

    /// <summary>
    /// Clip the card window to its rounded outline so the backdrop blur follows the rounded
    /// corners instead of filling a square.
    /// </summary>
    private void ApplyRegion()
    {
        if (_hwnd == nint.Zero || double.IsNaN(Width) || double.IsNaN(Height) || Width < 1 || Height < 1)
        {
            return;
        }

        // GetDpiForWindow is reliable even during SourceInitialized, when the visual tree is not
        // attached yet (VisualTreeHelper.GetDpi would still report 96 DPI and the region would
        // be too small, letting clicks through the lower part of the card).
        var scale = NativeMethods.GetDpiForWindow(_hwnd) / 96.0;
        if (scale <= 0)
        {
            scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        }

        var widthPx = (int)Math.Round(Width * scale);
        var heightPx = (int)Math.Round(Height * scale);
        var radiusPx = (int)Math.Round(_frame.CornerRadius.TopLeft * scale);
        BackdropNative.ApplyRoundedRegion(_hwnd, widthPx, heightPx, radiusPx);
    }

    private void MeasureCard()
    {
        _frame.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var desired = _frame.DesiredSize;
        Width = Math.Max(60, Math.Ceiling(desired.Width));
        Height = Math.Max(36, Math.Ceiling(desired.Height));
        ApplyRegion();
    }

    private void PlaceCard(double cardLeft, double cardTop)
    {
        var x = Math.Round(cardLeft);
        var y = Math.Round(cardTop);
        var maxX = SystemParameters.PrimaryScreenWidth - 6 - Width;
        var maxY = SystemParameters.PrimaryScreenHeight - 6 - Height;
        if (x > maxX)
        {
            x = maxX;
        }

        if (x < 6)
        {
            x = 6;
        }

        if (y > maxY)
        {
            y = maxY;
        }

        if (y < 6)
        {
            y = 6;
        }

        Left = x;
        Top = y;
        _shadow.Place(Left, Top, Width, Height);
    }

    private void Present(bool animate)
    {
        _foregroundAtOpen = NativeMethods.GetForegroundWindow();
        _mouseWasDown = IsMouseButtonDown();
        _escWasDown = IsEscapeDown();
        _closing = false;
        _shown = true;

        var wasVisible = IsVisible;
        BeginAnimation(OpacityProperty, null);
        _translate.BeginAnimation(TranslateTransform.YProperty, null);
        _shadow.BeginAnimation(OpacityProperty, null);
        _shadow.Translate.BeginAnimation(TranslateTransform.YProperty, null);
        if (!wasVisible)
        {
            Opacity = 0;
            _translate.Y = -6;
            _shadow.Opacity = 0;
            _shadow.Translate.Y = -6;
            Show();
        }

        // The shadow window is shown after the card so it sits above it; its click-through ring
        // never covers the card itself.
        _shadow.ShowShadow();

        if (animate && !wasVisible)
        {
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            var span = TimeSpan.FromMilliseconds(140);
            var fade = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(130)) { EasingFunction = ease };
            var slide = new DoubleAnimation(-6, 0, span) { EasingFunction = ease };
            BeginAnimation(OpacityProperty, fade);
            _translate.BeginAnimation(TranslateTransform.YProperty, slide);
            _shadow.BeginAnimation(OpacityProperty, fade);
            _shadow.Translate.BeginAnimation(TranslateTransform.YProperty, slide);
        }
        else
        {
            Opacity = 1;
            _translate.Y = 0;
            _shadow.Opacity = 1;
            _shadow.Translate.Y = 0;
        }

        _watch.Start();
    }

    private void FinishDismiss()
    {
        if (_disposed || !_closing)
        {
            return;
        }

        _closing = false;
        var wasShown = _shown;
        _shown = false;
        BeginAnimation(OpacityProperty, null);
        _translate.BeginAnimation(TranslateTransform.YProperty, null);
        _shadow.BeginAnimation(OpacityProperty, null);
        _shadow.Translate.BeginAnimation(TranslateTransform.YProperty, null);
        Opacity = 1;
        _translate.Y = 0;
        _shadow.Opacity = 1;
        _shadow.Translate.Y = 0;
        Hide();
        _shadow.HideShadow();
        if (wasShown)
        {
            Dismissed?.Invoke();
        }
    }

    private void Watch()
    {
        if (!_shown || _closing)
        {
            return;
        }

        var esc = IsEscapeDown();
        if (esc && !_escWasDown)
        {
            _escWasDown = true;
            Dismiss();
            return;
        }

        _escWasDown = esc;

        var down = IsMouseButtonDown();
        if (down && !_mouseWasDown)
        {
            _mouseWasDown = true;
            if (IsPressOutside())
            {
                Dismiss();
                return;
            }
        }
        else
        {
            _mouseWasDown = down;
        }

        if (CloseOnDeactivate && _foregroundAtOpen != nint.Zero)
        {
            var foreground = NativeMethods.GetForegroundWindow();
            if (foreground != nint.Zero && foreground != _foregroundAtOpen)
            {
                Dismiss();
            }
        }
    }

    private bool IsPressOutside()
    {
        if (_hwnd == nint.Zero || !NativeMethods.GetCursorPos(out var pt) || !NativeMethods.GetWindowRect(_hwnd, out var rect))
        {
            return false;
        }

        if (pt.X >= rect.Left && pt.X < rect.Right && pt.Y >= rect.Top && pt.Y < rect.Bottom)
        {
            return false;
        }

        if (ExemptAnchor && _anchor is { IsLoaded: true } anchor && anchor.IsVisible)
        {
            var topLeft = anchor.PointToScreen(new Point(0, 0));
            var bottomRight = anchor.PointToScreen(new Point(anchor.ActualWidth, anchor.ActualHeight));
            if (pt.X >= topLeft.X - 4 && pt.X <= bottomRight.X + 4 && pt.Y >= topLeft.Y - 4 && pt.Y <= bottomRight.Y + 4)
            {
                return false;
            }
        }

        if (PressExempt is { } exempt && exempt(new Point(pt.X, pt.Y)))
        {
            return false;
        }

        return true;
    }

    // High bit: key is down right now. Low bit: key was pressed since the previous call. Both are
    // needed: a quick tap (or a synthetic key sent by automation) can go down and up between two
    // poll ticks, and would otherwise be missed.
    private const int KeyActiveMask = 0x8001;

    private static bool IsEscapeDown() => (NativeMethods.GetAsyncKeyState(VkEscape) & KeyActiveMask) != 0;

    private static bool IsMouseButtonDown()
        => ((NativeMethods.GetAsyncKeyState(VkLButton) | NativeMethods.GetAsyncKeyState(VkRButton)) & KeyActiveMask) != 0;
}
