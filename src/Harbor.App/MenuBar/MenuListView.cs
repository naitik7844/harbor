using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Harbor.App.Services;

namespace Harbor.App.MenuBar;

/// <summary>One clickable row in a dropdown menu.</summary>
public sealed class MenuRow : Border
{
    public required BarMenuItem Item { get; init; }
    public required TextBlock TitleText { get; init; }
    public required TextBlock ShortcutText { get; init; }
    public Path? CheckPath { get; init; }
    public Path? ChevronPath { get; init; }
    public bool Highlighted { get; set; }
}

/// <summary>
/// Vertical list of menu items rendered as macOS-style rows: a rounded accent highlight on the
/// hovered row, a checkmark column, right-aligned shortcuts and a chevron for submenus.
/// </summary>
public sealed class MenuListView : StackPanel
{
    private static readonly Brush HoverSecondary = Freeze(0xCC, 0xFF, 0xFF, 0xFF);

    private readonly ThemeService _theme;
    private readonly List<MenuRow> _rows = [];
    private readonly List<Border> _separators = [];
    private readonly List<TextBlock> _headers = [];
    private MenuRow? _hovered;
    private MenuRow? _submenuRow;

    public MenuListView(ThemeService theme, IReadOnlyList<BarMenuItem> items, double minWidth = 205)
    {
        _theme = theme;
        Orientation = Orientation.Vertical;
        MinWidth = minWidth;
        Margin = new Thickness(0, 5, 0, 5);
        Background = Brushes.Transparent;
        Build(items);
        ApplyTheme();
    }

    public event Action<MenuRow>? RowHovered;

    public event Action<MenuRow>? RowClicked;

    public void SetHovered(MenuRow? row)
    {
        _hovered = row;
        ApplyHighlights();
    }

    public void SetSubmenuRow(MenuRow? row)
    {
        _submenuRow = row;
        ApplyHighlights();
    }

    public void ApplyTheme()
    {
        var palette = _theme.Palette;
        foreach (var separator in _separators)
        {
            separator.Background = palette.PopupSeparator;
        }

        foreach (var header in _headers)
        {
            header.Foreground = palette.PopupMuted;
        }

        ApplyHighlights();
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        _hovered = null;
        ApplyHighlights();
    }

    private void ApplyHighlights()
    {
        var palette = _theme.Palette;
        foreach (var row in _rows)
        {
            var hot = !row.Item.IsDisabled && (ReferenceEquals(row, _hovered) || ReferenceEquals(row, _submenuRow));
            row.Highlighted = hot;
            row.Background = hot ? palette.Accent : Brushes.Transparent;
            row.TitleText.Foreground = hot ? Brushes.White : row.Item.IsDisabled ? palette.TextDisabled : palette.TextPrimary;
            row.ShortcutText.Foreground = hot ? HoverSecondary : palette.PopupMuted;
            if (row.CheckPath is not null)
            {
                row.CheckPath.Stroke = hot ? Brushes.White : palette.TextPrimary;
            }

            if (row.ChevronPath is not null)
            {
                row.ChevronPath.Stroke = hot ? HoverSecondary : palette.PopupMuted;
            }
        }
    }

    private void Build(IReadOnlyList<BarMenuItem> items)
    {
        foreach (var item in items)
        {
            if (item.IsSeparator)
            {
                var separator = new Border
                {
                    Height = 1,
                    Margin = new Thickness(10, 5, 10, 5),
                    SnapsToDevicePixels = true,
                };
                _separators.Add(separator);
                Children.Add(separator);
                continue;
            }

            if (item.IsHeader)
            {
                var header = new TextBlock
                {
                    Text = item.Title,
                    FontFamily = BarFonts.Ui,
                    FontSize = 11.5,
                    FontWeight = FontWeights.SemiBold,
                    Margin = new Thickness(13, 7, 10, 3),
                };
                _headers.Add(header);
                Children.Add(header);
                continue;
            }

            Children.Add(CreateRow(item));
        }
    }

    private MenuRow CreateRow(BarMenuItem item)
    {
        var title = new TextBlock
        {
            Text = item.Title,
            FontFamily = BarFonts.Ui,
            FontSize = 13,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        var shortcut = new TextBlock
        {
            Text = item.Shortcut,
            FontFamily = BarFonts.Ui,
            FontSize = 12.5,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(28, 0, 4, 0),
            HorizontalAlignment = HorizontalAlignment.Right,
        };

        Path? check = null;
        if (item.IsChecked)
        {
            check = new Path
            {
                Data = Geometry.Parse("M 0.5,5 L 4,8.5 L 9.5,1.5"),
                Width = 11,
                Height = 10,
                Stretch = Stretch.Uniform,
                StrokeThickness = 1.7,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            };
        }

        Path? chevron = null;
        if (item.HasSubmenu)
        {
            chevron = new Path
            {
                Data = Geometry.Parse("M 1,1 L 5.2,5.4 L 1,9.8"),
                Width = 5.5,
                Height = 9.5,
                Stretch = Stretch.Uniform,
                StrokeThickness = 1.6,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0),
            };
        }

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(26) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(chevron is not null ? 20 : 6) });
        if (check is not null)
        {
            Grid.SetColumn(check, 0);
            grid.Children.Add(check);
        }

        Grid.SetColumn(title, 1);
        grid.Children.Add(title);
        Grid.SetColumn(shortcut, 2);
        grid.Children.Add(shortcut);
        if (chevron is not null)
        {
            Grid.SetColumn(chevron, 3);
            grid.Children.Add(chevron);
        }

        var row = new MenuRow
        {
            Item = item,
            TitleText = title,
            ShortcutText = shortcut,
            CheckPath = check,
            ChevronPath = chevron,
            Height = 26,
            CornerRadius = new CornerRadius(5),
            Margin = new Thickness(5, 0, 5, 0),
            Background = Brushes.Transparent,
            SnapsToDevicePixels = true,
            Child = grid,
        };
        _rows.Add(row);

        if (!item.IsDisabled)
        {
            row.MouseEnter += (_, _) =>
            {
                SetHovered(row);
                RowHovered?.Invoke(row);
            };
            row.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                RowClicked?.Invoke(row);
            };
        }

        return row;
    }

    private static Brush Freeze(byte a, byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
        brush.Freeze();
        return brush;
    }
}
