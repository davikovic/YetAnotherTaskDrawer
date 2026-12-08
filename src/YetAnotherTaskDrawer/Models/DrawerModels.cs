using System.Text.Json.Serialization;

namespace YetAnotherTaskDrawer.Models;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum FolderMode
{
    Collection,
    RealFolder
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum FlyoutViewMode
{
    Grid,
    List
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ThemePreference
{
    System,
    Dark,
    Light
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum FolderIconPreset
{
    Folder,
    Robot,
    Joystick,
    Wrench,
    Terminal,
    Briefcase,
    Book,
    Chat,
    Palette,
    Music,
    Play,
    Globe,
    Bolt,
    Shield,
    Star,
    Cloud
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum FolderIconStyle
{
    FolderBadge,
    Tile
}

public sealed record IconPresetInfo(FolderIconPreset Preset, string DisplayName, string Description);

public static class IconPresetCatalog
{
    public static IReadOnlyList<IconPresetInfo> All { get; } =
    [
        new(FolderIconPreset.Folder, "Pasta", "Pasta padrão para uso geral"),
        new(FolderIconPreset.Robot, "Robô", "IA, automações, agentes e bots"),
        new(FolderIconPreset.Joystick, "Joystick", "Jogos, launchers e emuladores"),
        new(FolderIconPreset.Wrench, "Utilitários", "Ferramentas e utilitários do sistema"),
        new(FolderIconPreset.Terminal, "Terminal", "Desenvolvimento, IDEs e CLI"),
        new(FolderIconPreset.Briefcase, "Trabalho", "Apps corporativos e produtividade"),
        new(FolderIconPreset.Book, "Estudos", "Cursos, leitura e anotações"),
        new(FolderIconPreset.Chat, "Comunicação", "Chat, mensagens e reuniões"),
        new(FolderIconPreset.Palette, "Design", "Design, edição de imagem e 3D"),
        new(FolderIconPreset.Music, "Áudio", "Música, podcasts e DAWs"),
        new(FolderIconPreset.Play, "Mídia", "Vídeo, players e streaming"),
        new(FolderIconPreset.Globe, "Web", "Navegadores e links rápidos"),
        new(FolderIconPreset.Bolt, "Ações Rápidas", "Atalhos frequentes e scripts"),
        new(FolderIconPreset.Shield, "Segurança", "Senhas, VPN e autenticação"),
        new(FolderIconPreset.Star, "Favoritos", "Essenciais do dia a dia"),
        new(FolderIconPreset.Cloud, "Nuvem", "Armazenamento, sync e backups")
    ];

    public static IconPresetInfo GetInfo(FolderIconPreset preset)
        => All.FirstOrDefault(p => p.Preset == preset) ?? All[0];
}

public sealed class DrawerItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = string.Empty;
    public string TargetPath { get; set; } = string.Empty;
    public string? Arguments { get; set; }
    public string? WorkingDirectory { get; set; }
    public bool IsUrl { get; set; }
    public bool IsDirectory { get; set; }
    public string? CustomIconPath { get; set; }
}

public sealed class DrawerFolder
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..12];
    public string Name { get; set; } = "Nova Pasta";
    public FolderMode Mode { get; set; } = FolderMode.Collection;
    public string? RealFolderPath { get; set; }
    public FlyoutViewMode ViewMode { get; set; } = FlyoutViewMode.Grid;
    public string AccentColor { get; set; } = "#3B82F6";
    public FolderIconPreset IconPreset { get; set; } = FolderIconPreset.Folder;
    public FolderIconStyle IconStyle { get; set; } = FolderIconStyle.FolderBadge;
    public string? CustomIconSourcePath { get; set; }
    public List<DrawerItem> Items { get; set; } = new();
}

public sealed class AppConfig
{
    public ThemePreference Theme { get; set; } = ThemePreference.System;
    public List<DrawerFolder> Folders { get; set; } = new();
}
