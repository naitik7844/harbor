using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using Harbor.App.Services;

namespace Harbor.App.MenuBar;

/// <summary>Self-drawn vector icons (24x24 design grid) used by the right-hand panels.</summary>
internal static class PanelIcons
{
    public const string WifiArcs = "M 5.07,11.37 A 9.8,9.8 0 0 1 18.93,11.37 M 7.33,13.64 A 6.6,6.6 0 0 1 16.67,13.64 M 9.6,15.9 A 3.4,3.4 0 0 1 14.4,15.9";
    public const string WifiDot = "F1 M 10.2,17 A 1.8,1.8 0 1 0 13.8,17 A 1.8,1.8 0 1 0 10.2,17 Z";
    public const string WifiSlash = "M 3.2,3.2 L 20.8,20.8";
    public const string Bluetooth = "M 7.2,6.8 L 15.834,15.434 Q 16.4,16 15.834,16.566 L 12.566,19.834 Q 12,20.4 12,19.6 L 12,4.4 Q 12,3.6 12.566,4.166 L 15.834,7.434 Q 16.4,8 15.834,8.566 L 7.2,17.2";
    public const string Speaker = "F1 M 3.2,10.2 Q 3.2,9.2 4.2,9.2 L 5.8,9.2 Q 6.8,9.2 7.568,8.56 L 10.832,5.84 Q 11.6,5.2 11.6,6.2 L 11.6,17.8 Q 11.6,18.8 10.832,18.16 L 7.568,15.44 Q 6.8,14.8 5.8,14.8 L 4.2,14.8 Q 3.2,14.8 3.2,13.8 Z";
    public const string SpeakerWaves = "M 14.3,9.1 A 4.2,4.2 0 0 1 14.3,14.9 M 16.9,6.6 A 7.9,7.9 0 0 1 16.9,17.4";
    public const string SpeakerMute = "M 14.6,9.8 L 19.4,14.6 M 19.4,9.8 L 14.6,14.6";
    public const string BatteryBolt = "F1 M 13.054,3.078 Q 13.2,2.6 12.88,2.984 L 9.52,7.016 Q 9.2,7.4 9.7,7.4 L 11.4,7.4 Q 11.9,7.4 11.767,7.882 L 10.933,10.918 Q 10.8,11.4 11.105,11.004 L 14.495,6.596 Q 14.8,6.2 14.3,6.2 L 12.6,6.2 Q 12.1,6.2 12.246,5.722 Z";
    public const string Lock = "M 7,10.5 H 17 A 1.5,1.5 0 0 1 18.5,12 V 19 A 1.5,1.5 0 0 1 17,20.5 H 7 A 1.5,1.5 0 0 1 5.5,19 V 12 A 1.5,1.5 0 0 1 7,10.5 Z M 8.3,10.5 V 8 A 3.7,3.7 0 0 1 15.7,8 V 10.5";
    public const string Check = "M 1,5.2 L 4.6,8.8 L 10.2,1.6";
    public const string Sun = "M 8.2,12 A 3.8,3.8 0 1 1 15.8,12 A 3.8,3.8 0 1 1 8.2,12 Z M 12,2.6 V 5 M 12,19 V 21.4 M 2.6,12 H 5 M 19,12 H 21.4 M 5.35,5.35 L 7.05,7.05 M 16.95,16.95 L 18.65,18.65 M 18.65,5.35 L 16.95,7.05 M 7.05,16.95 L 5.35,18.65";
    public const string Moon = "F1 M 19.6,14.6 A 8,8 0 1 1 9.4,4.4 A 6.4,6.4 0 0 0 19.6,14.6 Z";
}

/// <summary>A scaled, recolourable vector icon on a 24x24 grid.</summary>
internal sealed class PanelIcon : Viewbox
{
    private readonly bool _filled;

