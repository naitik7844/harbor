using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Harbor.App.Interop;
using Harbor.App.Services;
using Harbor.Core;

namespace Harbor.App.Controls;

/// <summary>
/// macOS-style hover previews for Dock apps: a floating row of cards, one per open window, each
/// with a live DWM thumbnail, the window title, a close button and click-to-switch. The preview
/// window is an opaque, non-activating tool window because DWM thumbnails cannot be drawn into a
/// layered window; Windows 11 rounds its corners through DWM.
/// </summary>
internal sealed class DockPreviewWindow : Window
{
    private const int MaxCards = 6;
    private const double ThumbWidth = 236;
    private const double ThumbHeight = 138;
    private const double CardPadding = 6;
    private const double HeaderHeight = 28;
    private const double CardGap = 10;
    private const double WindowPadding = 10;
    private const double ScreenEdge = 8;
    private const double DockGap = 14;
    private const int WmMouseActivate = 0x0021;
    private const int MaNoActivate = 3;

    private readonly List<nint> _thumbnails = [];
    private readonly List<CardEntry> _cards = [];
    private HwndSource? _source;
    private nint _hwnd;

    /// <summary>A window card was clicked; the payload is the target window handle.</summary>
    public event Action<nint>? WindowActivated;

    /// <summary>The close button on a card was clicked; the payload is the window handle.</summary>
    public event Action<nint>? WindowClosed;

    public event Action? PointerEntered;

    public event Action? PointerLeft;

    public DockPreviewWindow()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = false;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Focusable = false;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Background = Brushes.Black;
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;

