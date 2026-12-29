using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using Harbor.Core;

namespace Harbor.App.Controls;

/// <summary>
/// Harbor's Living Orb: a small liquid-glass sphere drawn entirely with WPF vectors (no bitmaps,
/// blur effects or extra libraries). A throttled render-priority timer advances a calm breathing
/// and liquid-flow phase; gradients and a few translucent blobs give depth, a soft glow and a glass
/// highlight. Hovering grows the orb, clicking adds a brief pulse, and the orb dims when Harbor's
/// desktop mode is inactive. Animation pauses when the element is not visible and falls back to a
/// single still frame when Windows' animation effects (reduced motion) are turned off.
/// </summary>
public sealed class HarborLivingOrb : FrameworkElement
{
    // The liquid/breathing motion is slow, so a calm 15 fps idle cadence stays smooth while
    // keeping the software-composited layered menu bar's repaint cost low. Hover, press and the
    // click pulse run at ~30 fps for a responsive feel.
    private const double IdleFrameMs = 66;
    private const double HoverFrameMs = 33;
    private const double InactiveFrameMs = 80;
    private const double HoverRate = 10.0;
    private const double PressRate = 26.0;
    private const double ActiveRate = 5.5;
    private const double PulseDecayRate = 7.0;

    public static readonly DependencyProperty IsHoveredProperty = DependencyProperty.Register(
        nameof(IsHovered),
        typeof(bool),
        typeof(HarborLivingOrb),
        new FrameworkPropertyMetadata(false, OnVisualStateChanged));

    public static readonly DependencyProperty IsPressedProperty = DependencyProperty.Register(
        nameof(IsPressed),
        typeof(bool),
        typeof(HarborLivingOrb),
        new FrameworkPropertyMetadata(false, OnVisualStateChanged));

    public static readonly DependencyProperty IsActiveProperty = DependencyProperty.Register(
        nameof(IsActive),
        typeof(bool),
        typeof(HarborLivingOrb),
        new FrameworkPropertyMetadata(true, OnVisualStateChanged));

    public static readonly DependencyProperty IsLightThemeProperty = DependencyProperty.Register(
        nameof(IsLightTheme),
        typeof(bool),
        typeof(HarborLivingOrb),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    private static readonly Brush BaseBrush = BuildBaseBrush();
    private static readonly Brush InnerShadowBrush = BuildInnerShadowBrush();
    private static readonly Brush GlowDarkBrush = BuildGlowBrush(Color.FromRgb(0x55, 0xDC, 0xFF));
    private static readonly Brush GlowLightBrush = BuildGlowBrush(Color.FromRgb(0x2F, 0x9E, 0xFF));
    private static readonly Brush CyanBlobBrush = BuildBlobBrush(Color.FromRgb(0x5C, 0xE6, 0xFF));
    private static readonly Brush BlueBlobBrush = BuildBlobBrush(Color.FromRgb(0x2C, 0x7A, 0xFF));
    private static readonly Brush AquaBlobBrush = BuildBlobBrush(Color.FromRgb(0x5D, 0xF5, 0xDE));
    private static readonly Brush HighlightBrush = BuildHighlightBrush();
    private static readonly Brush SpecularBrush = FrozenSolid(Color.FromArgb(0xFF, 0xFF, 0xFF, 0xFF));
    private static readonly Brush DimBrush = FrozenSolid(Color.FromRgb(0x03, 0x10, 0x33));
    private static readonly Brush StreamBrush = BuildStreamBrush();
    private static readonly Brush RimBrush = BuildRimBrush();

    private readonly DispatcherTimer _timer;
    private readonly Stopwatch _clock = new();
    private Pen _streamPenA;
    private Pen _streamPenB;
    private Pen _rimPen;

    private double _phase;
    private double _hover;
    private double _press;
    private double _active = 1.0;
    private double _pulse;
    private double _unit = 1.0;
    private TimeSpan _lastTick;
    private double _timerIntervalMs;
    private bool _loaded;
    private bool _motionEnabled;

    public HarborLivingOrb()
    {
        Focusable = false;
        IsHitTestVisible = false;
        SnapsToDevicePixels = false;

        _unit = 1.0;
        _streamPenA = MakeFrozenPen(StreamBrush, 1.35);
        _streamPenB = MakeFrozenPen(StreamBrush, 0.75);
        _rimPen = MakeFrozenPen(RimBrush, 0.95);

        _motionEnabled = ReadMotionEnabled();
        _timer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(IdleFrameMs),
        };
        _timer.Tick += OnTick;

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        IsVisibleChanged += OnIsVisibleChanged;
    }