    public PanelIcon(string data, double size, bool filled, double thickness = 1.8)
    {
        _filled = filled;
        var geometry = Geometry.Parse(data);
        geometry.Freeze();
        Figure = new Path
        {
            Data = geometry,
            StrokeThickness = thickness,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round,
        };
        if (filled)
        {
            Figure.Fill = Brushes.White;
        }
        else
        {
            Figure.Stroke = Brushes.White;
        }

        var canvas = new Canvas { Width = 24, Height = 24 };
        canvas.Children.Add(Figure);
        Width = size;
        Height = size;
        Child = canvas;
        Stretch = Stretch.Uniform;
        HorizontalAlignment = HorizontalAlignment.Left;
        VerticalAlignment = VerticalAlignment.Center;
    }

    public Path Figure { get; }

    public void SetBrush(Brush brush)
    {
        if (_filled)
        {
            Figure.Fill = brush;
        }
        else
        {
            Figure.Stroke = brush;
        }
    }
}

/// <summary>
/// Base class for the custom content of the right-hand menu bar popups. Theme dependent brushes
/// are registered with <see cref="OnTheme"/> so a light/dark switch recolours an open panel too.
/// </summary>
internal abstract class SystemPanel : UserControl
{
    private readonly List<Action<ThemePalette>> _themeActions = [];

    protected SystemPanel(ThemeService theme)
    {
        Theme = theme;
        FontFamily = BarFonts.Ui;
        Focusable = false;
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;
    }

    protected ThemeService Theme { get; }

    /// <summary>Refreshes the panel from a fresh state snapshot (cheap; called about once a second).</summary>
    public abstract void Update(PanelState state);

    public virtual void ApplyTheme(ThemePalette palette)
    {
        foreach (var apply in _themeActions)
        {
            apply(palette);
        }
    }

    protected void OnTheme(Action<ThemePalette> apply)
    {
        _themeActions.Add(apply);
        apply(Theme.Palette);
    }

    /// <summary>Thin divider line that follows the popup separator colour.</summary>
    protected Border CreateSeparator()
    {
        var line = new Border
        {
            Height = 1,
            Margin = new Thickness(12, 5, 12, 5),
            SnapsToDevicePixels = true,
        };
        OnTheme(palette => line.Background = palette.PopupSeparator);
        return line;
    }

    public static bool IsOff(Windows.Devices.Radios.RadioState? state)
        => state is Windows.Devices.Radios.RadioState.Off or Windows.Devices.Radios.RadioState.Disabled;

    public static bool IsOn(Windows.Devices.Radios.RadioState? state)
        => state == Windows.Devices.Radios.RadioState.On;
}

/// <summary>macOS-style pill switch: an accent track and a white thumb that slides across.</summary>
internal sealed class PanelToggle : Grid
{
    private const double TrackWidth = 38;
    private const double TrackHeight = 22;
    private const double ThumbSize = 18;
    private const double Shift = TrackWidth - ThumbSize - 4;

    private readonly Border _track;
    private readonly Ellipse _thumb;
    private readonly TranslateTransform _move = new();
    private ThemePalette _palette;
    private bool _isOn;
    private bool _enabled = true;

    public PanelToggle(ThemeService theme)
    {
        _palette = theme.Palette;
        Width = TrackWidth;
        Height = TrackHeight;
        Background = Brushes.Transparent;
        Cursor = Cursors.Hand;
        VerticalAlignment = VerticalAlignment.Center;
        _track = new Border { Width = TrackWidth, Height = TrackHeight, CornerRadius = new CornerRadius(TrackHeight / 2) };
        _thumb = new Ellipse
        {
            Width = ThumbSize,
            Height = ThumbSize,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(2, 0, 0, 0),
            Fill = _palette.SwitchThumb,
            RenderTransform = _move,
        };
        Children.Add(_track);
        Children.Add(_thumb);
        Paint();
        MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            if (!_enabled)
            {
                return;
            }

            SetOn(!_isOn, animate: true);
            Toggled?.Invoke(_isOn);
        };
    }

    public event Action<bool>? Toggled;

    public bool IsOn => _isOn;

    /// <summary>Sets the visual state without raising <see cref="Toggled"/>.</summary>
    public void SetOn(bool on, bool animate)
    {
        if (_isOn == on)
        {
            return;
        }

        _isOn = on;
        var target = on ? Shift : 0;
        if (animate)
        {
            _move.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(target, TimeSpan.FromMilliseconds(130))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            });
        }
        else
        {
            _move.BeginAnimation(TranslateTransform.XProperty, null);
            _move.X = target;
        }

        Paint();
    }

    public void SetAvailable(bool available)
    {
        _enabled = available;
        IsEnabled = available;
        Opacity = available ? 1 : 0.45;
        Cursor = available ? Cursors.Hand : Cursors.Arrow;
    }

    public void ApplyTheme(ThemePalette palette)
    {
        _palette = palette;
        _thumb.Fill = palette.SwitchThumb;
        Paint();
    }

    private void Paint() => _track.Background = _isOn ? _palette.Accent : _palette.SwitchOff;
}

