using Harbor.App.Dialogs;
using Harbor.App.Services;
using Harbor.App.Interop;

namespace Harbor.App.MenuBar;

/// <summary>
/// Harbor's own shell commands surfaced in the Living Orb menu, since the native taskbar (and the
/// tray icon that lives on it) is hidden while Harbor runs.
/// </summary>
public sealed class HarborShellActions
{
    public required Func<bool> IsTaskbarHidden { get; init; }
    public required Action<bool> SetTaskbarHidden { get; init; }
    public required Action ToggleAppearance { get; init; }
    public required Func<bool> GetAutoTidyIcons { get; init; }
    public required Action<bool> SetAutoTidyIcons { get; init; }
    public required Action RestoreIconLayout { get; init; }
    public required Func<bool> HasIconBackup { get; init; }
    public required Action OpenSettingsFile { get; init; }
    public required Action Quit { get; init; }
}

/// <summary>The quick menu behind the Living Orb: real session, appearance and shell actions, with destructive ones confirmed.</summary>
internal static class HarborMenuBuilder
{
    public const string MenuId = "__harbor__";

    public static BarMenu Build(
        ThemeService theme,
        Action showAbout,
        Action openLaunchpad,
        Func<string, Task> launchSettings,
        Func<Task> openTaskManager,
        HarborShellActions shell)
        => new()
        {
            Id = MenuId,
            Title = "Harbor",
            Items =
            [
                BarMenuItem.Command("About This PC", showAbout),
                BarMenuItem.Command("Launchpad", openLaunchpad),
                BarMenuItem.Command(
                    theme.Palette.Theme == AppTheme.Dark ? "Switch to Light Appearance" : "Switch to Dark Appearance",
                    shell.ToggleAppearance),
                BarMenuItem.Separator(),
                BarMenuItem.Command(
                    "macOS Desktop Mode",
                    () => shell.SetTaskbarHidden(!shell.IsTaskbarHidden()),
                    isChecked: shell.IsTaskbarHidden()),
                BarMenuItem.Command(
                    "Tidy Desktop Icons",
                    () => shell.SetAutoTidyIcons(!shell.GetAutoTidyIcons()),
                    isChecked: shell.GetAutoTidyIcons()),
                BarMenuItem.Command(
                    "Restore Icon Layout",
                    shell.RestoreIconLayout,
                    isDisabled: !shell.HasIconBackup()),
                BarMenuItem.Command("Open Settings File", shell.OpenSettingsFile),
                BarMenuItem.Separator(),
                BarMenuItem.Command("System Settings.", () => _ = launchSettings("ms-settings:")),
                BarMenuItem.Separator(),
                BarMenuItem.Command("Force Quit.", () => _ = openTaskManager()),
                BarMenuItem.Separator(),
                BarMenuItem.Command("Sleep", () => SystemActions.Sleep()),
                BarMenuItem.Command("Restart.", () => ConfirmThen(
                    theme,
                    "Restart this PC?",
                    "Your PC will restart immediately. Save any open work first.",
                    "Restart",
                    SystemActions.Restart)),
                BarMenuItem.Command("Shut Down.", () => ConfirmThen(
                    theme,
                    "Shut down this PC?",
                    "Your PC will shut down immediately. Save any open work first.",
                    "Shut Down",
                    SystemActions.ShutDown)),
                BarMenuItem.Separator(),
                BarMenuItem.Command("Lock Screen", () => SystemActions.LockScreen(), shortcut: "Win+L"),
                BarMenuItem.Command("Sign Out.", () => ConfirmThen(
                    theme,
                    "Sign out of Windows?",
                    "All apps will close and you will be signed out.",
                    "Sign Out",
                    SystemActions.SignOut)),
                BarMenuItem.Separator(),
                BarMenuItem.Command("Quit Harbor", shell.Quit),
            ],
        };

    private static void ConfirmThen(ThemeService theme, string title, string message, string confirmLabel, Func<bool> action)
    {
        if (ConfirmDialog.Ask(theme, title, message, confirmLabel, destructive: true))
        {
            action();
        }
    }
}
