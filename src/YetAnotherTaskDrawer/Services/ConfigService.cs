using System.IO;
using System.Text.Json;
using YetAnotherTaskDrawer.Models;

namespace YetAnotherTaskDrawer.Services;

public sealed class ConfigService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    public string AppDataDir { get; }
    public string ConfigFilePath { get; }
    public string IconsDir { get; }
    public string ShortcutsDir { get; }

    public AppConfig Config { get; private set; } = new();

    public event Action? ConfigChanged;

    public ConfigService()
    {
        var overrideDir = Environment.GetEnvironmentVariable("YATD_DATA_DIR");
        AppDataDir = !string.IsNullOrWhiteSpace(overrideDir)
            ? Path.GetFullPath(overrideDir.Trim())
            : Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "YetAnotherTaskDrawer");
        ConfigFilePath = Path.Combine(AppDataDir, "config.json");
        IconsDir = Path.Combine(AppDataDir, "Icons");
        ShortcutsDir = Path.Combine(AppDataDir, "Shortcuts");

        Directory.CreateDirectory(AppDataDir);
        Directory.CreateDirectory(IconsDir);
        Directory.CreateDirectory(ShortcutsDir);

        // One-time seamless migration from legacy TaskbarDrawer config when running normally
        if (string.IsNullOrWhiteSpace(overrideDir) && !File.Exists(ConfigFilePath))
        {
            var legacyConfigPath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "TaskbarDrawer",
                "config.json");
            if (File.Exists(legacyConfigPath))
            {
                try
                {
                    File.Copy(legacyConfigPath, ConfigFilePath, overwrite: false);
                }
                catch
                {
                    // Ignore migration failure and fall back to default config
                }
            }
        }
    }

    public void Load()
    {
        if (File.Exists(ConfigFilePath))
        {
            try
            {
                var json = File.ReadAllText(ConfigFilePath);
                var loaded = JsonSerializer.Deserialize<AppConfig>(json, JsonOptions);
                if (loaded is not null)
                {
                    Config = loaded;
                    Config.Folders ??= new List<DrawerFolder>();
                    foreach (var folder in Config.Folders)
                    {
                        folder.Items ??= new List<DrawerItem>();
                    }
                    return;
                }
            }
            catch
            {
                // Fall back to default config if corrupted
            }
        }

        Config = CreateDefaultConfig();
        Save();
    }

    public void Save()
    {
        Directory.CreateDirectory(AppDataDir);
        var tempPath = ConfigFilePath + ".tmp";
        var json = JsonSerializer.Serialize(Config, JsonOptions);
        File.WriteAllText(tempPath, json);
        File.Move(tempPath, ConfigFilePath, overwrite: true);
        ConfigChanged?.Invoke();
    }

    public DrawerFolder? GetFolder(string id)
        => Config.Folders.FirstOrDefault(f => string.Equals(f.Id, id, StringComparison.OrdinalIgnoreCase));

    private static AppConfig CreateDefaultConfig()
    {
        var folders = new List<DrawerFolder>
        {
            new()
            {
                Name = "Gaveta",
                Mode = FolderMode.Collection,
                ViewMode = FlyoutViewMode.Grid,
                AccentColor = "#3B82F6",
                Items = new List<DrawerItem>()
            }
        };

        var downloadsPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            "Downloads");

        if (Directory.Exists(downloadsPath))
        {
            folders.Add(new DrawerFolder
            {
                Name = "Downloads",
                Mode = FolderMode.RealFolder,
                RealFolderPath = downloadsPath,
                ViewMode = FlyoutViewMode.List,
                AccentColor = "#10B981"
            });
        }

        return new AppConfig
        {
            Theme = ThemePreference.System,
            Folders = folders
        };
    }
}