/// <summary>
/// Horizontal slider for the Control Center: a rounded track, a filled leading part and a round
/// thumb. Supports click-to-jump and dragging, reporting live changes and drag completion.
/// </summary>
internal sealed class PanelSlider : Grid
{
    private const double ThumbSize = 16;
    private const double TrackHeight = 6;

    private readonly Border _track;
    private readonly Border _fill;
    private readonly Ellipse _thumb;
    private ThemePalette _palette;
    private int _value;
    private bool _dragging;

    public PanelSlider(ThemeService theme, int value)
    {
        _palette = theme.Palette;
        _value = Math.Clamp(value, 0, 100);
        Height = 26;
        Background = Brushes.Transparent;
        Cursor = Cursors.Hand;
        VerticalAlignment = VerticalAlignment.Center;

        _track = new Border
        {
            Height = TrackHeight,
            CornerRadius = new CornerRadius(TrackHeight / 2),
            VerticalAlignment = VerticalAlignment.Center,
        };
        _fill = new Border
        {
            Height = TrackHeight,
            CornerRadius = new CornerRadius(TrackHeight / 2),
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        _thumb = new Ellipse
        {
            Width = ThumbSize,
            Height = ThumbSize,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Left,
            Effect = new DropShadowEffect
            {
                BlurRadius = 5,
                ShadowDepth = 1,
                Direction = 270,
                Opacity = 0.3,
                Color = Colors.Black,
            },
        };
        Children.Add(_track);
        Children.Add(_fill);
        Children.Add(_thumb);
        Paint();
        UpdateVisual();
        SizeChanged += (_, _) => UpdateVisual();

        MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            _dragging = true;
            CaptureMouse();
            UpdateFromX(e.GetPosition(this).X, notify: true);
        };
        MouseMove += (_, e) =>
        {
            if (_dragging)
            {
                UpdateFromX(e.GetPosition(this).X, notify: true);
            }
        };
        MouseLeftButtonUp += (_, e) =>
        {
            if (!_dragging)
            {
                return;
            }

            e.Handled = true;
            UpdateFromX(e.GetPosition(this).X, notify: true);
            _dragging = false;
            ReleaseMouseCapture();
            ChangeCompleted?.Invoke(_value);
        };
        LostMouseCapture += (_, _) =>
        {
            if (_dragging)
            {
                _dragging = false;
                ChangeCompleted?.Invoke(_value);
            }
        };
    }

    /// <summary>Raised while the user drags, with the new 0-100 value.</summary>
    public event Action<int>? ValueChanged;

    /// <summary>Raised once the drag ends.</summary>
    public event Action<int>? ChangeCompleted;

    public int Value => _value;

    /// <summary>True while the user holds the mouse button on the slider.</summary>
    public bool IsDragging => _dragging;

    /// <summary>Moves the thumb without raising events (external change or initial sync).</summary>
    public void SetValue(int value)
    {
        value = Math.Clamp(value, 0, 100);
        if (_value == value)
        {
            return;
        }

        _value = value;
        UpdateVisual();
    }

    public void ApplyTheme(ThemePalette palette)
    {
        _palette = palette;
        Paint();
    }

    private void UpdateFromX(double x, bool notify)
    {
        var usable = Math.Max(1, ActualWidth - ThumbSize);
        var value = Math.Clamp((int)Math.Round((x - (ThumbSize / 2)) / usable * 100), 0, 100);
        if (value == _value)
        {
            return;
        }

        _value = value;
        UpdateVisual();
        if (notify)
        {
            ValueChanged?.Invoke(value);
        }
    }

