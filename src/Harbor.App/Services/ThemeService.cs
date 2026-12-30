using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;

namespace Harbor.App.Services;

public enum AppTheme
{
    Dark,
    Light,
}

/// <summary>Theme-dependent colours and tints shared by the menu bar and its popups.</summary>
public sealed class ThemePalette
{
    public AppTheme Theme { get; init; }
    public bool UseAcrylic { get; init; }
    public Color AccentColor { get; init; }

    /// <summary>ABGR tint passed to the acrylic backdrop for the bar and popups.</summary>
    public uint BarTint { get; init; }
    public uint PopupTint { get; init; }

    public Brush Accent { get; init; } = Brushes.DodgerBlue;
    public Brush BarOverlay { get; init; } = Brushes.Transparent;
    public Brush BarOpaque { get; init; } = Brushes.Black;
    public Brush BarBorder { get; init; } = Brushes.Transparent;
    public Brush TextPrimary { get; init; } = Brushes.White;
    public Brush TextSecondary { get; init; } = Brushes.White;
    public Brush TextDisabled { get; init; } = Brushes.Gray;
    public Brush Hover { get; init; } = Brushes.Transparent;
    public Brush Pressed { get; init; } = Brushes.Transparent;
    public Brush Active { get; init; } = Brushes.Transparent;
    public Brush PopupOpaque { get; init; } = Brushes.Black;
    public Brush PopupBorder { get; init; } = Brushes.Transparent;
    public Brush PopupSeparator { get; init; } = Brushes.Transparent;
    public Brush PopupMuted { get; init; } = Brushes.Gray;
    public Brush SwitchOff { get; init; } = Brushes.Gray;
    public Brush SwitchThumb { get; init; } = Brushes.White;
    public Brush Track { get; init; } = Brushes.Gray;
    public Brush TileBackground { get; init; } = Brushes.Transparent;
    public Brush TileHover { get; init; } = Brushes.Transparent;
    public Brush DialogBackground { get; init; } = Brushes.Black;
    public Brush Danger { get; init; } = Brushes.Red;
    public Brush DockOpaque { get; init; } = Brushes.Black;
    public Brush DockBorder { get; init; } = Brushes.Transparent;
    public Brush DockRim { get; init; } = Brushes.Transparent;
    public Brush DockDotActive { get; init; } = Brushes.White;
    public Brush DockDotRunning { get; init; } = Brushes.White;
    public Brush DockSeparator { get; init; } = Brushes.Gray;
    public Brush DockSheen { get; init; } = Brushes.Transparent;
    public Brush DockGlass { get; init; } = Brushes.Transparent;
    public Color ShadowColor { get; init; } = Colors.Black;
}

/// <summary>
/// Tracks the Windows app theme (light/dark), "Transparency effects" and accent colour, and
/// exposes a ready-made palette. Listens for immersive colour and DWM colourisation changes.
/// </summary>
public sealed class ThemeService : IDisposable
{
    private const int WmSettingChange = 0x001A;
    private const int WmThemeChanged = 0x031A;
    private const int WmDwmColorizationColorChanged = 0x0320;
    private const int HwndBroadcast = 0xFFFF;
    private const uint SmtoAbortIfHung = 0x0002;

    [DllImport("user32.dll", EntryPoint = "SendMessageTimeoutW", CharSet = CharSet.Unicode)]
    private static extern nint SendMessageTimeout(nint hWnd, int msg, nint wParam, string lParam, uint flags, uint timeout, out nint result);

    private static readonly FontFamily UiFont =
        new("pack://application:,,,/Assets/Fonts/#Inter, Segoe UI Variable Text, Segoe UI");

    private readonly HwndSource _source;
    private readonly AppearanceGuard _appearance = new();
    private bool _disposed;

