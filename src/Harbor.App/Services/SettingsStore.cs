using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Harbor.Core;

namespace Harbor.App.Services;

public sealed class SettingsStore
{
    public SettingsStore(string? directory = null)
    {
        DirectoryPath = directory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "Harbor");
        FilePath = Path.Combine(DirectoryPath, "settings.json");
        Existed = File.Exists(FilePath);
        Settings = Load();

        // Settings files written before a section existed (Phase 2 added "general", Phase 4 added
        // "menuBar", Phase 6 added "desktop") are saved once so the new defaults are written out
        // and easy to discover and edit.
        if (Existed && (_missingGeneralSection || _missingTaskbarSection || _missingMenuBarSection || _missingDesktopSection || _dockStyleOutdated))
        {
            try
            {
                Save();
            }
            catch (Exception ex)
            {
                Log.Warn("Could not update settings.json to the current format", ex);
            }
        }
    }

    private bool _missingGeneralSection;
    private bool _missingTaskbarSection;
    private bool _missingMenuBarSection;
    private bool _missingDesktopSection;
    private bool _dockStyleOutdated;

    public string DirectoryPath { get; }
    public string FilePath { get; }
    public bool Existed { get; }
    public HarborSettings Settings { get; private set; }

    public void Reload()
    {
        Settings = Load();
    }

    public void Save()
    {
        Settings.Normalize();
        Directory.CreateDirectory(DirectoryPath);
        // Atomic swap so a crash mid-write cannot corrupt settings.json (a malformed file would
        // fall back to defaults, silently turning startup and desktop-mode options back on).
        var tempPath = FilePath + ".tmp";
        File.WriteAllText(tempPath, SettingsJson.Serialize(Settings), new UTF8Encoding(false));
        File.Move(tempPath, FilePath, overwrite: true);
    }

    private HarborSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var json = File.ReadAllText(FilePath, Encoding.UTF8);
                _missingGeneralSection = json.IndexOf("\"general\"", StringComparison.OrdinalIgnoreCase) < 0;
                _missingTaskbarSection = json.IndexOf("\"taskbar\"", StringComparison.OrdinalIgnoreCase) < 0;
                _missingMenuBarSection = json.IndexOf("\"menuBar\"", StringComparison.OrdinalIgnoreCase) < 0;
                _missingDesktopSection = json.IndexOf("\"desktop\"", StringComparison.OrdinalIgnoreCase) < 0;
                _dockStyleOutdated = !Regex.IsMatch(
                    json,
                    "\"styleVersion\"\\s*:\\s*" + DockSettings.CurrentStyleVersion + "\\b",
                    RegexOptions.IgnoreCase);
                return SettingsJson.Deserialize(json);
            }
        }
        catch (Exception ex)
        {
            Log.Warn("Could not read settings, using defaults", ex);
        }

        var settings = new HarborSettings();
        settings.Normalize();
        return settings;
    }
}
