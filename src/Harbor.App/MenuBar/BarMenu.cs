namespace Harbor.App.MenuBar;

/// <summary>One entry in a dropdown menu: a command, a separator, a header or a submenu.</summary>
public sealed class BarMenuItem
{
    public string Title { get; init; } = "";
    public string Shortcut { get; init; } = "";
    public bool IsSeparator { get; init; }
    public bool IsChecked { get; init; }
    public bool IsDisabled { get; init; }
    public bool IsHeader { get; init; }
    public IReadOnlyList<BarMenuItem> Children { get; init; } = [];
    public Action? Invoke { get; init; }

    public bool HasSubmenu => Children.Count > 0;

    public static BarMenuItem Separator() => new() { IsSeparator = true };

    public static BarMenuItem Header(string title) => new() { Title = title, IsHeader = true, IsDisabled = true };

    public static BarMenuItem Command(string title, Action? invoke, string shortcut = "", bool isChecked = false, bool isDisabled = false)
        => new()
        {
            Title = title,
            Shortcut = shortcut,
            Invoke = invoke,
            IsChecked = isChecked,
            IsDisabled = isDisabled || invoke is null,
        };

    public static BarMenuItem Submenu(string title, IReadOnlyList<BarMenuItem> children, bool isDisabled = false)
        => new() { Title = title, Children = children, IsDisabled = isDisabled };
}

/// <summary>A top-level menu shown next to the active app's name in the bar.</summary>
public sealed class BarMenu
{
    public string Id { get; init; } = "";
    public string Title { get; init; } = "";
    public IReadOnlyList<BarMenuItem> Items { get; init; } = [];
    public bool IsLive { get; init; }
}
