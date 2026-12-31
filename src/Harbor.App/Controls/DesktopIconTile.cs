using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using Harbor.App.Services;

namespace Harbor.App.Controls;

/// <summary>
/// One macOS-inspired desktop item. Apps show their real icon (the same resolved icon the Dock
/// draws, on its squircle base and shadow); folders, documents, archives, pictures, This PC and
/// the Recycle Bin use dedicated original vector artwork. The label sits underneath, centered,
/// wrapped to at most two lines with a subtle shadow. Everything is vector or high-quality
/// bitmap drawing, so it stays sharp at any DPI.
/// </summary>
internal sealed class DesktopIconTile : FrameworkElement
{
    private const double IconBoxSize = 58;
    private const double IconTop = 0.5;
    private const double DesignSize = 64;
    private const double LabelTop = 55.5;
    private const double LabelFontSize = 10.4;
    private const double LabelLineHeight = 12.0;

    private static readonly Typeface LabelTypeface = new(
        new FontFamily("Segoe UI Variable Text, Segoe UI, Arial"),
        FontStyles.Normal,
        FontWeights.SemiBold,
        FontStretches.Normal);

    private static readonly Typeface BadgeTypeface = new(
        new FontFamily("Segoe UI Variable Display, Segoe UI, Arial"),
        FontStyles.Normal,
        FontWeights.Bold,
        FontStretches.Normal);

    private static readonly Brush LabelBrush = Frozen(Color.FromArgb(0xFF, 0xF8, 0xFA, 0xFF));
    private static readonly Brush LabelShadowBrush = Frozen(Color.FromArgb(0xEC, 0x03, 0x06, 0x0C));
    private static readonly Pen LabelShadowPen = FrozenPen(Frozen(Color.FromArgb(0xAE, 0x03, 0x06, 0x0C)), 1.5);

    private static readonly Brush BadgeFillBrush = Gradient(
        (0, Color.FromRgb(0x5E, 0x9D, 0xFF)),
        (0.52, Color.FromRgb(0x3B, 0x7C, 0xF6)),
        (1, Color.FromRgb(0x22, 0x56, 0xDB)));
    private static readonly Pen BadgeEdgePen = FrozenPen(Frozen(Color.FromArgb(0x38, 0x0B, 0x2A, 0x66)), 0.7);
    private static readonly Brush BadgeShadowBrush = Frozen(Color.FromArgb(0x48, 0, 0, 0));
    private static readonly Brush BadgeShadowFaint = Frozen(Color.FromArgb(0x24, 0, 0, 0));

    private static readonly Brush SelectionFill = Frozen(Color.FromArgb(0x34, 0x3B, 0x82, 0xF6));
    private static readonly Pen SelectionPen = FrozenPen(Frozen(Color.FromArgb(0xC0, 0x9C, 0xC8, 0xFF)), 1.15);

    private static readonly Brush ShadowSoft = Frozen(Color.FromArgb(0x30, 0, 0, 0));
    private static readonly Brush ShadowFaint = Frozen(Color.FromArgb(0x16, 0, 0, 0));
    private static readonly Brush ShadowTight = Frozen(Color.FromArgb(0x38, 0, 0, 0));

    private static readonly Brush FolderBackBrush = Gradient(
        (0, Color.FromRgb(0x62, 0xBE, 0xFF)),
        (1, Color.FromRgb(0x20, 0x70, 0xEA)));
    private static readonly Brush FolderFrontBrush = Gradient(
        (0, Color.FromRgb(0x7F, 0xD7, 0xFF)),
        (0.48, Color.FromRgb(0x3F, 0x9E, 0xFF)),
        (1, Color.FromRgb(0x19, 0x59, 0xDE)));
    private static readonly Brush FolderGloss = Gradient(
        (0, Color.FromArgb(0x66, 0xFF, 0xFF, 0xFF)),
        (1, Color.FromArgb(0x00, 0xFF, 0xFF, 0xFF)));
    private static readonly Pen FolderEdgePen = FrozenPen(Frozen(Color.FromArgb(0x38, 0x0B, 0x3F, 0xA8)), 0.8);
    private static readonly Pen FolderFrontEdgePen = FrozenPen(Frozen(Color.FromArgb(0x55, 0xFF, 0xFF, 0xFF)), 0.7);