    public bool IsHovered
    {
        get => (bool)GetValue(IsHoveredProperty);
        set => SetValue(IsHoveredProperty, value);
    }

    public bool IsPressed
    {
        get => (bool)GetValue(IsPressedProperty);
        set => SetValue(IsPressedProperty, value);
    }

    /// <summary>True while Harbor is actively managing the desktop (desktop mode on); false dims the orb.</summary>
    public bool IsActive
    {
        get => (bool)GetValue(IsActiveProperty);
        set => SetValue(IsActiveProperty, value);
    }

    public bool IsLightTheme
    {
        get => (bool)GetValue(IsLightThemeProperty);
        set => SetValue(IsLightThemeProperty, value);
    }

    /// <summary>A brief glow/scale pulse when the orb is clicked, using the running animation timer.</summary>
    public void Pulse()
    {
        if (!_motionEnabled || !_loaded || !IsVisible)
        {
            return;
        }

        _pulse = 1.0;
        EnsureTimer();
    }

    /// <summary>
    /// Re-reads the Windows reduced-motion/high-contrast preferences. WPF's
    /// <see cref="SystemParameters.ClientAreaAnimation"/> cache does not refresh when the setting
    /// changes while Harbor is running, so callers notify the orb on WM_SETTINGCHANGE.
    /// </summary>
    public void RefreshMotionPreference()
    {
        if (!_loaded)
        {
            return;
        }

        ApplyMotionPreference();
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsInfinity(availableSize.Width) ? 24 : Math.Min(24, availableSize.Width);
        var height = double.IsInfinity(availableSize.Height) ? 24 : Math.Min(24, availableSize.Height);
        return new Size(Math.Max(0, width), Math.Max(0, height));
    }