    private void Paint()
    {
        _track.Background = _palette.Track;
        _fill.Background = _palette.TextPrimary;
        _thumb.Fill = _palette.SwitchThumb;
    }

    private void UpdateVisual()
    {
        var width = ActualWidth;
        if (double.IsNaN(width) || width <= ThumbSize)
        {
            return;
        }

        var usable = width - ThumbSize;
        var left = usable * _value / 100.0;
        _thumb.Margin = new Thickness(left, 0, 0, 0);
        _fill.Width = Math.Min(width, left + (ThumbSize / 2));
    }
}

/// <summary>Rounded Control Center tile with hover feedback and an optional click action.</summary>
internal sealed class PanelTile : Border
{
    private readonly Action? _onClick;
    private ThemePalette _palette;
    private bool _hover;

    public PanelTile(ThemeService theme, double width, double height, Action? onClick)
    {
        _palette = theme.Palette;
        _onClick = onClick;
        Width = width;
        Height = height;
        CornerRadius = new CornerRadius(14);
        Padding = new Thickness(10, 8, 10, 9);
        Background = _palette.TileBackground;
        Cursor = onClick is not null ? Cursors.Hand : Cursors.Arrow;
        MouseEnter += (_, _) =>
        {
            _hover = true;
            Paint();
        };
        MouseLeave += (_, _) =>
        {
            _hover = false;
            Paint();
        };
        MouseLeftButtonUp += (_, e) =>
        {
            if (_onClick is null)
            {
                return;
            }

            e.Handled = true;
            _onClick();
        };
    }

    public void ApplyTheme(ThemePalette palette)
    {
        _palette = palette;
        Paint();
    }

    private void Paint() => Background = _hover ? _palette.TileHover : _palette.TileBackground;
}

/// <summary>Small accent-coloured footer link, like the links at the bottom of macOS panels.</summary>
internal sealed class PanelLink : Border
{
    private readonly TextBlock _label;
    private ThemePalette _palette;

    public PanelLink(ThemeService theme, string text, Action onClick)
    {
        _palette = theme.Palette;
        Padding = new Thickness(14, 8, 14, 9);
        Background = Brushes.Transparent;
        Cursor = Cursors.Hand;
        _label = new TextBlock
        {
            Text = text,
            FontFamily = BarFonts.Ui,
            FontSize = 12.5,
            FontWeight = FontWeights.Medium,
            Foreground = _palette.Accent,
        };
        Child = _label;
        MouseEnter += (_, _) => _label.TextDecorations = TextDecorations.Underline;
        MouseLeave += (_, _) => _label.TextDecorations = null;
        MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            onClick();
        };
    }

    public void ApplyTheme(ThemePalette palette)
    {
        _palette = palette;
        _label.Foreground = palette.Accent;
    }
}

/// <summary>Battery icon (25x14 grid) with a proportional fill or a charging bolt.</summary>
internal sealed class BatteryGlyph : Viewbox
{
    private readonly Border _fill;
    private readonly Path _shell;
    private readonly Path _cap;
    private readonly Path _bolt;
    private ThemePalette _palette;
    private int _percent;
    private bool _charging;
    private bool _hasBattery;

    public BatteryGlyph(ThemeService theme, double width, double height)
    {
        _palette = theme.Palette;
        var canvas = new Canvas { Width = 25, Height = 14 };
        _shell = new Path
        {
            Data = Geometry.Parse("M 3,1 H 19 A 2.5,2.5 0 0 1 21.5,3.5 V 10.5 A 2.5,2.5 0 0 1 19,13 H 3 A 2.5,2.5 0 0 1 0.5,10.5 V 3.5 A 2.5,2.5 0 0 1 3,1 Z"),
            StrokeThickness = 1.25,
            StrokeLineJoin = PenLineJoin.Round,
            Fill = Brushes.Transparent,
        };
        _cap = new Path { Data = Geometry.Parse("F1 M 22.7,4.7 C 23.8,5.1 24.2,5.7 24.2,7 C 24.2,8.3 23.8,8.9 22.7,9.3 Z") };
        _fill = new Border { Width = 17, Height = 8, CornerRadius = new CornerRadius(2.2) };
        Canvas.SetLeft(_fill, 2.5);
        Canvas.SetTop(_fill, 3);
        _bolt = new Path
        {
            Data = Geometry.Parse(PanelIcons.BatteryBolt),
            Width = 11,
            Height = 10,
            Stretch = Stretch.Uniform,
        };
        Canvas.SetLeft(_bolt, 6.5);
        Canvas.SetTop(_bolt, 2);
        canvas.Children.Add(_shell);
        canvas.Children.Add(_cap);
        canvas.Children.Add(_fill);
        canvas.Children.Add(_bolt);
        Width = width;
        Height = height;
        Child = canvas;
        Stretch = Stretch.Uniform;
        HorizontalAlignment = HorizontalAlignment.Left;
        VerticalAlignment = VerticalAlignment.Center;
        Paint();
    }

