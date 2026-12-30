using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using Harbor.Core;

namespace Harbor.App.Controls;

/// <summary>
/// Harbor's mark: a dark rounded-square tile holding a glowing liquid orb drawn entirely with WPF
/// vectors (no bitmaps, blur effects or extra libraries). A throttled render-priority timer advances
/// a calm flowing liquid phase; luminous cyan ribbons undulate around the sphere and bright teal
/// hotspots drift along them. Hovering grows the mark, clicking adds a brief pulse, and it dims when
/// Harbor's desktop mode is inactive. Animation pauses when the element is not visible and falls
/// back to a single still frame when Windows' animation effects (reduced motion) are turned off.
/// </summary>
public sealed class HarborLivingOrb : FrameworkElement
{
    // The liquid motion is calm, so a slow 15 fps idle cadence stays smooth while keeping the
    // software-composited layered menu bar's repaint cost low. Hover, press and the click pulse run
    // at ~30 fps for a responsive feel.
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

    private static readonly Brush TileBrush = BuildTileBrush();
    private static readonly Pen TileBorderPen = BuildTileBorderPen();
    private static readonly Brush GlowBrush = BuildGlowBrush(Color.FromRgb(0x2B, 0xE8, 0xEE));
    private static readonly Brush SphereBrush = BuildSphereBrush();
    private static readonly Pen RimPen = BuildRimPen();
    private static readonly Brush HotspotBrush = BuildHotspotBrush();
    private static readonly Brush DimBrush = FrozenSolid(Color.FromArgb(0x66, 0x02, 0x0B, 0x11));
    private static readonly Brush HaloBrush = FrozenSolid(Color.FromArgb(0x30, 0x2B, 0xE8, 0xEE));

    private readonly DispatcherTimer _timer;
    private readonly Stopwatch _clock = new();

    private double _phase;
    private double _hover;
    private double _press;
    private double _active = 1.0;
    private double _pulse;
    private TimeSpan _lastTick;
    private double _timerIntervalMs;
    private bool _loaded;
    private bool _motionEnabled;