    protected override void OnRender(DrawingContext dc)
    {
        var width = ActualWidth;
        var height = ActualHeight;
        if (width <= 0 || height <= 0 || double.IsNaN(width) || double.IsNaN(height))
        {
            return;
        }

        var unit = Math.Min(width, height) / 24.0;
        var center = new Point(width / 2.0, height / 2.0);
        var radius = OrbRadius * unit;
        if (Math.Abs(unit - _unit) > 0.0001)
        {
            _unit = unit;
            _streamPenA = MakeFrozenPen(StreamBrush, 1.35 * unit);
            _streamPenB = MakeFrozenPen(StreamBrush, 0.75 * unit);
            _rimPen = MakeFrozenPen(RimBrush, 0.95 * unit);
        }

        var time = _motionEnabled ? _phase : OrbMotion.StaticTime;
        var breath = OrbMotion.Breath(time);
        var hover = Math.Clamp(_hover, 0.0, 1.0);
        var press = Math.Clamp(_press, 0.0, 1.0);
        var active = Math.Clamp(_active, 0.0, 1.0);
        var pulse = Math.Max(0.0, _pulse);
        var scale = OrbMotion.Scale(hover, press, pulse);

        dc.PushTransform(new ScaleTransform(scale, scale, center.X, center.Y));

        // Outer glow: a radial gradient ellipse, no blur effect. It starts just under the sphere's
        // edge and fades out quickly so the orb never looks neon.
        var glow = OrbMotion.Glow(time, hover, active, pulse);
        var glowRadius = radius * (1.30 + 0.045 * (breath - 0.5) + 0.10 * hover + 0.02 * pulse);
        if (glow > 0.004)
        {
            dc.PushOpacity(Math.Clamp(glow * (IsLightTheme ? 0.86 : 1.0), 0.0, 0.92));
            dc.DrawEllipse(IsLightTheme ? GlowLightBrush : GlowDarkBrush, null, center, glowRadius, glowRadius);
            dc.Pop();
        }

        // Base sphere: off-centre lighting from the upper left into deep navy at the rim.
        dc.DrawEllipse(BaseBrush, null, center, radius, radius);
        dc.PushClip(new EllipseGeometry(center, radius, radius));

        dc.DrawEllipse(InnerShadowBrush, null, center, radius, radius);

        // Internal liquid: three soft translucent blobs drifting on different slow orbits. Their
        // edges are gradients rather than filters, which keeps the cost tiny at this size.
        var flowAmplitude = OrbMotion.FlowAmplitude(hover);
        var brightness = OrbMotion.Brightness(active);
        DrawBlob(dc, 0, center, radius, time, flowAmplitude, hover, active, breath, brightness, CyanBlobBrush, 0.60, 0.14, 0.52, 0.80, 0.64, -18.0, 6.0);
        DrawBlob(dc, 1, center, radius, time, flowAmplitude, hover, active, breath, brightness, BlueBlobBrush, 0.52, 0.10, -0.43, 0.72, 0.84, 34.0, -5.0);
        DrawBlob(dc, 2, center, radius, time, flowAmplitude, hover, active, breath, brightness, AquaBlobBrush, 0.42, 0.12, 0.31, 0.48, 0.56, 10.0, 7.0);

        // Two slow luminous streams flowing across the sphere.
        var streamOpacity = OrbMotion.BandOpacity(hover, active);
        var phase = time * 0.82;
        if (streamOpacity > 0.004)
        {
            dc.PushOpacity(streamOpacity);
            dc.DrawGeometry(null, _streamPenA, BuildStream(center, radius, phase, 0, 0.16, 0.18));
            dc.Pop();
            dc.PushOpacity(streamOpacity * 0.62);
            dc.DrawGeometry(null, _streamPenB, BuildStream(center, radius, phase + 2.2, 1, -0.26, 0.17));
            dc.Pop();
        }

        // Soft glass reflection plus a tiny crisp specular glint.
        var highlight = Math.Clamp((0.86 + 0.06 * breath + 0.06 * hover) * (0.42 + 0.58 * active), 0.0, 1.0);
        var highlightCenter = new Point(center.X - 0.30 * radius, center.Y - 0.42 * radius);
        dc.PushOpacity(highlight);
        dc.PushTransform(new RotateTransform(-32.0, highlightCenter.X, highlightCenter.Y));
        dc.DrawEllipse(HighlightBrush, null, highlightCenter, 0.50 * radius, 0.29 * radius);
        dc.Pop();
        dc.Pop();

        dc.PushOpacity(Math.Clamp((0.82 + 0.12 * hover) * (0.45 + 0.55 * active), 0.0, 1.0));
        dc.DrawEllipse(SpecularBrush, null, new Point(center.X - 0.43 * radius, center.Y - 0.46 * radius), 0.13 * radius, 0.13 * radius);
        dc.Pop();

        // Inactive state: a dark navy wash inside the sphere, and a dimmer glow outside it.
        var dim = OrbMotion.Dim(active);
        if (dim > 0.002)
        {
            dc.PushOpacity(dim);
            dc.DrawEllipse(DimBrush, null, center, radius, radius);
            dc.Pop();
        }

        dc.Pop();

        // Luminous glass rim, brighter at the top-left and catching cyan light bottom-right.
        var rimOpacity = Math.Clamp((0.52 + 0.48 * active) * (0.90 + 0.10 * hover), 0.0, 1.0);
        dc.PushOpacity(rimOpacity);
        dc.DrawEllipse(null, _rimPen, center, Math.Max(0.0, radius - 0.32 * unit), Math.Max(0.0, radius - 0.32 * unit));
        dc.Pop();

        dc.Pop();
    }

    private const double OrbRadius = 9.15;

    private static void DrawBlob(
        DrawingContext dc,
        int index,
        Point center,
        double radius,
        double time,
        double amplitude,
        double hover,
        double active,
        double breath,
        double brightness,
        Brush brush,
        double baseOpacity,
        double hoverLift,
        double speed,
        double rx,
        double ry,
        double rotationOffset,
        double rotationSpeed)
    {
        var angle = time * speed + index * 1.7 + 0.4;
        var orbit = amplitude * (index == 2 ? 1.15 : (index == 1 ? 0.88 : 1.0));
        var blobCenter = new Point(
            center.X + radius * orbit * Math.Cos(angle),
            center.Y + radius * orbit * Math.Sin(angle) * 0.86);
        var rotation = rotationOffset + time * rotationSpeed;
        var opacity = (baseOpacity + 0.06 * breath + hoverLift * Math.Clamp(hover, 0.0, 1.0)) * brightness;
        dc.PushOpacity(Math.Clamp(opacity, 0.0, 1.0));
        dc.PushTransform(new RotateTransform(rotation, blobCenter.X, blobCenter.Y));
        dc.DrawEllipse(brush, null, blobCenter, radius * rx, radius * ry);
        dc.Pop();
        dc.Pop();
    }

