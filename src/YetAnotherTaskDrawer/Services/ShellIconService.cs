using System.Collections.Concurrent;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using YetAnotherTaskDrawer.Models;
using YetAnotherTaskDrawer.Native;

namespace YetAnotherTaskDrawer.Services;

public sealed class ShellIconService
{
    private readonly ConcurrentDictionary<string, ImageSource?> _cache = new(StringComparer.OrdinalIgnoreCase);

    public ImageSource? GetItemIcon(DrawerItem item)
    {
        if (!string.IsNullOrWhiteSpace(item.CustomIconPath) && File.Exists(item.CustomIconPath))
        {
            return _cache.GetOrAdd($"custom:{item.CustomIconPath}", _ => LoadImageFile(item.CustomIconPath));
        }

        if (item.IsUrl)
        {
            return _cache.GetOrAdd("url:default", _ => GetShellIcon(".url", isDirectory: false, useFileAttributes: true));
        }

        var path = item.TargetPath;
        if (string.IsNullOrWhiteSpace(path))
            return null;

        bool exists = item.IsDirectory ? Directory.Exists(path) : File.Exists(path);
        if (exists)
        {
            // For .lnk shortcuts, resolve target/icon location so we get a crisp icon without the white shortcut arrow overlay
            if (!item.IsDirectory && path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
            {
                return _cache.GetOrAdd($"lnk:{path}", _ => GetCleanShortcutIcon(path) ?? GetShellIcon(path, false, useFileAttributes: false));
            }

            return _cache.GetOrAdd($"path:{path}", _ => GetShellIcon(path, item.IsDirectory, useFileAttributes: false));
        }

        // Fallback by extension if target is temporarily unavailable
        var ext = Path.GetExtension(path);
        var key = item.IsDirectory ? "attr:dir" : $"attr:{ext}";
        return _cache.GetOrAdd(key, _ => GetShellIcon(string.IsNullOrEmpty(ext) ? "file" : ext, item.IsDirectory, useFileAttributes: true));
    }

    public ImageSource? LoadIcoPreview(string icoPath)
    {
        if (!File.Exists(icoPath)) return null;
        try
        {
            var bytes = File.ReadAllBytes(icoPath);
            using var ms = new MemoryStream(bytes);
            var decoder = BitmapDecoder.Create(ms, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            var bestFrame = decoder.Frames.OrderByDescending(f => f.PixelWidth).FirstOrDefault();
            if (bestFrame is null) return null;
            bestFrame.Freeze();
            return bestFrame;
        }
        catch
        {
            return null;
        }
    }

    public void ClearCache() => _cache.Clear();

    private static ImageSource? LoadImageFile(string path)
    {
        try
        {
            var bytes = File.ReadAllBytes(path);
            using var ms = new MemoryStream(bytes);
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.StreamSource = ms;
            bmp.DecodePixelWidth = 64;
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch
        {
            return null;
        }
    }

    private static ImageSource? GetShellIcon(string path, bool isDirectory, bool useFileAttributes)
    {
        uint flags = Win32Interop.SHGFI_ICON | Win32Interop.SHGFI_LARGEICON;
        uint attrs = isDirectory ? Win32Interop.FILE_ATTRIBUTE_DIRECTORY : Win32Interop.FILE_ATTRIBUTE_NORMAL;

        if (useFileAttributes)
        {
            flags |= Win32Interop.SHGFI_USEFILEATTRIBUTES;
        }

        var res = Win32Interop.SHGetFileInfo(path, attrs, out var shfi, (uint)Marshal.SizeOf<Win32Interop.SHFILEINFO>(), flags);
        if (res == IntPtr.Zero || shfi.hIcon == IntPtr.Zero)
            return null;

        try
        {
            var source = Imaging.CreateBitmapSourceFromHIcon(
                shfi.hIcon,
                Int32Rect.Empty,
                BitmapSizeOptions.FromEmptyOptions());
            source.Freeze();
            return source;
        }
        catch
        {
            return null;
        }
        finally
        {
            Win32Interop.DestroyIcon(shfi.hIcon);
        }
    }

    private static ImageSource? GetCleanShortcutIcon(string lnkPath)
    {
        try
        {
            var link = (Win32Interop.IShellLinkW)new Win32Interop.ShellLink();
            try
            {
                var persist = (Win32Interop.IPersistFile)link;
                persist.Load(lnkPath, 0);

                var iconPathSb = new System.Text.StringBuilder(512);
                link.GetIconLocation(iconPathSb, iconPathSb.Capacity, out int iconIndex);
                var iconLoc = Environment.ExpandEnvironmentVariables(iconPathSb.ToString().Trim());

                if (!string.IsNullOrWhiteSpace(iconLoc) && File.Exists(iconLoc))
                {
                    var extracted = ExtractIconFromResource(iconLoc, iconIndex);
                    if (extracted is not null) return extracted;
                }

                var targetSb = new System.Text.StringBuilder(512);
                link.GetPath(targetSb, targetSb.Capacity, IntPtr.Zero, 0);
                var targetPath = Environment.ExpandEnvironmentVariables(targetSb.ToString().Trim());

                if (!string.IsNullOrWhiteSpace(targetPath))
                {
                    if (Directory.Exists(targetPath))
                        return GetShellIcon(targetPath, isDirectory: true, useFileAttributes: false);
                    if (File.Exists(targetPath))
                        return GetShellIcon(targetPath, isDirectory: false, useFileAttributes: false);
                }
            }
            finally
            {
                Marshal.ReleaseComObject(link);
            }
        }
        catch
        {
        }
        return null;
    }

    private static ImageSource? ExtractIconFromResource(string filePath, int iconIndex)
    {
        if (filePath.EndsWith(".ico", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                var bytes = File.ReadAllBytes(filePath);
                using var ms = new MemoryStream(bytes);
                var decoder = BitmapDecoder.Create(ms, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                var frame = decoder.Frames.OrderByDescending(f => f.PixelWidth).FirstOrDefault();
                if (frame is not null)
                {
                    frame.Freeze();
                    return frame;
                }
            }
            catch
            {
            }
        }

        var large = new IntPtr[1];
        uint count = Win32Interop.ExtractIconEx(filePath, iconIndex, large, null, 1);
        if (count > 0 && large[0] != IntPtr.Zero)
        {
            try
            {
                var source = Imaging.CreateBitmapSourceFromHIcon(
                    large[0],
                    Int32Rect.Empty,
                    BitmapSizeOptions.FromEmptyOptions());
                source.Freeze();
                return source;
            }
            finally
            {
                Win32Interop.DestroyIcon(large[0]);
            }
        }

        return null;
    }
}