    public ThemeService()
    {
        // If a previous run was interrupted after Harbor changed the Windows appearance, put the
        // original values back before loading the palette so Harbor starts in the user's theme.
        _appearance.RestorePending();
        Palette = Load();
        // A hidden top-level window (not HWND_MESSAGE) so it receives broadcast theme changes.
        var parameters = new HwndSourceParameters("HarborThemeWatcher")
        {
            WindowStyle = 0,
            Width = 0,
            Height = 0,
        };
        _source = new HwndSource(parameters);
        _source.AddHook(WndProc);
        ApplyAppResources();
    }

    public ThemePalette Palette { get; private set; }

    public event Action? Changed;

    /// <summary>
    /// Switches Windows between light and dark mode for apps and the shell (the same two values
    /// Settings writes) and tells every window to reload its colours. Returns false if the
    /// preference could not be written.
    /// </summary>
    public bool ToggleAppearance()
    {
        var light = Palette.Theme == AppTheme.Dark;
        if (!_appearance.Toggle(light))
        {
            return false;
        }

        BroadcastThemeChanged();

        // The broadcast reaches our watcher too, but reload here as well so the palette is current
        // even if the message was filtered or arrived before the registry write settled.
        Reload();
        return true;
    }

    /// <summary>Put back the appearance values saved before Harbor's first appearance toggle.</summary>
    public void RestoreOriginalAppearance() => _appearance.RestorePending();

    internal static void BroadcastThemeChanged()
    {
        try
        {
            SendMessageTimeout((nint)HwndBroadcast, WmSettingChange, nint.Zero, "ImmersiveColorSet", SmtoAbortIfHung, 1000, out _);
        }
        catch (Exception)
        {
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _source.RemoveHook(WndProc);
        _source.Dispose();
    }

    private nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        var reload = false;
        if (msg == WmDwmColorizationColorChanged || msg == WmThemeChanged)
        {
            reload = true;
        }
        else if (msg == WmSettingChange)
        {
            var area = lParam != 0 ? Marshal.PtrToStringUni(lParam) ?? "" : "";
            reload = area.Length == 0
                || area.Equals("ImmersiveColorSet", StringComparison.OrdinalIgnoreCase)
                || area.Equals("WindowsThemeElement", StringComparison.OrdinalIgnoreCase)
                || area.Equals("Policy", StringComparison.OrdinalIgnoreCase);
        }

        if (reload)
        {
            Reload();
        }

        return nint.Zero;
    }

    private void Reload()
    {
        if (_disposed)
        {
            return;
        }

        var next = Load();
        if (SameLook(Palette, next))
        {
            Palette = next;
            return;
        }

        Palette = next;
        ApplyAppResources();
        Changed?.Invoke();
    }

    /// <summary>
    /// Keeps the application-level styles (tooltips, context menus, Launchpad typography) in step
    /// with the palette. Those WPF controls are independent popups, so they look the colours up as
    /// dynamic resources instead of being rebuilt per window.
    /// </summary>
    private void ApplyAppResources()
    {
        var resources = Application.Current?.Resources;
        if (resources is null)
        {
            return;
        }

        var palette = Palette;
        resources["HarborFont"] = UiFont;
        resources["HarborMenuSurface"] = palette.PopupOpaque;
        resources["HarborMenuBorder"] = palette.PopupBorder;
        resources["HarborMenuForeground"] = palette.TextPrimary;
        resources["HarborMenuHover"] = palette.Hover;
        resources["HarborMenuSeparator"] = palette.PopupSeparator;
    }

    private static bool SameLook(ThemePalette a, ThemePalette b)
        => a.Theme == b.Theme && a.UseAcrylic == b.UseAcrylic && a.AccentColor == b.AccentColor;

    public static ThemePalette Load()
    {
        var dark = true;
        var transparency = true;
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            if (key is not null)
            {
                var appsLight = key.GetValue("AppsUseLightTheme");
                if (appsLight is int light)
                {
                    dark = light == 0;
                }

                var enabled = key.GetValue("EnableTransparency");
                if (enabled is int t)
                {
                    transparency = t != 0;
                }
            }
        }
        catch (Exception)
        {
        }