        SourceInitialized += (_, e) => HandleSourceInitialized();
        MouseEnter += (_, _) => PointerEntered?.Invoke();
        MouseLeave += (_, _) => PointerLeft?.Invoke();
    }

    public void ShowFor(
        ImageSource? appIcon,
        IReadOnlyList<WindowInfo> windows,
        ThemePalette palette,
        double anchorCenterX,
        double anchorTopY,
        Rect workArea)
    {
        var colors = BuildContent(appIcon, windows, palette);
        var maxLeft = Math.Max(workArea.Left + ScreenEdge, workArea.Right - Width - ScreenEdge);
        Left = Math.Clamp(anchorCenterX - Width / 2.0, workArea.Left + ScreenEdge, maxLeft);
        var top = anchorTopY - Height - DockGap;
        Top = Math.Clamp(top, workArea.Top + ScreenEdge, Math.Max(workArea.Top + ScreenEdge, workArea.Bottom - Height - ScreenEdge));
        Reveal(colors);
    }

    /// <summary>Shows the preview cards beside a left/right Dock, vertically centred on the icon.</summary>
    public void ShowForSide(
        ImageSource? appIcon,
        IReadOnlyList<WindowInfo> windows,
        ThemePalette palette,
        bool leftDock,
        double anchorCenterY,
        double anchorEdgeX,
        Rect workArea)
    {
        var colors = BuildContent(appIcon, windows, palette);
        var maxLeft = Math.Max(workArea.Left + ScreenEdge, workArea.Right - Width - ScreenEdge);
        var left = leftDock ? anchorEdgeX + DockGap : anchorEdgeX - Width - DockGap;
        Left = Math.Clamp(left, workArea.Left + ScreenEdge, maxLeft);
        var top = anchorCenterY - Height / 2.0;
        Top = Math.Clamp(top, workArea.Top + ScreenEdge, Math.Max(workArea.Top + ScreenEdge, workArea.Bottom - Height - ScreenEdge));
        Reveal(colors);
    }

    private PreviewColors BuildContent(
        ImageSource? appIcon,
        IReadOnlyList<WindowInfo> windows,
        ThemePalette palette)
    {
        UnregisterThumbnails();
        _cards.Clear();

        var colors = PreviewColors.For(palette);
        var font = TryFindResource("HarborFont") as FontFamily ?? new FontFamily("Segoe UI");
        Background = colors.Window;

        var row = new StackPanel { Orientation = Orientation.Horizontal };
        var root = new Border
        {
            Background = colors.Window,
            Padding = new Thickness(WindowPadding),
            Child = row,
        };

        var list = new List<WindowInfo>();
        foreach (var window in windows)
        {
            if (list.Count >= MaxCards)
            {
                break;
            }

            list.Add(window);
        }

        for (var i = 0; i < list.Count; i++)
        {
            row.Children.Add(BuildCard(list[i], i, appIcon, font, colors, i == list.Count - 1));
        }

        root.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var desired = root.DesiredSize;
        Width = Math.Max(1, Math.Ceiling(desired.Width));
        Height = Math.Max(1, Math.Ceiling(desired.Height));
        Content = root;
        return colors;
    }

    private void Reveal(PreviewColors colors)
    {
        if (!IsVisible)
        {
            Show();
        }
        else
        {
            Topmost = true;
        }

        UpdateLayout();
        RegisterThumbnails(colors);
    }

    public void HidePreview()
    {
        UnregisterThumbnails();
        _cards.Clear();
        if (IsVisible)
        {
            Hide();
        }

        Content = null;
    }

    private void HandleSourceInitialized()
    {
        _hwnd = new WindowInteropHelper(this).Handle;
        if (_hwnd == nint.Zero)
        {
            return;
        }

        var exStyle = NativeMethods.GetWindowLongPtr(_hwnd, NativeMethods.GWL_EXSTYLE).ToInt64();
        exStyle |= NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE;
        NativeMethods.SetWindowLongPtr(_hwnd, NativeMethods.GWL_EXSTYLE, (nint)exStyle);
        BackdropNative.ApplyRoundedCorners(_hwnd);
        _source = HwndSource.FromHwnd(_hwnd);
        _source?.AddHook(WndProc);
    }

    protected override void OnClosed(EventArgs e)
    {
        UnregisterThumbnails();
        _cards.Clear();
        _source?.RemoveHook(WndProc);
        _source = null;
        _hwnd = nint.Zero;
        base.OnClosed(e);
    }

    private nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (msg == WmMouseActivate)
        {
            // Clicking a preview card must never pull activation to Harbor's preview window.
            handled = true;
            return new nint(MaNoActivate);
        }

        return nint.Zero;
    }

    private Border BuildCard(
        WindowInfo window,
        int index,
        ImageSource? appIcon,
        FontFamily font,
        PreviewColors colors,
        bool isLast)
    {
        var handle = window.Handle;
        var grid = new Grid { Width = ThumbWidth };
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(HeaderHeight) });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(ThumbHeight) });

        var title = new TextBlock
        {
            Text = WindowTitle(window, index),
            FontFamily = font,
            FontSize = 12.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = colors.Text,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            TextWrapping = TextWrapping.NoWrap,
            Margin = new Thickness(4, 0, 28, 0),
        };
        Grid.SetRow(title, 0);
        grid.Children.Add(title);

        var closeGlyph = new TextBlock
        {
            Text = "×",
            FontFamily = font,
            FontSize = 15,
            FontWeight = FontWeights.SemiBold,
            Foreground = colors.Dim,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, -1, 0, 0),
        };
        var close = new Border
        {
            Width = 20,
            Height = 20,
            CornerRadius = new CornerRadius(10),
            Background = colors.CloseButton,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 2, 0),
            Cursor = Cursors.Hand,
            Child = closeGlyph,
            ToolTip = "Close window",
        };
        close.MouseEnter += (_, _) =>
        {
            close.Background = colors.CloseHover;
            closeGlyph.Foreground = Brushes.White;
        };
        close.MouseLeave += (_, _) =>
        {
            close.Background = colors.CloseButton;
            closeGlyph.Foreground = colors.Dim;
        };
        close.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            WindowClosed?.Invoke(handle);
        };
        Grid.SetRow(close, 0);
        grid.Children.Add(close);

        var placeholder = new Grid();
        var host = new Border
        {
            Background = colors.Thumb,
            ClipToBounds = true,
            Child = placeholder,
        };
        Grid.SetRow(host, 1);
        grid.Children.Add(host);

        if (window.IsMinimized)
        {
            AddPlaceholder(placeholder, appIcon, "Minimized", font, colors);
        }

        var card = new Border
        {
            CornerRadius = new CornerRadius(10),
            Background = colors.Card,
            BorderBrush = colors.CardBorder,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(CardPadding),
            Margin = new Thickness(0, 0, isLast ? 0 : CardGap, 0),
            Cursor = Cursors.Hand,
            Child = grid,
            Tag = handle,
        };
        card.MouseEnter += (_, _) =>
        {
            card.Background = colors.CardHover;
            card.BorderBrush = colors.Accent;
        };
        card.MouseLeave += (_, _) =>
        {
            card.Background = colors.Card;
            card.BorderBrush = colors.CardBorder;
        };
        card.MouseLeftButtonUp += (_, e) =>
        {
            if (e.Handled)
            {
                return;
            }

            WindowActivated?.Invoke(handle);
        };

        _cards.Add(new CardEntry(window, placeholder, font));
        return card;
    }

    private static void AddPlaceholder(Grid host, ImageSource? icon, string label, FontFamily font, PreviewColors colors)
    {
        if (icon is not null)
        {
            var image = new Image
            {
                Source = icon,
                Width = 42,
                Height = 42,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 0, 20),
                Opacity = 0.92,
            };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
            host.Children.Add(image);
        }

        host.Children.Add(new TextBlock
        {
            Text = label,
            FontFamily = font,
            FontSize = 11,
            Foreground = colors.Dim,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 0, 10),
        });
    }

    private void RegisterThumbnails(PreviewColors colors)
    {
        if (_hwnd == nint.Zero)
        {
            return;
        }

        var dpi = NativeMethods.GetDpiForWindow(_hwnd);
        var scale = dpi > 0 ? dpi / 96.0 : 1.0;
        foreach (var card in _cards)
        {
            var window = card.Window;
            if (window.IsMinimized || window.Handle == nint.Zero)
            {
                continue;
            }

            var result = DwmThumbnailNative.DwmRegisterThumbnail(_hwnd, window.Handle, out var thumbnail);
            if (result != 0 || thumbnail == nint.Zero)
            {
                AddPlaceholder(card.Placeholder, null, "Preview unavailable", card.Font, colors);
                continue;
            }

            _thumbnails.Add(thumbnail);
            var sourceWidth = 0;
            var sourceHeight = 0;
            if (DwmThumbnailNative.DwmQueryThumbnailSourceSize(thumbnail, out var sourceSize) == 0)
            {
                sourceWidth = sourceSize.Width;
                sourceHeight = sourceSize.Height;
            }

            var fit = PreviewLayout.Fit(sourceWidth, sourceHeight, ThumbWidth, ThumbHeight);
            var origin = card.Placeholder.TranslatePoint(new Point(0, 0), this);
            var destination = new DwmThumbnailNative.NativeRect
            {
                Left = (int)Math.Round((origin.X + fit.X) * scale),
                Top = (int)Math.Round((origin.Y + fit.Y) * scale),
                Right = (int)Math.Round((origin.X + fit.X + fit.Width) * scale),
                Bottom = (int)Math.Round((origin.Y + fit.Y + fit.Height) * scale),
            };
            var properties = new DwmThumbnailNative.ThumbnailProperties
            {
                Flags = DwmThumbnailNative.DwmTnpRectDestination
                    | DwmThumbnailNative.DwmTnpOpacity
                    | DwmThumbnailNative.DwmTnpVisible
                    | DwmThumbnailNative.DwmTnpSourceClientAreaOnly,
                Destination = destination,
                Opacity = 255,
                Visible = 1,
                SourceClientAreaOnly = 0,
            };
            DwmThumbnailNative.DwmUpdateThumbnailProperties(thumbnail, ref properties);
        }
    }

    private void UnregisterThumbnails()
    {
        foreach (var thumbnail in _thumbnails)
        {
            DwmThumbnailNative.DwmUnregisterThumbnail(thumbnail);
        }

        _thumbnails.Clear();
    }

    private static string WindowTitle(WindowInfo window, int index)
    {
        var title = string.IsNullOrWhiteSpace(window.Title) ? $"Window {index + 1}" : window.Title.Trim();
        if (title.Length > 56)
        {
            title = title[..55] + "…";
        }

        return title;
    }

    private sealed record CardEntry(WindowInfo Window, Grid Placeholder, FontFamily Font);

    private sealed class PreviewColors
    {
        public Brush Window { get; private init; } = Brushes.Black;
        public Brush Card { get; private init; } = Brushes.Black;
        public Brush CardHover { get; private init; } = Brushes.Black;
        public Brush CardBorder { get; private init; } = Brushes.Transparent;
        public Brush Text { get; private init; } = Brushes.White;
        public Brush Dim { get; private init; } = Brushes.Gray;
        public Brush Thumb { get; private init; } = Brushes.Black;
        public Brush CloseButton { get; private init; } = Brushes.Transparent;
        public Brush CloseHover { get; private init; } = Brushes.Red;
        public Brush Accent { get; private init; } = Brushes.DodgerBlue;

        public static PreviewColors For(ThemePalette palette)
        {
            if (palette.Theme == AppTheme.Light)
            {
                return new PreviewColors
                {
                    Window = Solid(0xF2, 0xF2, 0xF6),
                    Card = Solid(0xFF, 0xFF, 0xFF),
                    CardHover = Solid(0xFF, 0xFF, 0xFF),
                    CardBorder = Solid(0x1F, 0x00, 0x00, 0x00),
                    Text = Solid(0x1C, 0x1C, 0x21),
                    Dim = Solid(0x6E, 0x6E, 0x78),
                    Thumb = Solid(0xE1, 0xE1, 0xE8),
                    CloseButton = Solid(0x1A, 0x00, 0x00, 0x00),
                    CloseHover = Solid(0xE8, 0x11, 0x23),
                    Accent = palette.Accent,
                };
            }

            return new PreviewColors
            {
                Window = Solid(0x23, 0x23, 0x28),
                Card = Solid(0x2D, 0x2D, 0x34),
                CardHover = Solid(0x3A, 0x3A, 0x44),
                CardBorder = Solid(0x22, 0xFF, 0xFF, 0xFF),
                Text = Solid(0xF5, 0xF5, 0xF7),
                Dim = Solid(0xA8, 0xA8, 0xB3),
                Thumb = Solid(0x10, 0x10, 0x15),
                CloseButton = Solid(0x26, 0xFF, 0xFF, 0xFF),
                CloseHover = Solid(0xE8, 0x11, 0x23),
                Accent = palette.Accent,
            };
        }

        private static SolidColorBrush Solid(byte r, byte g, byte b)
        {
            var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
            brush.Freeze();
            return brush;
        }

        private static SolidColorBrush Solid(byte a, byte r, byte g, byte b)
        {
            var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
            brush.Freeze();
            return brush;
        }
    }
}