    public void SetState(int percent, bool charging, bool hasBattery)
    {
        _percent = percent;
        _charging = charging;
        _hasBattery = hasBattery;
        Paint();
    }

    public void ApplyTheme(ThemePalette palette)
    {
        _palette = palette;
        Paint();
    }

    private void Paint()
    {
        var percent = Math.Clamp(_percent, 0, 100);
        var low = _hasBattery && _percent >= 0 && percent <= 10 && !_charging;
        var brush = low ? _palette.Danger : _palette.TextPrimary;
        _shell.Stroke = brush;
        _cap.Fill = brush;
        _bolt.Fill = brush;
        _fill.Background = brush;
        _fill.Visibility = _hasBattery && !_charging ? Visibility.Visible : Visibility.Collapsed;
        _bolt.Visibility = _hasBattery && _charging ? Visibility.Visible : Visibility.Collapsed;
        _fill.Width = Math.Max(1.6, 17.0 * percent / 100.0);
        Opacity = _hasBattery ? 1 : 0.45;
    }
}

/// <summary>Speaker icon with sound waves or a mute cross.</summary>
internal sealed class SpeakerGlyph : Viewbox
{
    private readonly Path _speaker;
    private readonly Path _waves;
    private readonly Path _mute;

    public SpeakerGlyph(double size)
    {
        var canvas = new Canvas { Width = 24, Height = 24 };
        _speaker = new Path { Data = Geometry.Parse(PanelIcons.Speaker), Fill = Brushes.White };
        _waves = new Path
        {
            Data = Geometry.Parse(PanelIcons.SpeakerWaves),
            Stroke = Brushes.White,
            StrokeThickness = 1.9,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round,
        };
        _mute = new Path
        {
            Data = Geometry.Parse(PanelIcons.SpeakerMute),
            Stroke = Brushes.White,
            StrokeThickness = 1.9,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round,
            Visibility = Visibility.Collapsed,
        };
        canvas.Children.Add(_speaker);
        canvas.Children.Add(_waves);
        canvas.Children.Add(_mute);
        Width = size;
        Height = size;
        Child = canvas;
        Stretch = Stretch.Uniform;
        HorizontalAlignment = HorizontalAlignment.Left;
        VerticalAlignment = VerticalAlignment.Center;
    }

    public void SetMuted(bool muted)
    {
        _waves.Visibility = muted ? Visibility.Collapsed : Visibility.Visible;
        _mute.Visibility = muted ? Visibility.Visible : Visibility.Collapsed;
    }

    public void SetBrush(Brush brush)
    {
        _speaker.Fill = brush;
        _waves.Stroke = brush;
        _mute.Stroke = brush;
    }
}

/// <summary>Small helpers shared by the panels.</summary>
internal static class PanelUi
{
    public static TextBlock Text(string text, double size, FontWeight weight, Brush brush, double? width = null)
    {
        var block = new TextBlock
        {
            Text = text,
            FontFamily = BarFonts.Ui,
            FontSize = size,
            FontWeight = weight,
            Foreground = brush,
            VerticalAlignment = VerticalAlignment.Center,
        };
        if (width is double w)
        {
            block.Width = w;
            block.TextTrimming = TextTrimming.CharacterEllipsis;
        }

        return block;
    }
}