        var accent = ReadAccent() ?? (dark ? Color.FromRgb(0x0A, 0x84, 0xFF) : Color.FromRgb(0x00, 0x78, 0xD4));
        return dark ? BuildDark(accent, transparency) : BuildLight(accent, transparency);
    }

    private static Color? ReadAccent()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\DWM");
            if (key?.GetValue("AccentColor") is int value)
            {
                // AccentColor is stored as 0xAABBGGRR.
                var r = (byte)(value & 0xFF);
                var g = (byte)((value >> 8) & 0xFF);
                var b = (byte)((value >> 16) & 0xFF);
                return Color.FromRgb(r, g, b);
            }
        }
        catch (Exception)
        {
        }

        return null;
    }

    private static ThemePalette BuildDark(Color accent, bool acrylic) => new()
    {
        Theme = AppTheme.Dark,
        UseAcrylic = acrylic,
        AccentColor = accent,
        Accent = Solid(accent),
        BarTint = acrylic ? 0xB81E1E20 : 0xFF26262A,
        PopupTint = acrylic ? 0xD61C1C1E : 0xFF1E1E21,
        BarOverlay = acrylic ? Gradient(0x12, 0xFF, 0xFF, 0xFF, 0x00, 0xFF, 0xFF, 0xFF) : Solid(0xFF26262A),
        BarOpaque = Solid(0xFF26262A),
        BarBorder = Solid(0x1FFFFFFF),
        TextPrimary = Solid(0xFFF5F5F7),
        TextSecondary = Solid(0xB3F5F5F7),
        TextDisabled = Solid(0x66F5F5F7),
        Hover = Solid(0x24FFFFFF),
        Pressed = Solid(0x3BFFFFFF),
        Active = Solid(0x30FFFFFF),
        PopupOpaque = Solid(0xFF1E1E21),
        PopupBorder = Solid(0x29FFFFFF),
        PopupSeparator = Solid(0x26FFFFFF),
        PopupMuted = Solid(0x99F5F5F7),
        SwitchOff = Solid(0x598E8E93),
        SwitchThumb = Solid(0xFFFFFFFF),
        Track = Solid(0x33FFFFFF),
        TileBackground = Solid(0x14FFFFFF),
        TileHover = Solid(0x1FFFFFFF),
        DialogBackground = Solid(0xFF242428),
        Danger = Solid(0xFFFF453A),
        DockOpaque = Solid(0xFF2F4A68),
        // Bright top rim fading into soft side/bottom edges, like light catching a glass slab.
        DockBorder = Glass((0.0, 0xA6FFFFFF), (0.42, 0x2EFFFFFF), (0.78, 0x1AFFFFFF), (1.0, 0x59FFFFFF)),
        DockRim = Glass((0.0, 0x4DFFFFFF), (0.45, 0x12FFFFFF), (1.0, 0x26FFFFFF)),
        DockDotActive = Solid(0xFFFFFFFF),
        DockDotRunning = Solid(0xB3FFFFFF),
        DockSeparator = Solid(0x4DFFFFFF),
        DockSheen = acrylic ? Gradient(0x42, 0xFF, 0xFF, 0xFF, 0x00, 0xFF, 0xFF, 0xFF) : Brushes.Transparent,
        // Smoky glass drawn over the blurred backdrop: a crisp top gloss highlight, a thin
        // near-clear band, then a translucent neutral-cool body that deepens gently at the base so
        // the background colours stay vivid while icons and running dots keep their contrast.
        DockGlass = acrylic
            ? Glass((0.0, 0x3DFFFFFF), (0.10, 0x1FFFFFFF), (0.36, 0x33202936), (0.74, 0x42181F2C), (1.0, 0x59101622))
            : Brushes.Transparent,
        ShadowColor = Colors.Black,
    };

    private static ThemePalette BuildLight(Color accent, bool acrylic) => new()
    {
        Theme = AppTheme.Light,
        UseAcrylic = acrylic,
        AccentColor = accent,
        Accent = Solid(accent),
        BarTint = acrylic ? 0xB8F2F2F5 : 0xFFECECEF,
        PopupTint = acrylic ? 0xDAF4F4F7 : 0xFFF7F7F9,
        BarOverlay = acrylic ? Gradient(0x4D, 0xFF, 0xFF, 0xFF, 0x14, 0xFF, 0xFF, 0xFF) : Solid(0xFFECECEF),
        BarOpaque = Solid(0xFFECECEF),
        BarBorder = Solid(0x17000000),
        TextPrimary = Solid(0xFF1D1D1F),
        TextSecondary = Solid(0x991D1D1F),
        TextDisabled = Solid(0x4D1D1D1F),
        Hover = Solid(0x17000000),
        Pressed = Solid(0x29000000),
        Active = Solid(0x21000000),
        PopupOpaque = Solid(0xFFF7F7F9),
        PopupBorder = Solid(0x1F000000),
        PopupSeparator = Solid(0x1A000000),
        PopupMuted = Solid(0x991D1D1F),
        SwitchOff = Solid(0x598E8E93),
        SwitchThumb = Solid(0xFFFFFFFF),
        Track = Solid(0x26000000),
        TileBackground = Solid(0x0F000000),
        TileHover = Solid(0x1A000000),
        DialogBackground = Solid(0xFFF5F5F7),
        Danger = Solid(0xFFD70015),
        DockOpaque = Solid(0xFFE4EEF8),
        DockBorder = Glass((0.0, 0xB8FFFFFF), (0.45, 0x4DFFFFFF), (0.78, 0x33FFFFFF), (1.0, 0x73FFFFFF)),
        DockRim = Glass((0.0, 0x66FFFFFF), (0.5, 0x14FFFFFF), (1.0, 0x2EFFFFFF)),
        DockDotActive = Solid(0xFF1D1D1F),
        DockDotRunning = Solid(0x991D1D1F),
        DockSeparator = Solid(0x33000000),
        DockSheen = acrylic ? Gradient(0x73, 0xFF, 0xFF, 0xFF, 0x00, 0xFF, 0xFF, 0xFF) : Brushes.Transparent,
        // Luminous frosted white glass: strong top gloss, clear middle band, cooler translucent
        // base so colourful wallpapers glow through while the white icons stay readable.
        DockGlass = acrylic
            ? Glass((0.0, 0x70FFFFFF), (0.10, 0x40FFFFFF), (0.40, 0x3DEEF4FB), (0.75, 0x4AE3ECF7), (1.0, 0x5CD4E0F0))
            : Brushes.Transparent,
        ShadowColor = Colors.Black,
    };

    private static SolidColorBrush Solid(uint argb)
    {
        var brush = new SolidColorBrush(Color.FromArgb(
            (byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb));
        brush.Freeze();
        return brush;
    }

    private static SolidColorBrush Solid(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private static LinearGradientBrush Gradient(byte a1, byte r1, byte g1, byte b1, byte a2, byte r2, byte g2, byte b2)
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(0, 1),
        };
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(a1, r1, g1, b1), 0));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(a2, r2, g2, b2), 1));
        brush.Freeze();
        return brush;
    }

    private static LinearGradientBrush Glass(params (double Offset, uint Argb)[] stops)
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(0, 1),
        };
        foreach (var (offset, argb) in stops)
        {
            brush.GradientStops.Add(new GradientStop(
                Color.FromArgb(
                    (byte)(argb >> 24),
                    (byte)(argb >> 16),
                    (byte)(argb >> 8),
                    (byte)argb),
                offset));
        }

        brush.Freeze();
        return brush;
    }
}