    private static Geometry BuildStream(Point center, double radius, double phase, int variant, double offset, double swing)
    {
        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            if (variant == 0)
            {
                var start = new Point(center.X - 1.06 * radius, center.Y + radius * (offset + swing * Math.Sin(phase)));
                var c1 = new Point(center.X - 0.38 * radius, center.Y + radius * (-0.22 + 0.32 * Math.Sin(phase + 0.9)));
                var c2 = new Point(center.X + 0.26 * radius, center.Y + radius * (0.42 + 0.30 * Math.Sin(phase + 2.1)));
                var end = new Point(center.X + 1.06 * radius, center.Y + radius * (offset - 0.04 + swing * Math.Sin(phase + 3.0)));
                ctx.BeginFigure(start, isFilled: false, isClosed: false);
                ctx.BezierTo(c1, c2, end, isStroked: true, isSmoothJoin: true);
            }
            else
            {
                var start = new Point(center.X - 1.06 * radius, center.Y + radius * (offset + swing * Math.Sin(phase)));
                var c1 = new Point(center.X - 0.35 * radius, center.Y + radius * (0.10 + 0.30 * Math.Sin(phase + 0.8)));
                var c2 = new Point(center.X + 0.30 * radius, center.Y + radius * (-0.34 + 0.32 * Math.Sin(phase + 2.0)));
                var end = new Point(center.X + 1.06 * radius, center.Y + radius * (offset + 0.05 + swing * Math.Sin(phase + 3.1)));
                ctx.BeginFigure(start, isFilled: false, isClosed: false);
                ctx.BezierTo(c1, c2, end, isStroked: true, isSmoothJoin: true);
            }
        }

