using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using YetAnotherTaskDrawer.Models;
using YetAnotherTaskDrawer.Native;

namespace YetAnotherTaskDrawer.Services;

public sealed class ShortcutService
{
    private readonly ConfigService _configService;
    private readonly IconGeneratorService _iconGenerator;

    public ShortcutService(ConfigService configService, IconGeneratorService iconGenerator)
    {
        _configService = configService;
        _iconGenerator = iconGenerator;
    }

    public string EnsureFolderShortcut(DrawerFolder folder)
    {
        var safeFolderId = SanitizeFolderId(folder.Id);
        var iconPath = _iconGenerator.EnsureFolderIcon(folder);
        var exePath = Environment.ProcessPath ?? Process.GetCurrentProcess().MainModule?.FileName
            ?? throw new InvalidOperationException("Could not resolve YetAnotherTaskDrawer executable path.");

        var safeName = SanitizeFileName(folder.Name);
        var shortcutPath = Path.Combine(_configService.ShortcutsDir, $"{safeName}.lnk");

        // Remove any old shortcut for this folder id if renamed
        CleanupStaleShortcutsForFolder(safeFolderId, shortcutPath);

        var link = (Win32Interop.IShellLinkW)new Win32Interop.ShellLink();
        try
        {
            link.SetPath(exePath);
            link.SetArguments($"--open \"{safeFolderId}\"");
            link.SetWorkingDirectory(Path.GetDirectoryName(exePath) ?? string.Empty);
            link.SetDescription($"YetAnotherTaskDrawer — {folder.Name}");
            link.SetIconLocation(iconPath, 0);

            // Set a unique AppUserModelID so Windows 11 keeps each pinned folder separate on the taskbar
            var propStore = (Win32Interop.IPropertyStore)link;
            var key = Win32Interop.PKEY_AppUserModel_ID;
            var propVal = Win32Interop.PROPVARIANT.FromString($"YetAnotherTaskDrawer.Folder.{safeFolderId}");
            try
            {
                propStore.SetValue(ref key, ref propVal);
                propStore.Commit();
            }
            finally
            {
                propVal.Dispose();
            }

            var persistFile = (Win32Interop.IPersistFile)link;
            persistFile.Save(shortcutPath, true);
        }
        finally
        {
            Marshal.ReleaseComObject(link);
        }

        // Also update any already-pinned copy in Windows Taskbar User Pinned folder so icon/name changes apply immediately
        SyncPinnedTaskbarShortcut(folder, exePath, iconPath);

        return shortcutPath;
    }

    public void DeleteFolderArtifacts(string folderId)
    {
        var safeFolderId = SanitizeFolderId(folderId);
        if (Directory.Exists(_configService.IconsDir))
        {
            foreach (var ico in Directory.EnumerateFiles(_configService.IconsDir, $"folder_{safeFolderId}*.ico"))
            {
                try { File.Delete(ico); } catch { }
            }
        }

        CleanupStaleShortcutsForFolder(safeFolderId, keepPath: null);
    }

    private static void SyncPinnedTaskbarShortcut(DrawerFolder folder, string exePath, string iconPath)
    {
        var pinnedDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            @"Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar");

        if (!Directory.Exists(pinnedDir)) return;

        var safeFolderId = SanitizeFolderId(folder.Id);
        bool updatedAny = false;
        foreach (var lnkPath in Directory.EnumerateFiles(pinnedDir, "*.lnk"))
        {
            try
            {
                var args = ReadShortcutArguments(lnkPath);
                if (!args.Contains(safeFolderId, StringComparison.OrdinalIgnoreCase))
                    continue;

                var link = (Win32Interop.IShellLinkW)new Win32Interop.ShellLink();
                try
                {
                    var persist = (Win32Interop.IPersistFile)link;
                    persist.Load(lnkPath, 0);
                    link.SetPath(exePath);
                    link.SetArguments($"--open \"{safeFolderId}\"");
                    link.SetDescription($"YetAnotherTaskDrawer — {folder.Name}");
                    link.SetIconLocation(iconPath, 0);
                    persist.Save(lnkPath, true);
                    updatedAny = true;
                }
                finally
                {
                    Marshal.ReleaseComObject(link);
                }
            }
            catch
            {
                // Ignore if Explorer briefly locks the pinned shortcut
            }
        }

        if (updatedAny)
        {
            Win32Interop.SHChangeNotify(Win32Interop.SHCNE_ASSOCCHANGED, Win32Interop.SHCNF_IDLIST, IntPtr.Zero, IntPtr.Zero);
        }
    }

    public void RevealShortcutInExplorer(DrawerFolder folder)
    {
        var shortcutPath = EnsureFolderShortcut(folder);
        Process.Start(new ProcessStartInfo
        {
            FileName = "explorer.exe",
            Arguments = $"/select,\"{shortcutPath}\"",
            UseShellExecute = true
        });
    }

    private void CleanupStaleShortcutsForFolder(string folderId, string? keepPath)
    {
        if (!Directory.Exists(_configService.ShortcutsDir)) return;

        foreach (var lnk in Directory.EnumerateFiles(_configService.ShortcutsDir, "*.lnk"))
        {
            if (keepPath is not null && string.Equals(lnk, keepPath, StringComparison.OrdinalIgnoreCase))
                continue;

            try
            {
                var args = ReadShortcutArguments(lnk);
                if (args.Contains(folderId, StringComparison.OrdinalIgnoreCase))
                {
                    File.Delete(lnk);
                }
            }
            catch
            {
                // Ignore locked shortcuts
            }
        }
    }

    private static string ReadShortcutArguments(string lnkPath)
    {
        var link = (Win32Interop.IShellLinkW)new Win32Interop.ShellLink();
        try
        {
            var persist = (Win32Interop.IPersistFile)link;
            persist.Load(lnkPath, 0);
            var sb = new System.Text.StringBuilder(512);
            link.GetArguments(sb, sb.Capacity);
            return sb.ToString();
        }
        finally
        {
            Marshal.ReleaseComObject(link);
        }
    }

    private static string SanitizeFolderId(string folderId)
    {
        if (string.IsNullOrWhiteSpace(folderId))
            return "default";

        var cleaned = new string(folderId.Where(c => char.IsLetterOrDigit(c) || c == '-' || c == '_').ToArray());
        return string.IsNullOrWhiteSpace(cleaned) ? "default" : cleaned;
    }

    private static string SanitizeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(name.Select(c => invalid.Contains(c) ? '_' : c).ToArray()).Trim();
        return string.IsNullOrWhiteSpace(cleaned) ? "Pasta" : cleaned;
    }
}
