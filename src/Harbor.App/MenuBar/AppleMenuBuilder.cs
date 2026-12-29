using Harbor.App.Dialogs;
using Harbor.App.Services;
using Harbor.App.Interop;

namespace Harbor.App.MenuBar;

/// <summary>The menu behind the logo: real session and power actions, each confirmed when destructive.</summary>
internal static class AppleMenuBuilder
{
    public const string MenuId = "__apple__";

    public static BarMenu Build(
        ThemeService theme,
        Action showAbout,
        Action openLaunchpad,
        Func<string, Task> launchSettings,
        Func<Task> openTaskManager)
        => new()
        {
            Id = MenuId,
            Title = "Harbor",
            Items =
            [
                BarMenuItem.Command("About This PC", showAbout),
                BarMenuItem.Command("Launchpad", openLaunchpad),
                BarMenuItem.Separator(),
                BarMenuItem.Command("System Settings…", () => _ = launchSettings("ms-settings:")),
                BarMenuItem.Separator(),
                BarMenuItem.Command("Force Quit…", () => _ = openTaskManager()),
                BarMenuItem.Separator(),
                BarMenuItem.Command("Sleep", () => SystemActions.Sleep()),
                BarMenuItem.Command("Restart…", () => ConfirmThen(
                    theme,
                    "Restart this PC?",
                    "Your PC will restart immediately. Save any open work first.",
                    "Restart",
                    SystemActions.Restart)),
                BarMenuItem.Command("Shut Down…", () => ConfirmThen(
                    theme,
                    "Shut down this PC?",
                    "Your PC will shut down immediately. Save any open work first.",
                    "Shut Down",
                    SystemActions.ShutDown)),
                BarMenuItem.Separator(),
                BarMenuItem.Command("Lock Screen", () => SystemActions.LockScreen(), shortcut: "Win+L"),
                BarMenuItem.Command("Sign Out…", () => ConfirmThen(
                    theme,
                    "Sign out of Windows?",
                    "All apps will close and you will be signed out.",
                    "Sign Out",
                    SystemActions.SignOut)),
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