        geometry.Freeze();
        return geometry;
    }

    private static Pen MakeFrozenPen(Brush brush, double thickness)
    {
        var pen = new Pen(brush, thickness)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round,
            LineJoin = PenLineJoin.Round,
        };
        pen.Freeze();
        return pen;
    }

    private static Brush BuildBaseBrush()
    {
        var brush = new RadialGradientBrush
        {
            MappingMode = BrushMappingMode.RelativeToBoundingBox,
            Center = new Point(0.5, 0.5),
            GradientOrigin = new Point(0.34, 0.28),
            RadiusX = 0.68,
            RadiusY = 0.68,
        };
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0xFF, 0x9B, 0xEA, 0xFF), 0.0));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0xFF, 0x38, 0xC6, 0xFF), 0.22));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0xFF, 0x16, 0x7D, 0xFF), 0.48));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0xFF, 0x0B, 0x42, 0xC8), 0.74));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0xFF, 0x07, 0x24, 0x73), 0.92));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0xFF, 0x04, 0x14, 0x46), 1.0));
        brush.Freeze();
        return brush;
    }

    private static Brush BuildInnerShadowBrush()
    {
        var brush = new RadialGradientBrush
        {
            MappingMode = BrushMappingMode.RelativeToBoundingBox,
            Center = new Point(0.5, 0.5),
            GradientOrigin = new Point(0.5, 0.5),
            RadiusX = 0.5,
            RadiusY = 0.5,
        };
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0x00, 0x03, 0x12, 0x42), 0.0));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0x00, 0x03, 0x12, 0x42), 0.68));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0xA0, 0x02, 0x0E, 0x38), 1.0));
        brush.Freeze();
        return brush;
    }

    private static Brush BuildGlowBrush(Color color)
    {
        var brush = new RadialGradientBrush
        {
            MappingMode = BrushMappingMode.RelativeToBoundingBox,
            Center = new Point(0.5, 0.5),
            GradientOrigin = new Point(0.5, 0.5),
            RadiusX = 0.5,
            RadiusY = 0.5,
        };
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0x00, color.R, color.G, color.B), 0.0));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0x00, color.R, color.G, color.B), 0.55));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0xA8, color.R, color.G, color.B), 0.67));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0xFF, color.R, color.G, color.B), 0.76));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0x4D, color.R, color.G, color.B), 0.88));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0x00, color.R, color.G, color.B), 1.0));
        brush.Freeze();
        return brush;
    }

    private static Brush BuildBlobBrush(Color color)
    {
        var brush = new RadialGradientBrush
        {
            MappingMode = BrushMappingMode.RelativeToBoundingBox,
            Center = new Point(0.5, 0.5),
            GradientOrigin = new Point(0.5, 0.5),
            RadiusX = 0.5,
            RadiusY = 0.5,
        };
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0xFF, color.R, color.G, color.B), 0.0));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0x85, color.R, color.G, color.B), 0.52));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0x26, color.R, color.G, color.B), 0.84));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0x00, color.R, color.G, color.B), 1.0));
        brush.Freeze();
        return brush;
    }

    private static Brush BuildHighlightBrush()
    {
        var brush = new RadialGradientBrush
        {
            MappingMode = BrushMappingMode.RelativeToBoundingBox,
            Center = new Point(0.5, 0.5),
            GradientOrigin = new Point(0.46, 0.42),
            RadiusX = 0.52,
            RadiusY = 0.52,
        };
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0xF2, 0xFF, 0xFF, 0xFF), 0.0));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0x73, 0xFF, 0xFF, 0xFF), 0.52));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0x00, 0xFF, 0xFF, 0xFF), 1.0));
        brush.Freeze();
        return brush;
    }

    private static Brush BuildStreamBrush()
    {
        var brush = new LinearGradientBrush
        {
            MappingMode = BrushMappingMode.RelativeToBoundingBox,
            StartPoint = new Point(0.0, 0.5),
            EndPoint = new Point(1.0, 0.5),
        };
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0x00, 0x56, 0xE2, 0xFF), 0.0));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0xB8, 0x56, 0xE2, 0xFF), 0.18));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0xF2, 0xD7, 0xFA, 0xFF), 0.42));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0xCC, 0x5B, 0xF5, 0xDD), 0.62));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0xA0, 0x2B, 0x7B, 0xFF), 0.82));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0x00, 0x2B, 0x7B, 0xFF), 1.0));
        brush.Freeze();
        return brush;
    }

    private static Brush BuildRimBrush()
    {
        var brush = new LinearGradientBrush
        {
            MappingMode = BrushMappingMode.RelativeToBoundingBox,
            StartPoint = new Point(0.12, 0.04),
            EndPoint = new Point(0.88, 0.96),
        };
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0xE6, 0xFF, 0xFF, 0xFF), 0.0));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0x8C, 0xB8, 0xF2, 0xFF), 0.26));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0x33, 0x2B, 0x7B, 0xFF), 0.58));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0x8C, 0x55, 0xE2, 0xFF), 0.83));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0xD9, 0x6B, 0xF5, 0xE8), 1.0));
        brush.Freeze();
        return brush;
    }

    private static Brush FrozenSolid(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private const uint SpiGetClientAreaAnimation = 0x1042;

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SystemParametersInfo(uint uiAction, uint uiParam, out int pvParam, uint fWinIni);

    private static bool ReadMotionEnabled()
    {
        // Read the live SPI value as well: WPF's SystemParameters.ClientAreaAnimation is cached for
        // the life of the process, while the OS setting can change at any time (Settings > Accessibility).
        var animations = SystemParameters.ClientAreaAnimation;
        if (SystemParametersInfo(SpiGetClientAreaAnimation, 0, out var enabled, 0))
        {
            animations = enabled != 0;
        }

        return animations && !SystemParameters.HighContrast;
    }

    private static void OnVisualStateChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        => ((HarborLivingOrb)d).OnExternalStateChanged();

    private void OnExternalStateChanged()
    {
        if (!_motionEnabled || !_loaded || !IsVisible)
        {
            SnapStates();
            InvalidateVisual();
            return;
        }

        EnsureTimer();
    }

    private void SnapStates()
    {
        _hover = IsHovered ? 1.0 : 0.0;
        _press = IsPressed ? 1.0 : 0.0;
        _active = IsActive ? 1.0 : 0.0;
        _pulse = 0.0;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _loaded = true;
        _motionEnabled = ReadMotionEnabled();
        SystemParameters.StaticPropertyChanged += OnSystemParametersChanged;
        _clock.Restart();
        _lastTick = TimeSpan.Zero;
        if (!_motionEnabled)
        {
            StopTimer();
            SnapStates();
        }
        else
        {
            EnsureTimer();
        }

        InvalidateVisual();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        _loaded = false;
        StopTimer();
        SystemParameters.StaticPropertyChanged -= OnSystemParametersChanged;
    }

    private void OnIsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (IsVisible && _loaded)
        {
            if (_motionEnabled)
            {
                EnsureTimer();
            }
            else
            {
                SnapStates();
                InvalidateVisual();
            }
        }
        else
        {
            StopTimer();
            if (!_motionEnabled)
            {
                SnapStates();
                InvalidateVisual();
            }
        }
    }

    private void OnSystemParametersChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!string.IsNullOrEmpty(e.PropertyName)
            && !e.PropertyName.Equals(nameof(SystemParameters.ClientAreaAnimation), StringComparison.Ordinal)
            && !e.PropertyName.Equals(nameof(SystemParameters.HighContrast), StringComparison.Ordinal))
        {
            return;
        }

        Dispatcher.BeginInvoke(ApplyMotionPreference);
    }

    private void ApplyMotionPreference()
    {
        if (!_loaded)
        {
            return;
        }

        var enabled = ReadMotionEnabled();
        if (enabled == _motionEnabled)
        {
            return;
        }

        _motionEnabled = enabled;
        if (!enabled)
        {
            StopTimer();
            SnapStates();
        }
        else
        {
            _clock.Restart();
            _lastTick = TimeSpan.Zero;
            EnsureTimer();
        }

        InvalidateVisual();
    }

    private void EnsureTimer()
    {
        if (!_loaded || !IsVisible || !_motionEnabled)
        {
            StopTimer();
            return;
        }

        var interval = DesiredIntervalMs();
        if (!_clock.IsRunning)
        {
            _clock.Restart();
            _lastTick = TimeSpan.Zero;
        }

        if (!_timer.IsEnabled)
        {
            _timerIntervalMs = interval;
            _timer.Interval = TimeSpan.FromMilliseconds(interval);
            _timer.Start();
        }
        else if (Math.Abs(interval - _timerIntervalMs) > 0.01)
        {
            _timerIntervalMs = interval;
            _timer.Interval = TimeSpan.FromMilliseconds(interval);
        }
    }

    private void StopTimer()
    {
        _timer.Stop();
        _timerIntervalMs = 0;
        _clock.Stop();
    }

    private double DesiredIntervalMs()
    {
        var transitioning = IsHovered || IsPressed || _pulse > 0.01
            || (_hover > 0.001 && _hover < 0.999)
            || (_press > 0.001 && _press < 0.999)
            || (_active > 0.001 && _active < 0.999);
        return transitioning ? HoverFrameMs : (IsActive ? IdleFrameMs : InactiveFrameMs);
    }

    private void OnTick(object? sender, EventArgs e)
    {
        if (!_motionEnabled || !_loaded || !IsVisible)
        {
            StopTimer();
            return;
        }

        var now = _clock.Elapsed;
        var delta = _lastTick == TimeSpan.Zero
            ? 1.0 / 60.0
            : Math.Clamp((now - _lastTick).TotalSeconds, 0.001, 0.10);
        _lastTick = now;

        var hoverTarget = IsHovered ? 1.0 : 0.0;
        var pressTarget = IsPressed ? 1.0 : 0.0;
        var activeTarget = IsActive ? 1.0 : 0.0;

        _hover = DockMotion.Step(_hover, hoverTarget, delta, HoverRate);
        if (DockMotion.IsSettled(_hover, hoverTarget))
        {
            _hover = hoverTarget;
        }

        _press = DockMotion.Step(_press, pressTarget, delta, PressRate);
        if (DockMotion.IsSettled(_press, pressTarget))
        {
            _press = pressTarget;
        }

        _active = DockMotion.Step(_active, activeTarget, delta, ActiveRate);
        if (DockMotion.IsSettled(_active, activeTarget))
        {
            _active = activeTarget;
        }

        _pulse *= Math.Exp(-PulseDecayRate * delta);
        if (_pulse < 0.003)
        {
            _pulse = 0.0;
        }

        _phase += delta * OrbMotion.FlowSpeed(_hover);
        InvalidateVisual();

        var interval = DesiredIntervalMs();
        if (Math.Abs(interval - _timerIntervalMs) > 0.01)
        {
            _timerIntervalMs = interval;
            _timer.Interval = TimeSpan.FromMilliseconds(interval);
        }
    }
}
