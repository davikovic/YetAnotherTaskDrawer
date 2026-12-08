using System.IO;
using YetAnotherTaskDrawer.Models;

namespace YetAnotherTaskDrawer.Services;

public sealed class RealFolderService
{
    public List<DrawerItem> ListDirectoryItems(string directoryPath)
    {
        var result = new List<DrawerItem>();
        if (string.IsNullOrWhiteSpace(directoryPath) || !Directory.Exists(directoryPath))
            return result;

        try
        {
            var dirInfo = new DirectoryInfo(directoryPath);

            var directories = dirInfo
                .EnumerateDirectories()
                .Where(d => !IsHiddenOrSystem(d.Attributes))
                .OrderBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase);

            foreach (var dir in directories)
            {
                result.Add(new DrawerItem
                {
                    Id = dir.FullName,
                    Name = dir.Name,
                    TargetPath = dir.FullName,
                    IsDirectory = true
                });
            }

            var files = dirInfo
                .EnumerateFiles()
                .Where(f => !IsHiddenOrSystem(f.Attributes) &&
                            !string.Equals(f.Name, "desktop.ini", StringComparison.OrdinalIgnoreCase))
                .OrderBy(f => f.Name, StringComparer.CurrentCultureIgnoreCase);

            foreach (var file in files)
            {
                var displayName = file.Extension.Equals(".lnk", StringComparison.OrdinalIgnoreCase)
                    ? Path.GetFileNameWithoutExtension(file.Name)
                    : file.Name;

                result.Add(new DrawerItem
                {
                    Id = file.FullName,
                    Name = displayName,
                    TargetPath = file.FullName,
                    IsDirectory = false
                });
            }
        }
        catch
        {
            // Directory access denied or disappeared
        }

        return result;
    }

    public int CopyDroppedEntriesIntoDirectory(IEnumerable<string> sourcePaths, string destinationDirectory)
    {
        if (!Directory.Exists(destinationDirectory))
            return 0;

        int copied = 0;
        foreach (var src in sourcePaths)
        {
            try
            {
                if (File.Exists(src))
                {
                    var destFile = GetUniqueDestinationPath(destinationDirectory, Path.GetFileName(src), isDirectory: false);
                    if (!string.Equals(Path.GetFullPath(src), Path.GetFullPath(destFile), StringComparison.OrdinalIgnoreCase))
                    {
                        File.Copy(src, destFile, overwrite: false);
                        copied++;
                    }
                }
                else if (Directory.Exists(src))
                {
                    if ((File.GetAttributes(src) & FileAttributes.ReparsePoint) != 0)
                        continue;

                    var folderName = new DirectoryInfo(src).Name;
                    var destDir = GetUniqueDestinationPath(destinationDirectory, folderName, isDirectory: true);
                    if (!destDir.StartsWith(Path.GetFullPath(src) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(Path.GetFullPath(src), Path.GetFullPath(destDir), StringComparison.OrdinalIgnoreCase))
                    {
                        CopyDirectoryRecursive(src, destDir);
                        copied++;
                    }
                }
            }
            catch
            {
                // Skip individual failures without aborting batch
            }
        }

        return copied;
    }

    private static bool IsHiddenOrSystem(FileAttributes attrs)
        => (attrs & (FileAttributes.Hidden | FileAttributes.System)) != 0;

    private static string GetUniqueDestinationPath(string destDir, string name, bool isDirectory)
    {
        var candidate = Path.Combine(destDir, name);
        if (!File.Exists(candidate) && !Directory.Exists(candidate))
            return candidate;

        var baseName = isDirectory ? name : Path.GetFileNameWithoutExtension(name);
        var ext = isDirectory ? string.Empty : Path.GetExtension(name);

        int counter = 2;
        while (true)
        {
            candidate = Path.Combine(destDir, $"{baseName} ({counter}){ext}");
            if (!File.Exists(candidate) && !Directory.Exists(candidate))
                return candidate;
            counter++;
        }
    }

    private static void CopyDirectoryRecursive(string sourceDir, string destDir)
    {
        Directory.CreateDirectory(destDir);
        foreach (var file in Directory.EnumerateFiles(sourceDir))
        {
            File.Copy(file, Path.Combine(destDir, Path.GetFileName(file)), overwrite: false);
        }
        foreach (var subDir in Directory.EnumerateDirectories(sourceDir))
        {
            var attrs = File.GetAttributes(subDir);
            if ((attrs & FileAttributes.ReparsePoint) != 0)
                continue;

            CopyDirectoryRecursive(subDir, Path.Combine(destDir, Path.GetFileName(subDir)));
        }
    }
}