    public HarborLivingOrb()
    {
        Focusable = false;
        IsHitTestVisible = false;
        SnapsToDevicePixels = false;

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

    /// <summary>True while Harbor is actively managing the desktop (desktop mode on); false dims the mark.</summary>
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

    /// <summary>A brief glow/scale pulse when the mark is clicked, using the running animation timer.</summary>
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
    /// changes while Harbor is running, so callers notify the mark on WM_SETTINGCHANGE.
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
        var width = double.IsInfinity(availableSize.Width) ? 24 : availableSize.Width;
        var height = double.IsInfinity(availableSize.Height) ? 24 : availableSize.Height;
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
        var center = new Point(width / 2.0, height / 2.0 + 0.35 * unit);
        var radius = 9.45 * unit;

        var time = _motionEnabled ? _phase : OrbMotion.StaticTime;
        var breath = OrbMotion.Breath(time);
        var hover = Math.Clamp(_hover, 0.0, 1.0);
        var press = Math.Clamp(_press, 0.0, 1.0);
        var active = Math.Clamp(_active, 0.0, 1.0);
        var pulse = Math.Max(0.0, _pulse);
        var scale = OrbMotion.Scale(hover, press, pulse);

        dc.PushTransform(new ScaleTransform(scale, scale, center.X, center.Y));

        // Dark rounded-square app tile, the mark's signature silhouette.
        var tile = new Rect(0.3 * unit, 0.3 * unit, width - 0.6 * unit, height - 0.6 * unit);
        var tileRadius = 5.4 * unit;
        dc.DrawRoundedRectangle(TileBrush, TileBorderPen, tile, tileRadius, tileRadius);

        // Soft teal glow behind the sphere.
        var glow = OrbMotion.Glow(time, hover, active, pulse);
        var glowRadius = radius * (1.16 + 0.03 * (breath - 0.5) + 0.08 * hover + 0.02 * pulse);
        if (glow > 0.004)
        {
            dc.PushOpacity(Math.Clamp(glow * (IsLightTheme ? 0.80 : 1.0), 0.0, 0.90));
            dc.DrawEllipse(GlowBrush, null, center, glowRadius, glowRadius);
            dc.Pop();
        }

        // Deep navy sphere.
        dc.DrawEllipse(SphereBrush, null, center, radius, radius);
        dc.PushClip(new EllipseGeometry(center, radius, radius));

        var brightness = 0.52 + 0.48 * active;
        var flow = 1.0 + 0.30 * hover;
        var t = time * flow;
        var ribbonBrush = BuildRibbonBrush(t, brightness);
        var dimRibbonBrush = BuildDimRibbonBrush(t, brightness);

        // Slow rocking of the liquid body so the mark feels alive without ever looking busy.
        var rock = 5.0 * Math.Sin(t * 0.42);
        dc.PushTransform(new RotateTransform(rock, center.X, center.Y));

        // Ribbon 1: sweeps across the top and curls down the right side.
        var r1 = (
            P0: new Point(-0.62, -0.72 + 0.04 * Math.Sin(t * 0.90)),
            P1: new Point(0.02 + 0.06 * Math.Sin(t * 0.80 + 0.5), -1.02 + 0.04 * Math.Cos(t * 0.70)),
            P2: new Point(0.74 + 0.06 * Math.Cos(t * 0.65 + 0.8), -0.60 + 0.08 * Math.Sin(t * 0.85 + 1.0)),
            P3: new Point(0.90, 0.14 + 0.10 * Math.Sin(t * 0.70 + 2.0)));

        // Ribbon 2: slides down the left edge and pools brightly at the bottom before curling back.
        var r2 = (
            P0: new Point(-0.98, -0.02 + 0.06 * Math.Sin(t * 0.75 + 0.4)),
            P1: new Point(-0.86 - 0.05 * Math.Cos(t * 0.70), 0.60 + 0.06 * Math.Sin(t * 0.85 + 1.4)),
            P2: new Point(-0.20 + 0.07 * Math.Sin(t * 0.80 + 2.0), 0.98 - 0.04 * Math.Cos(t * 0.70)),
            P3: new Point(0.40 + 0.05 * Math.Sin(t * 0.65), 0.40 + 0.10 * Math.Sin(t * 0.75 + 2.6)));

        // Ribbon 3: thin translucent current crossing the middle for depth.
        var r3 = (
            P0: new Point(-0.78, -0.34 + 0.05 * Math.Sin(t * 0.70)),
            P1: new Point(-0.12 + 0.06 * Math.Sin(t * 0.80 + 1.0), -0.48 + 0.08 * Math.Cos(t * 0.75)),
            P2: new Point(0.50 + 0.05 * Math.Cos(t * 0.80), 0.16 + 0.08 * Math.Sin(t * 0.70 + 0.6)),
            P3: new Point(0.16 + 0.04 * Math.Sin(t * 0.60), 0.82));

        // Soft halos first to fake a glow without any blur effect.
        DrawRibbon(dc, center, radius, r1, 0.34, 2.0, HaloBrush, 0.55 * brightness);
        DrawRibbon(dc, center, radius, r2, 0.36, 2.0, HaloBrush, 0.65 * brightness);

        DrawRibbon(dc, center, radius, r3, 0.14, 1.0, dimRibbonBrush, 0.70 * brightness);
        DrawRibbon(dc, center, radius, r1, 0.34, 1.0, ribbonBrush, 0.98 * brightness);
        DrawRibbon(dc, center, radius, r2, 0.36, 1.0, ribbonBrush, 1.0 * brightness);

        // Bright teal hotspots riding the currents.
        var hotPulse = 0.86 + 0.14 * Math.Sin(t * 1.7);
        DrawHotspot(dc, RibbonPoint(center, radius, r1, 0.44 + 0.02 * Math.Sin(t * 0.9)), radius * 0.38, radius * 0.26, -28.0, 0.95 * hotPulse * brightness);
        DrawHotspot(dc, RibbonPoint(center, radius, r2, 0.63 + 0.03 * Math.Sin(t * 0.8 + 1.2)), radius * 0.42, radius * 0.30, 18.0, 1.0 * hotPulse * brightness);
        DrawHotspot(dc, RibbonPoint(center, radius, r2, 0.17), radius * 0.22, radius * 0.15, 30.0, 0.60 * hotPulse * brightness);

        dc.Pop(); // rock

        // Inactive state: a dark wash inside the sphere plus a dimmer internal glow.
        var dim = OrbMotion.Dim(active);
        if (dim > 0.002)
        {
            dc.PushOpacity(dim * 0.7);
            dc.DrawEllipse(DimBrush, null, center, radius, radius);
            dc.Pop();
        }

        dc.Pop(); // sphere clip

        // Subtle glass rim catching cyan light bottom-right.
        dc.PushOpacity(Math.Clamp((0.58 + 0.42 * active) * (0.90 + 0.10 * hover), 0.0, 1.0));
        dc.DrawEllipse(null, RimPen, center, Math.Max(0.0, radius - 0.28 * unit), Math.Max(0.0, radius - 0.28 * unit));
        dc.Pop();

        dc.Pop(); // scale
    }