    private static readonly Brush PageBrush = Gradient(
        (0, Color.FromRgb(0xFF, 0xFF, 0xFF)),
        (1, Color.FromRgb(0xE7, 0xEC, 0xF5)));
    private static readonly Brush PageFoldBrush = Gradient(
        (0, Color.FromRgb(0xC9, 0xD3, 0xE3)),
        (1, Color.FromRgb(0xEF, 0xF3, 0xF9)));
    private static readonly Brush PageLineBrush = Frozen(Color.FromArgb(0x80, 0x8C, 0x99, 0xAF));
    private static readonly Pen PageEdgePen = FrozenPen(Frozen(Color.FromArgb(0x90, 0xA6, 0xB2, 0xC6)), 0.75);
    private static readonly Pen PageFoldPen = FrozenPen(Frozen(Color.FromArgb(0x80, 0x7C, 0x8A, 0xA2)), 0.7);

    private static readonly Brush ArchiveBodyBrush = Gradient(
        (0, Color.FromRgb(0x8B, 0x9D, 0xB9)),
        (1, Color.FromRgb(0x4A, 0x5B, 0x75)));
    private static readonly Brush ArchiveLidBrush = Gradient(
        (0, Color.FromRgb(0xA9, 0xBA, 0xD3)),
        (1, Color.FromRgb(0x60, 0x72, 0x8D)));
    private static readonly Brush ArchiveZipperBrush = Gradient(
        (0, Color.FromRgb(0xEE, 0xF2, 0xF8)),
        (1, Color.FromRgb(0xBF, 0xCA, 0xDA)));
    private static readonly Pen ArchiveEdgePen = FrozenPen(Frozen(Color.FromArgb(0x70, 0x22, 0x2E, 0x42)), 0.8);
    private static readonly Pen ArchiveTeethPen = FrozenPen(Frozen(Color.FromArgb(0xD0, 0x55, 0x65, 0x7D)), 1.1);
    private static readonly Pen ArchivePullPen = FrozenPen(Frozen(Color.FromArgb(0xC0, 0x6B, 0x7B, 0x93)), 0.75);

    private static readonly Brush ComputerFrameBrush = Gradient(
        (0, Color.FromRgb(0xF6, 0xF8, 0xFC)),
        (1, Color.FromRgb(0xB6, 0xC1, 0xD4)));
    private static readonly Brush ComputerBaseBrush = Gradient(
        (0, Color.FromRgb(0xDD, 0xE4, 0xEF)),
        (1, Color.FromRgb(0x93, 0xA1, 0xB8)));
    private static readonly Brush ComputerScreenBrush = new LinearGradientBrush
    {
        StartPoint = new Point(0, 0),
        EndPoint = new Point(1, 1),
        GradientStops =
        {
            new GradientStop(Color.FromRgb(0x4A, 0xB8, 0xFF), 0),
            new GradientStop(Color.FromRgb(0x1E, 0x63, 0xE8), 0.5),
            new GradientStop(Color.FromRgb(0x16, 0x2F, 0x8C), 1),
        },
    };
    private static readonly Brush ComputerScreenGloss = Gradient(
        (0, Color.FromArgb(0x66, 0xFF, 0xFF, 0xFF)),
        (1, Color.FromArgb(0x00, 0xFF, 0xFF, 0xFF)));
    private static readonly Pen ComputerFramePen = FrozenPen(Frozen(Color.FromArgb(0x70, 0x70, 0x80, 0x98)), 0.8);

