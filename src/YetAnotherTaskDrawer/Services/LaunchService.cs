using System.Diagnostics;
using System.IO;
using YetAnotherTaskDrawer.Models;

namespace YetAnotherTaskDrawer.Services;

public sealed class LaunchService
{
    public bool LaunchItem(DrawerItem item)
    {
        if (string.IsNullOrWhiteSpace(item.TargetPath))
            return false;

        if (item.IsUrl && !IsAllowedHttpUrl(item.TargetPath))
            return false;

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = item.TargetPath,
                Arguments = item.Arguments ?? string.Empty,
                UseShellExecute = true
            };

            if (!item.IsUrl && !string.IsNullOrWhiteSpace(item.WorkingDirectory) && Directory.Exists(item.WorkingDirectory))
            {
                psi.WorkingDirectory = item.WorkingDirectory;
            }
            else if (!item.IsUrl && !item.IsDirectory && File.Exists(item.TargetPath))
            {
                psi.WorkingDirectory = Path.GetDirectoryName(item.TargetPath) ?? string.Empty;
            }

            Process.Start(psi);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public void OpenInExplorer(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;

        try
        {
            if (Directory.Exists(path))
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    Arguments = $"\"{path}\"",
                    UseShellExecute = true
                });
            }
            else if (File.Exists(path))
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    Arguments = $"/select,\"{path}\"",
                    UseShellExecute = true
                });
            }
        }
        catch
        {
        }
    }

    public static DrawerItem CreateFromPath(string path)
    {
        bool isDir = Directory.Exists(path);
        string name;
        if (isDir)
        {
            var info = new DirectoryInfo(path);
            name = string.IsNullOrWhiteSpace(info.Name) ? path : info.Name;
        }
        else
        {
            var ext = Path.GetExtension(path);
            name = ext.Equals(".lnk", StringComparison.OrdinalIgnoreCase) || ext.Equals(".exe", StringComparison.OrdinalIgnoreCase)
                ? Path.GetFileNameWithoutExtension(path)
                : Path.GetFileName(path);
        }

        return new DrawerItem
        {
            Name = name,
            TargetPath = path,
            IsDirectory = isDir,
            IsUrl = false
        };
    }

    public static DrawerItem CreateFromUrl(string url, string? title = null)
    {
        var normalized = url.Trim();
        if (!normalized.Contains("://", StringComparison.Ordinal))
        {
            normalized = "https://" + normalized;
        }

        if (!IsAllowedHttpUrl(normalized))
        {
            throw new ArgumentException("Only http:// and https:// URLs are supported.", nameof(url));
        }

        var displayName = string.IsNullOrWhiteSpace(title)
            ? (Uri.TryCreate(normalized, UriKind.Absolute, out var uri) ? uri.Host : normalized)
            : title.Trim();

        return new DrawerItem
        {
            Name = displayName,
            TargetPath = normalized,
            IsUrl = true,
            IsDirectory = false
        };
    }

    public static bool IsAllowedHttpUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return false;
        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri)) return false;
        return string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
            || string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);
    }
}