    private static void DrawRibbon(
        DrawingContext dc,
        Point center,
        double radius,
        (Point P0, Point P1, Point P2, Point P3) curve,
        double peakWidth,
        double widthScale,
        Brush brush,
        double opacity)
    {
        if (opacity <= 0.004)
        {
            return;
        }

        var geometry = BuildRibbonGeometry(center, radius, curve.P0, curve.P1, curve.P2, curve.P3, peakWidth * widthScale);
        dc.PushOpacity(Math.Clamp(opacity, 0.0, 1.0));
        dc.DrawGeometry(brush, null, geometry);
        dc.Pop();
    }

    private static void DrawHotspot(
        DrawingContext dc,
        Point at,
        double radiusX,
        double radiusY,
        double rotation,
        double opacity)
    {
        if (opacity <= 0.004)
        {
            return;
        }

        dc.PushOpacity(Math.Clamp(opacity, 0.0, 1.0));
        dc.PushTransform(new RotateTransform(rotation, at.X, at.Y));
        dc.DrawEllipse(HotspotBrush, null, at, radiusX, radiusY);
        dc.Pop();
        dc.Pop();
    }

    private static Geometry BuildRibbonGeometry(
        Point center,
        double radius,
        Point p0,
        Point p1,
        Point p2,
        Point p3,
        double peakWidth)
    {
        const int samples = 34;
        var top = new Point[samples + 1];
        var bottom = new Point[samples + 1];
        for (var i = 0; i <= samples; i++)
        {
            var u = i / (double)samples;
            var point = CubicPoint(p0, p1, p2, p3, u);
            var tangent = CubicTangent(p0, p1, p2, p3, u);
            var length = Math.Sqrt(tangent.X * tangent.X + tangent.Y * tangent.Y);
            if (length < 1e-6)
            {
                length = 1.0;
            }

            var nx = -tangent.Y / length;
            var ny = tangent.X / length;
            var profile = Math.Pow(Math.Sin(Math.PI * u), 0.85);
            var half = peakWidth * 0.5 * profile * radius;
            var cx = center.X + point.X * radius;
            var cy = center.Y + point.Y * radius;
            top[i] = new Point(cx + nx * half, cy + ny * half);
            bottom[i] = new Point(cx - nx * half, cy - ny * half);
        }

        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            ctx.BeginFigure(top[0], isFilled: true, isClosed: true);
            var topPoints = new Point[samples];
            for (var i = 1; i <= samples; i++)
            {
                topPoints[i - 1] = top[i];
            }

            ctx.PolyLineTo(topPoints, isStroked: false, isSmoothJoin: false);
            var bottomPoints = new Point[samples];
            for (var i = 0; i < samples; i++)
            {
                bottomPoints[i] = bottom[samples - i];
            }

            ctx.PolyLineTo(bottomPoints, isStroked: false, isSmoothJoin: false);
        }