    private static readonly Brush FallbackBrush = Gradient(
        (0, Color.FromRgb(0xC5, 0xCC, 0xD8)),
        (1, Color.FromRgb(0x86, 0x91, 0xA4)));
    private static readonly Pen FallbackEdgePen = FrozenPen(Frozen(Color.FromArgb(0x80, 0xFF, 0xFF, 0xFF)), 0.9);
    private static readonly Pen FallbackGlyphPen = FrozenPen(Frozen(Color.FromArgb(0xD8, 0xFF, 0xFF, 0xFF)), 1.7);
    private static readonly Brush FallbackGlyphFill = Frozen(Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF));

    private static readonly Dictionary<string, Brush> PillBrushes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["PDF"] = Frozen(Color.FromRgb(0xE2, 0x46, 0x4B)),
        ["TXT"] = Frozen(Color.FromRgb(0x3B, 0x82, 0xF6)),
        ["MD"] = Frozen(Color.FromRgb(0x64, 0x74, 0x8B)),
        ["RTF"] = Frozen(Color.FromRgb(0x3B, 0x82, 0xF6)),
        ["DOC"] = Frozen(Color.FromRgb(0x25, 0x63, 0xEB)),
        ["DOCX"] = Frozen(Color.FromRgb(0x25, 0x63, 0xEB)),
        ["XLS"] = Frozen(Color.FromRgb(0x16, 0xA3, 0x4A)),
        ["XLSX"] = Frozen(Color.FromRgb(0x16, 0xA3, 0x4A)),
        ["CSV"] = Frozen(Color.FromRgb(0x16, 0xA3, 0x4A)),
        ["PPT"] = Frozen(Color.FromRgb(0xEA, 0x58, 0x0C)),
        ["PPTX"] = Frozen(Color.FromRgb(0xEA, 0x58, 0x0C)),
        ["JSON"] = Frozen(Color.FromRgb(0xD9, 0x77, 0x06)),
        ["HTML"] = Frozen(Color.FromRgb(0xEA, 0x58, 0x0C)),
        ["XML"] = Frozen(Color.FromRgb(0x0E, 0x9F, 0x9F)),
        ["SQL"] = Frozen(Color.FromRgb(0x0D, 0x94, 0x88)),
    };

    private static readonly Geometry FolderBack = ParsePath(
        "M5.5 17.4 C5.5 14.8 7.6 12.7 10.2 12.7 H22.3 C24 12.7 25.6 13.5 26.6 14.9 L28.4 17.4 C29.3 18.7 30.8 19.5 32.4 19.5 H53.6 C56.2 19.5 58.3 21.6 58.3 24.2 V49.4 C58.3 52.2 56 54.5 53.2 54.5 H10.6 C7.8 54.5 5.5 52.2 5.5 49.4 Z");
    private static readonly Geometry FolderFront = ParsePath(
        "M3.8 28.4 C3.8 25.6 6.1 23.3 8.9 23.3 H55.1 C57.9 23.3 60.2 25.6 60.2 28.4 L58.5 49.4 C58.2 52.3 55.8 54.5 52.9 54.5 H11.1 C8.2 54.5 5.8 52.3 5.5 49.4 Z");
    private static readonly Geometry DocumentPage = ParsePath(
        "M15 8.5 C15 7.1 16.1 6 17.5 6 H38.5 L49 16.5 V53.5 C49 54.9 47.9 56 46.5 56 H17.5 C16.1 56 15 54.9 15 53.5 Z");
    private static readonly Geometry DocumentFold = ParsePath(
        "M38.5 6 L49 16.5 H41.2 C39.5 16.5 38.5 15.5 38.5 13.8 Z");
    private static readonly Geometry ComputerStand = ParsePath("M26.5 43 H37.5 L39.5 51 H24.5 Z");

    private readonly ScaleTransform _hoverScale = new(1, 1);
    private readonly ToolTip _nameToolTip;
    private readonly TextBlock _toolTipText;
    private DesktopIconVisual _visual = new(DesktopIconKind.Fallback);
    private string? _profileBadge;
    private bool _selected;

    public string ItemId { get; private set; } = "";
    public string ItemName { get; private set; } = "";

    public event Action<DesktopIconTile, MouseButtonEventArgs>? Pressed;
    public event Action<DesktopIconTile, MouseEventArgs>? Moved;
    public event Action<DesktopIconTile, MouseButtonEventArgs>? Released;

    public DesktopIconTile()
    {
        Cursor = Cursors.Arrow;
        Focusable = false;
        SnapsToDevicePixels = true;
        UseLayoutRounding = true;
        RenderTransformOrigin = new Point(0.5, 0.34);
        RenderTransform = _hoverScale;
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);

        _toolTipText = new TextBlock
        {
            Foreground = Brushes.White,
            FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI, Arial"),
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = 280,
        };
        var tipShadow = new DropShadowEffect
        {
            BlurRadius = 9,
            ShadowDepth = 2,
            Opacity = 0.42,
            Color = Colors.Black,
        };
        tipShadow.Freeze();
        _nameToolTip = new ToolTip
        {
            Content = new Border
            {
                Background = Frozen(Color.FromArgb(0xF0, 0x12, 0x16, 0x21)),
                BorderBrush = Frozen(Color.FromArgb(0x48, 0xFF, 0xFF, 0xFF)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(8, 4, 8, 5),
                Child = _toolTipText,
                Effect = tipShadow,
            },
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(0),
            HasDropShadow = false,
            Placement = PlacementMode.Bottom,
            VerticalOffset = 4,
            IsHitTestVisible = false,
        };
        ToolTip = _nameToolTip;
        ToolTipService.SetInitialShowDelay(this, 350);
        ToolTipService.SetBetweenShowDelay(this, 100);
        ToolTipService.SetShowDuration(this, 60000);
    }

    public void Configure(string id, string name, DesktopIconVisual visual, double cellWidth, double cellHeight)
    {
        var changed = !string.Equals(ItemId, id, StringComparison.Ordinal)
                      || !string.Equals(ItemName, name, StringComparison.Ordinal)
                      || _visual != visual;
        ItemId = id;
        ItemName = name;
        _visual = visual;
        _profileBadge = ProfileBadgeLabel(name);
        _toolTipText.Text = name;

        if (double.IsNaN(Width) || Math.Abs(Width - cellWidth) > 0.01)
        {
            Width = cellWidth;
        }

        if (double.IsNaN(Height) || Math.Abs(Height - cellHeight) > 0.01)
        {
            Height = cellHeight;
        }

        if (changed)
        {
            InvalidateVisual();
        }
    }

    public void SetSelected(bool selected)
    {
        if (_selected == selected)
        {
            return;
        }

        _selected = selected;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);

        var width = ActualWidth;
        var height = ActualHeight;
        if (width <= 0 || height <= 0)
        {
            return;
        }

        // Transparent fill so the entire icon cell receives pointer input.
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, width, height));

        if (_selected)
        {
            var highlight = new Rect(2.5, 1, Math.Max(0, width - 5), Math.Max(0, height - 2.5));
            dc.DrawRoundedRectangle(SelectionFill, SelectionPen, highlight, 10, 10);
        }

        var boxSize = Math.Min(IconBoxSize, Math.Max(24, Math.Min(width - 8, height - 26)));
        var box = new Rect((width - boxSize) / 2.0, IconTop, boxSize, boxSize);

        switch (_visual.Kind)
        {
            case DesktopIconKind.App:
                DrawBitmapIcon(dc, _visual.Bitmap, box, withBaseShadow: true);
                break;
            case DesktopIconKind.RecycleBin:
                DrawBitmapIcon(dc, _visual.Bitmap, box, withBaseShadow: false);
                break;
            case DesktopIconKind.Folder:
                DrawFolder(dc, box);
                break;
            case DesktopIconKind.Image:
                DrawImageThumbnail(dc, _visual.Bitmap, box);
                break;
            case DesktopIconKind.Document:
                DrawDocumentPage(dc, box, _visual.Label);
                break;
            case DesktopIconKind.Archive:
                DrawArchive(dc, box);
                break;
            case DesktopIconKind.ThisPC:
                DrawComputer(dc, box);
                break;
            default:
                DrawFallback(dc, box);
                break;
        }

        if (_profileBadge is not null)
        {
            DrawProfileBadge(dc, box, _profileBadge);
        }

        DrawLabel(dc, width, height);
    }

    private static void DrawBitmapIcon(DrawingContext dc, ImageSource? source, Rect box, bool withBaseShadow)
    {
        if (source is null)
        {
            return;
        }

        var sourceWidth = source.Width;
        var sourceHeight = source.Height;
        if (sourceWidth <= 0 || sourceHeight <= 0)
        {
            return;
        }

        // Real app icons and WhiteSur renders share a 256px canvas whose squircle fills ~85% of
        // the frame. Cast a soft macOS-style shadow behind that squircle without touching or
        // cropping the artwork itself.
        if (withBaseShadow)
        {
            var inset = box.Width * 0.078;
            var baseRect = new Rect(
                box.X + inset,
                box.Y + inset,
                Math.Max(0, box.Width - (inset * 2)),
                Math.Max(0, box.Height - (inset * 2)));
            var radius = baseRect.Width * 0.235;
            dc.PushTransform(new TranslateTransform(0, 1.8));
            dc.DrawRoundedRectangle(ShadowSoft, null, baseRect, radius, radius);
            dc.Pop();
            dc.PushTransform(new TranslateTransform(0, 3.0));
            dc.DrawRoundedRectangle(ShadowFaint, null, baseRect, radius, radius);
            dc.Pop();
        }

        // Square 256px assets stay square (never stretched or cropped); anything else is fitted
        // uniformly inside the icon box.
        var scale = Math.Min(box.Width / sourceWidth, box.Height / sourceHeight);
        var targetWidth = sourceWidth * scale;
        var targetHeight = sourceHeight * scale;
        var rect = new Rect(
            box.X + ((box.Width - targetWidth) / 2.0),
            box.Y + ((box.Height - targetHeight) / 2.0),
            targetWidth,
            targetHeight);
        dc.DrawImage(source, rect);
    }

    private static void DrawFolder(DrawingContext dc, Rect box)
    {
        PushDesignBox(dc, box);

        // Layered drop shadow under the folder silhouette.
        dc.PushTransform(new TranslateTransform(0, 2.3));
        dc.DrawGeometry(ShadowSoft, null, FolderFront);
        dc.DrawGeometry(ShadowSoft, null, FolderBack);
        dc.Pop();
        dc.PushTransform(new TranslateTransform(0, 3.9));
        dc.DrawGeometry(ShadowFaint, null, FolderFront);
        dc.DrawGeometry(ShadowFaint, null, FolderBack);
        dc.Pop();

        // Back panel with the raised tab, then the brighter front flap.
        dc.DrawGeometry(FolderBackBrush, FolderEdgePen, FolderBack);
        dc.DrawGeometry(FolderFrontBrush, null, FolderFront);
        dc.PushClip(FolderFront);
        dc.DrawRectangle(FolderGloss, null, new Rect(0, 22, DesignSize, 24));
        dc.Pop();
        dc.DrawGeometry(null, FolderFrontEdgePen, FolderFront);

        dc.Pop();
        dc.Pop();
    }

    private static void DrawImageThumbnail(DrawingContext dc, ImageSource? source, Rect box)
    {
        if (source is null)
        {
            DrawFallback(dc, box);
            return;
        }

        var pixelWidth = source.Width;
        var pixelHeight = source.Height;
        if (pixelWidth <= 0 || pixelHeight <= 0)
        {
            DrawFallback(dc, box);
            return;
        }

        const double maxWidth = 52;
        const double maxHeight = 50;
        var innerWidth = Math.Min(maxWidth, box.Width - 4);
        var innerHeight = Math.Min(maxHeight, box.Height - 4);
        var scale = Math.Min(innerWidth / pixelWidth, innerHeight / pixelHeight);
        var imageWidth = pixelWidth * scale;
        var imageHeight = pixelHeight * scale;

        const double border = 1.6;
        var outerWidth = imageWidth + (border * 2);
        var outerHeight = imageHeight + (border * 2);
        var outer = new Rect(
            box.X + ((box.Width - outerWidth) / 2.0),
            box.Y + ((box.Height - outerHeight) / 2.0),
            outerWidth,
            outerHeight);

        dc.PushTransform(new TranslateTransform(0, 1.8));
        dc.DrawRoundedRectangle(ShadowSoft, null, outer, 3.2, 3.2);
        dc.Pop();
        dc.PushTransform(new TranslateTransform(0, 2.8));
        dc.DrawRoundedRectangle(ShadowFaint, null, outer, 3.2, 3.2);
        dc.Pop();

        // Thin white photo border around the undistorted picture.
        dc.DrawRoundedRectangle(Brushes.White, null, outer, 3.0, 3.0);
        var inner = new Rect(outer.X + border, outer.Y + border, imageWidth, imageHeight);
        var clip = new RectangleGeometry(inner, 1.4, 1.4);
        dc.PushClip(clip);
        dc.DrawImage(source, inner);
        dc.Pop();
    }

    private static void DrawDocumentPage(DrawingContext dc, Rect box, string typeLabel)
    {
        PushDesignBox(dc, box);

        dc.PushTransform(new TranslateTransform(0, 2.2));
        dc.DrawGeometry(ShadowSoft, null, DocumentPage);
        dc.Pop();
        dc.PushTransform(new TranslateTransform(0, 3.6));
        dc.DrawGeometry(ShadowFaint, null, DocumentPage);
        dc.Pop();

        dc.DrawGeometry(PageBrush, PageEdgePen, DocumentPage);
        dc.DrawGeometry(PageFoldBrush, PageFoldPen, DocumentFold);

        // A few faint text lines and the coloured file-type pill.
        dc.DrawRoundedRectangle(PageLineBrush, null, new Rect(20, 22.5, 17, 1.7), 0.85, 0.85);
        dc.DrawRoundedRectangle(PageLineBrush, null, new Rect(20, 27.0, 21, 1.7), 0.85, 0.85);

        var pill = PillBrush(typeLabel);
        dc.DrawRoundedRectangle(pill, null, new Rect(18.5, 35.0, 27, 12.4), 3.2, 3.2);

        if (!string.IsNullOrWhiteSpace(typeLabel))
        {
            var text = new FormattedText(
                typeLabel,
                CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                LabelTypeface,
                9.0,
                Brushes.White,
                1.0);
            var geometry = text.BuildGeometry(new Point(0, 0));
            var bounds = geometry.Bounds;
            var originX = 32.0 - (bounds.Width / 2.0) - bounds.X;
            var originY = 41.2 - (bounds.Height / 2.0) - bounds.Y;
            dc.PushTransform(new TranslateTransform(originX, originY));
            dc.DrawGeometry(Brushes.White, null, geometry);
            dc.Pop();
        }

        dc.Pop();
        dc.Pop();
    }

    private static void DrawArchive(DrawingContext dc, Rect box)
    {
        PushDesignBox(dc, box);

        // Soft shadow under the archive box.
        dc.PushTransform(new TranslateTransform(0, 2.4));
        dc.DrawRoundedRectangle(ShadowSoft, null, new Rect(13.5, 18, 37, 36.5), 4.2, 4.2);
        dc.DrawRoundedRectangle(ShadowSoft, null, new Rect(11.5, 11.5, 41, 11.5), 3.2, 3.2);
        dc.Pop();
        dc.PushTransform(new TranslateTransform(0, 3.8));
        dc.DrawRoundedRectangle(ShadowFaint, null, new Rect(13.5, 18, 37, 36.5), 4.2, 4.2);
        dc.DrawRoundedRectangle(ShadowFaint, null, new Rect(11.5, 11.5, 41, 11.5), 3.2, 3.2);
        dc.Pop();

        // Box body, vertical zipper strip, teeth and pull tab, then the overhanging lid.
        dc.DrawRoundedRectangle(ArchiveBodyBrush, ArchiveEdgePen, new Rect(14, 18.5, 36, 36), 4, 4);
        dc.DrawRoundedRectangle(ArchiveZipperBrush, ArchiveEdgePen, new Rect(29, 21, 6, 31), 1.2, 1.2);
        for (var y = 24.0; y <= 48.0; y += 3.0)
        {
            dc.DrawLine(ArchiveTeethPen, new Point(30.0, y), new Point(34.0, y));
        }

        dc.DrawRoundedRectangle(ArchiveLidBrush, ArchiveEdgePen, new Rect(11.5, 11.5, 41, 11.5), 3.2, 3.2);
        var pull = new Rect(27.5, 17.0, 9, 13.5);
        dc.DrawRoundedRectangle(Brushes.White, ArchivePullPen, pull, 2.2, 2.2);
        dc.DrawEllipse(ArchiveEdgePen.Brush, null, new Point(32, 22.2), 1.5, 1.5);

        dc.Pop();
        dc.Pop();
    }

    private static void DrawComputer(DrawingContext dc, Rect box)
    {
        PushDesignBox(dc, box);

        // Ground shadow, stand and base, then the monitor and glossy blue screen.
        dc.DrawEllipse(ShadowFaint, null, new Point(32, 55.5), 22, 3.1);
        dc.DrawEllipse(ShadowSoft, null, new Point(32, 54.8), 18, 2.2);

        dc.DrawGeometry(ComputerBaseBrush, ArchiveEdgePen, ComputerStand);
        dc.DrawRoundedRectangle(ComputerBaseBrush, ArchiveEdgePen, new Rect(16.5, 50.2, 31, 5.2), 2.5, 2.5);
        dc.DrawRoundedRectangle(ComputerFrameBrush, ComputerFramePen, new Rect(5, 7.5, 54, 36.5), 5.6, 5.6);

        var screen = new Rect(8.5, 11, 47, 28.5);
        dc.DrawRoundedRectangle(ComputerScreenBrush, null, screen, 3.4, 3.4);
        var screenClip = new RectangleGeometry(screen, 3.4, 3.4);
        dc.PushClip(screenClip);
        dc.DrawRectangle(ComputerScreenGloss, null, new Rect(8.5, 11, 47, 15));
        dc.Pop();

        // A tiny white highlight looks like a reflection on the glass, not a logo.
        dc.PushOpacity(0.55);
        dc.PushClip(screenClip);
        dc.DrawEllipse(Brushes.White, null, new Point(19, 17), 10, 4.2);
        dc.Pop();
        dc.Pop();

        dc.Pop();
        dc.Pop();
    }

    private static void DrawFallback(DrawingContext dc, Rect box)
    {
        PushDesignBox(dc, box);

        var tile = new Rect(8, 8, 48, 48);
        dc.PushTransform(new TranslateTransform(0, 2.4));
        dc.DrawRoundedRectangle(ShadowSoft, null, tile, 12, 12);
        dc.Pop();
        dc.PushTransform(new TranslateTransform(0, 3.8));
        dc.DrawRoundedRectangle(ShadowFaint, null, tile, 12, 12);
        dc.Pop();

        dc.DrawRoundedRectangle(FallbackBrush, FallbackEdgePen, tile, 12, 12);

        // Neutral generic app-window mark (only used when a real icon could not be loaded).
        var inner = new Rect(20, 20, 24, 24);
        dc.DrawRoundedRectangle(FallbackGlyphFill, FallbackGlyphPen, inner, 4.5, 4.5);
        dc.DrawLine(FallbackGlyphPen, new Point(21, 27), new Point(43, 27));
        dc.DrawEllipse(FallbackGlyphPen.Brush, null, new Point(25.2, 24), 1.1, 1.1);
        dc.DrawEllipse(FallbackGlyphPen.Brush, null, new Point(28.8, 24), 1.1, 1.1);

        dc.Pop();
        dc.Pop();
    }

    private void DrawLabel(DrawingContext dc, double width, double height)
    {
        if (string.IsNullOrWhiteSpace(ItemName))
        {
            return;
        }

        var labelTop = Math.Min(LabelTop, Math.Max(30, height - (LabelLineHeight * 2) - 1));
        var labelHeight = Math.Max(0, height - labelTop - 1);
        if (labelHeight <= 0)
        {
            return;
        }

        var maxTextWidth = Math.Max(24, width - 6);
        var formatted = new FormattedText(
            ItemName,
            CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight,
            LabelTypeface,
            LabelFontSize,
            LabelBrush,
            VisualTreeHelper.GetDpi(this).PixelsPerDip)
        {
            TextAlignment = TextAlignment.Center,
            Trimming = TextTrimming.CharacterEllipsis,
            MaxTextWidth = maxTextWidth,
            MaxLineCount = 2,
            LineHeight = LabelLineHeight,
        };

        var originX = (width - maxTextWidth) / 2.0;
        var textGeometry = formatted.BuildGeometry(new Point(originX, labelTop));

        dc.PushClip(new RectangleGeometry(new Rect(0, labelTop, width, labelHeight)));

        // Tight dark contour plus a short downward shadow keeps white labels readable over bright
        // wallpaper without drawing any kind of solid box behind the text.
        dc.DrawGeometry(null, LabelShadowPen, textGeometry);
        dc.PushTransform(new TranslateTransform(0, 1.15));
        dc.DrawGeometry(LabelShadowBrush, null, textGeometry);
        dc.Pop();
        dc.DrawGeometry(LabelBrush, null, textGeometry);
        dc.Pop();
    }

    private void DrawProfileBadge(DrawingContext dc, Rect box, string label)
    {
        var radius = Math.Clamp(box.Width * 0.155, 6.5, 9.0);
        var center = new Point(
            box.Right - (radius * 1.02),
            box.Bottom - (radius * 1.08));

        // Soft shadow, white rim, then a compact blue profile disc.
        dc.DrawEllipse(BadgeShadowFaint, null, new Point(center.X, center.Y + 1.8), radius + 0.7, radius + 0.7);
        dc.DrawEllipse(BadgeShadowBrush, null, new Point(center.X, center.Y + 0.9), radius + 0.4, radius + 0.4);
        dc.DrawEllipse(Brushes.White, null, center, radius, radius);
        dc.DrawEllipse(BadgeFillBrush, BadgeEdgePen, center, radius - 1.55, radius - 1.55);

        var pixelsPerDip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var text = new FormattedText(
            label,
            CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            BadgeTypeface,
            radius * 1.08,
            Brushes.White,
            pixelsPerDip);
        var geometry = text.BuildGeometry(new Point(0, 0));
        var bounds = geometry.Bounds;
        if (bounds.Width <= 0 || bounds.Height <= 0)
        {
            return;
        }

        dc.PushTransform(new TranslateTransform(
            center.X - (bounds.Width / 2.0) - bounds.X,
            center.Y - (bounds.Height / 2.0) - bounds.Y));
        dc.DrawGeometry(Brushes.White, null, geometry);
        dc.Pop();
    }

    private static string? ProfileBadgeLabel(string name)
    {
        const string suffix = " - Chrome";
        if (name.Length <= suffix.Length
            || !name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var prefix = name[..^suffix.Length].Trim();
        foreach (var ch in prefix)
        {
            if (char.IsLetterOrDigit(ch))
            {
                return char.ToUpperInvariant(ch).ToString();
            }
        }

        return null;
    }

    protected override void OnMouseEnter(MouseEventArgs e)
    {
        base.OnMouseEnter(e);
        AnimateScale(1.055);
        InvalidateVisual();
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        AnimateScale(1.0);
        InvalidateVisual();
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        Pressed?.Invoke(this, e);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        Moved?.Invoke(this, e);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        Released?.Invoke(this, e);
    }

    private void AnimateScale(double target)
    {
        var animation = new DoubleAnimation(target, TimeSpan.FromMilliseconds(140))
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut },
        };
        animation.Freeze();
        _hoverScale.BeginAnimation(ScaleTransform.ScaleXProperty, animation);
        _hoverScale.BeginAnimation(ScaleTransform.ScaleYProperty, animation);
    }

    private static void PushDesignBox(DrawingContext dc, Rect box)
    {
        dc.PushTransform(new TranslateTransform(box.X, box.Y));
        var scale = box.Width / DesignSize;
        dc.PushTransform(new ScaleTransform(scale, scale));
    }

    private static Brush PillBrush(string label)
        => PillBrushes.TryGetValue(label, out var brush) ? brush : Frozen(Color.FromRgb(0x64, 0x74, 0x8B));

    private static Brush Gradient(params (double Offset, Color Color)[] stops)
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(0, 1),
        };
        foreach (var (offset, color) in stops)
        {
            brush.GradientStops.Add(new GradientStop(color, offset));
        }

        brush.Freeze();
        return brush;
    }

    private static Brush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private static Pen FrozenPen(Brush brush, double thickness)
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

    private static Geometry ParsePath(string data)
    {
        var geometry = Geometry.Parse(data);
        geometry.Freeze();
        return geometry;
    }
}
