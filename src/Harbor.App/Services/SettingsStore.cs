using System.IO;
using System.Text;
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

        // Settings files written before Phase 2 have no "general" section. Save once so the new
        // default (startWithWindows: true) is written out and easy to discover and edit.
        if (Existed && _missingGeneralSection)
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
        File.WriteAllText(FilePath, SettingsJson.Serialize(Settings), new UTF8Encoding(false));
    }

    private HarborSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var json = File.ReadAllText(FilePath, Encoding.UTF8);
                _missingGeneralSection = json.IndexOf("\"general\"", StringComparison.OrdinalIgnoreCase) < 0;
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