        geometry.Freeze();
        return geometry;
    }

    private static Point RibbonPoint(
        Point center,
        double radius,
        (Point P0, Point P1, Point P2, Point P3) curve,
        double u)
    {
        var point = CubicPoint(curve.P0, curve.P1, curve.P2, curve.P3, u);
        return new Point(center.X + point.X * radius, center.Y + point.Y * radius);
    }

    private static Point CubicPoint(Point p0, Point p1, Point p2, Point p3, double u)
    {
        var v = 1.0 - u;
        var a = v * v * v;
        var b = 3.0 * v * v * u;
        var c = 3.0 * v * u * u;
        var d = u * u * u;
        return new Point(
            a * p0.X + b * p1.X + c * p2.X + d * p3.X,
            a * p0.Y + b * p1.Y + c * p2.Y + d * p3.Y);
    }

    private static Point CubicTangent(Point p0, Point p1, Point p2, Point p3, double u)
    {
        var v = 1.0 - u;
        var a = 3.0 * v * v;
        var b = 6.0 * v * u;
        var c = 3.0 * u * u;
        return new Point(
            a * (p1.X - p0.X) + b * (p2.X - p1.X) + c * (p3.X - p2.X),
            a * (p1.Y - p0.Y) + b * (p2.Y - p1.Y) + c * (p3.Y - p2.Y));
    }

    private static Brush BuildTileBrush()
    {
        var brush = new LinearGradientBrush
        {
            MappingMode = BrushMappingMode.RelativeToBoundingBox,
            StartPoint = new Point(0.08, 0.0),
            EndPoint = new Point(0.92, 1.0),
        };
        brush.GradientStops.Add(new GradientStop(Color.FromRgb(0x0E, 0x1D, 0x24), 0.0));
        brush.GradientStops.Add(new GradientStop(Color.FromRgb(0x0A, 0x17, 0x1D), 0.42));
        brush.GradientStops.Add(new GradientStop(Color.FromRgb(0x07, 0x11, 0x16), 0.78));
        brush.GradientStops.Add(new GradientStop(Color.FromRgb(0x05, 0x0A, 0x0E), 1.0));
        brush.Freeze();
        return brush;
    }

    private static Pen BuildTileBorderPen()
    {
        var brush = new LinearGradientBrush
        {
            MappingMode = BrushMappingMode.RelativeToBoundingBox,
            StartPoint = new Point(0.0, 0.0),
            EndPoint = new Point(1.0, 1.0),
        };
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF), 0.0));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0x0A, 0xFF, 0xFF, 0xFF), 0.45));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0x14, 0x8F, 0xE8, 0xF0), 1.0));
        brush.Freeze();
        var pen = new Pen(brush, 0.5)
        {
            LineJoin = PenLineJoin.Round,
        };
        pen.Freeze();
        return pen;
    }

    private static Brush BuildSphereBrush()
    {
        var brush = new RadialGradientBrush
        {
            MappingMode = BrushMappingMode.RelativeToBoundingBox,
            Center = new Point(0.5, 0.5),
            GradientOrigin = new Point(0.42, 0.36),
            RadiusX = 0.68,
            RadiusY = 0.68,
        };
        brush.GradientStops.Add(new GradientStop(Color.FromRgb(0x12, 0x32, 0x3A), 0.0));
        brush.GradientStops.Add(new GradientStop(Color.FromRgb(0x0B, 0x1F, 0x27), 0.36));
        brush.GradientStops.Add(new GradientStop(Color.FromRgb(0x07, 0x14, 0x1A), 0.72));
        brush.GradientStops.Add(new GradientStop(Color.FromRgb(0x04, 0x0C, 0x11), 0.94));
        brush.Freeze();
        return brush;
    }

    private static Pen BuildRimPen()
    {
        var brush = new LinearGradientBrush
        {
            MappingMode = BrushMappingMode.RelativeToBoundingBox,
            StartPoint = new Point(0.1, 0.05),
            EndPoint = new Point(0.92, 0.95),
        };
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0x44, 0x7D, 0xF2, 0xF5), 0.0));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0x10, 0x40, 0xC8, 0xD0), 0.45));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0x66, 0x4D, 0xE8, 0xEC), 1.0));
        brush.Freeze();
        var pen = new Pen(brush, 0.55)
        {
            LineJoin = PenLineJoin.Round,
        };
        pen.Freeze();
        return pen;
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
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0x00, color.R, color.G, color.B), 0.52));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0x3A, color.R, color.G, color.B), 0.68));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0x5C, color.R, color.G, color.B), 0.78));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0x24, color.R, color.G, color.B), 0.90));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0x00, color.R, color.G, color.B), 1.0));
        brush.Freeze();
        return brush;
    }

    private static Brush BuildHotspotBrush()
    {
        var brush = new RadialGradientBrush
        {
            MappingMode = BrushMappingMode.RelativeToBoundingBox,
            Center = new Point(0.5, 0.5),
            GradientOrigin = new Point(0.48, 0.46),
            RadiusX = 0.5,
            RadiusY = 0.5,
        };
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0xEE, 0xFF, 0xFF, 0xFF), 0.0));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0xC8, 0x8C, 0xFB, 0xF6), 0.26));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0x70, 0x2B, 0xE8, 0xEE), 0.55));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0x14, 0x1E, 0xC8, 0xD2), 0.82));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0x00, 0x1E, 0xC8, 0xD2), 1.0));
        brush.Freeze();
        return brush;
    }

    private static Brush BuildRibbonBrush(double time, double brightness)
    {
        var shift = 0.06 * Math.Sin(time * 0.75);
        var brush = new LinearGradientBrush
        {
            MappingMode = BrushMappingMode.RelativeToBoundingBox,
            StartPoint = new Point(0.0, 0.0),
            EndPoint = new Point(1.0, 1.0),
        };
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0x00, 0x2B, 0xE8, 0xEE), 0.0));
        brush.GradientStops.Add(new GradientStop(Scale(Color.FromArgb(0xCC, 0x28, 0xD8, 0xDC), brightness), 0.22 + shift));
        brush.GradientStops.Add(new GradientStop(Scale(Color.FromArgb(0xFF, 0x82, 0xFA, 0xF6), brightness), 0.48 + shift));
        brush.GradientStops.Add(new GradientStop(Scale(Color.FromArgb(0xE6, 0x25, 0xD2, 0xD6), brightness), 0.74 + shift));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0x00, 0x1B, 0x9E, 0xA4), 1.0));
        brush.Freeze();
        return brush;
    }

    private static Brush BuildDimRibbonBrush(double time, double brightness)
    {
        var shift = 0.08 * Math.Sin(time * 0.65 + 1.1);
        var brush = new LinearGradientBrush
        {
            MappingMode = BrushMappingMode.RelativeToBoundingBox,
            StartPoint = new Point(0.0, 0.0),
            EndPoint = new Point(1.0, 1.0),
        };
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0x00, 0x1B, 0x8A, 0x92), 0.0));
        brush.GradientStops.Add(new GradientStop(Scale(Color.FromArgb(0x66, 0x1E, 0xA8, 0xAE), brightness), 0.35 + shift));
        brush.GradientStops.Add(new GradientStop(Scale(Color.FromArgb(0x8C, 0x36, 0xD8, 0xDA), brightness), 0.65 + shift));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0x00, 0x1B, 0x8A, 0x92), 1.0));
        brush.Freeze();
        return brush;
    }

    private static Color Scale(Color color, double factor)
    {
        var f = Math.Clamp(factor, 0.0, 1.0);
        return Color.FromArgb(
            (byte)Math.Round(color.A * f),
            (byte)Math.Round(color.R * (0.72 + 0.28 * f)),
            (byte)Math.Round(color.G * (0.72 + 0.28 * f)),
            (byte)Math.Round(color.B * (0.72 + 0.28 * f)));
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
