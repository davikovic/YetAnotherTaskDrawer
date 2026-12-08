using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using YetAnotherTaskDrawer.Models;
using Color = System.Drawing.Color;
using LinearGradientBrush = System.Drawing.Drawing2D.LinearGradientBrush;
using Pen = System.Drawing.Pen;
using PixelFormat = System.Drawing.Imaging.PixelFormat;

namespace YetAnotherTaskDrawer.Services;

public sealed class IconGeneratorService
{
    private static readonly int[] IconSizes = { 16, 32, 48, 64, 256 };
    private readonly ConfigService _configService;

    public IconGeneratorService(ConfigService configService)
    {
        _configService = configService;
    }

    public string EnsureFolderIcon(DrawerFolder folder)
    {
        var safeFolderId = SanitizeFolderId(folder.Id);
        var versionTag = ComputeIconVersionTag(folder);
        var outputIcoPath = Path.Combine(_configService.IconsDir, $"folder_{safeFolderId}_{versionTag}.ico");

        // Clean up older versioned icons for this folder so the folder doesn't accumulate stale .ico files
        CleanupOldFolderIcons(safeFolderId, outputIcoPath);

        if (!string.IsNullOrWhiteSpace(folder.CustomIconSourcePath) && File.Exists(folder.CustomIconSourcePath))
        {
            var ext = Path.GetExtension(folder.CustomIconSourcePath).ToLowerInvariant();
            if (ext == ".ico")
            {
                File.Copy(folder.CustomIconSourcePath, outputIcoPath, overwrite: true);
                return outputIcoPath;
            }

            try
            {
                using var srcImage = Image.FromFile(folder.CustomIconSourcePath);
                WriteMultiSizeIco(outputIcoPath, size => RenderCustomImage(srcImage, size));
                return outputIcoPath;
            }
            catch
            {
                // Fall back to generated preset icon if image cannot be decoded
            }
        }

        var accent = ParseColor(folder.AccentColor);
        WriteMultiSizeIco(outputIcoPath, size => RenderPresetIcon(accent, folder.IconPreset, folder.IconStyle, size));
        return outputIcoPath;
    }

    private static string SanitizeFolderId(string folderId)
    {
        if (string.IsNullOrWhiteSpace(folderId))
            return "default";

        var cleaned = new string(folderId.Where(c => char.IsLetterOrDigit(c) || c == '-' || c == '_').ToArray());
        return string.IsNullOrWhiteSpace(cleaned) ? "default" : cleaned;
    }

    private void CleanupOldFolderIcons(string folderId, string keepPath)
    {
        if (!Directory.Exists(_configService.IconsDir)) return;
        foreach (var file in Directory.EnumerateFiles(_configService.IconsDir, $"folder_{folderId}*.ico"))
        {
            if (string.Equals(file, keepPath, StringComparison.OrdinalIgnoreCase)) continue;
            try { File.Delete(file); } catch { }
        }
    }

    private static string ComputeIconVersionTag(DrawerFolder folder)
    {
        var key = $"{folder.IconPreset}|{folder.IconStyle}|{folder.AccentColor}|{folder.CustomIconSourcePath}";
        var hash = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(key));
        return Convert.ToHexString(hash)[..8].ToLowerInvariant();
    }

    public Bitmap RenderPresetBitmap(FolderIconPreset preset, FolderIconStyle style, string? accentHex, int size)
    {
        var accent = ParseColor(accentHex);
        return RenderPresetIcon(accent, preset, style, size);
    }

    public ImageSource RenderPresetPreview(FolderIconPreset preset, FolderIconStyle style, string? accentHex, int size = 64)
    {
        using var bmp = RenderPresetBitmap(preset, style, accentHex, size);
        using var ms = new MemoryStream();
        bmp.Save(ms, ImageFormat.Png);
        ms.Position = 0;

        var img = new BitmapImage();
        img.BeginInit();
        img.CacheOption = BitmapCacheOption.OnLoad;
        img.StreamSource = ms;
        img.EndInit();
        img.Freeze();
        return img;
    }

    public Icon CreateTrayIcon()
    {
        using var bmp = RenderPresetIcon(Color.FromArgb(59, 130, 246), FolderIconPreset.Folder, FolderIconStyle.FolderBadge, 32);
        var hIcon = bmp.GetHicon();
        try
        {
            using var temp = Icon.FromHandle(hIcon);
            return (Icon)temp.Clone();
        }
        finally
        {
            Native.Win32Interop.DestroyIcon(hIcon);
        }
    }

    private static Bitmap RenderCustomImage(Image source, int size)
    {
        var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        ConfigureHighQuality(g);
        g.Clear(Color.Transparent);

        var pad = Math.Max(1, (int)Math.Round(size * 0.06));
        var destRect = new Rectangle(pad, pad, size - pad * 2, size - pad * 2);
        var radius = Math.Max(2, (int)Math.Round(size * 0.18));

        using var clipPath = CreateRoundedRectPath(destRect, radius);
        g.SetClip(clipPath);

        // Center-crop square from source
        var minDim = Math.Min(source.Width, source.Height);
        var srcX = (source.Width - minDim) / 2;
        var srcY = (source.Height - minDim) / 2;
        var srcRect = new Rectangle(srcX, srcY, minDim, minDim);

        g.DrawImage(source, destRect, srcRect, GraphicsUnit.Pixel);
        return bmp;
    }

    private static Bitmap RenderPresetIcon(Color baseColor, FolderIconPreset preset, FolderIconStyle style, int size)
    {
        return style == FolderIconStyle.Tile
            ? RenderTileIcon(baseColor, preset, size)
            : RenderFolderBadgeIcon(baseColor, preset, size);
    }

    private static Bitmap RenderTileIcon(Color baseColor, FolderIconPreset preset, int size)
    {
        var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        ConfigureHighQuality(g);
        g.Clear(Color.Transparent);

        float s = size;
        float pad = Math.Max(1f, s * 0.07f);
        var rect = new RectangleF(pad, pad, s - pad * 2f, s - pad * 2f);
        float radius = Math.Max(2f, rect.Width * 0.23f);

        var topColor = Lighten(baseColor, 0.09f);
        var bottomColor = Darken(baseColor, 0.12f);

        using (var tilePath = CreateRoundedRectPath(rect, radius))
        {
            using var grad = new LinearGradientBrush(rect, topColor, bottomColor, LinearGradientMode.Vertical);
            g.FillPath(grad, tilePath);

            // Subtle top-inner rim for crisp separation on dark/light taskbars
            using var rimPen = new Pen(Color.FromArgb(46, 255, 255, 255), Math.Max(1f, s * 0.025f));
            var rimRect = RectangleF.Inflate(rect, -rimPen.Width * 0.5f, -rimPen.Width * 0.5f);
            using var rimPath = CreateRoundedRectPath(rimRect, Math.Max(1.5f, radius - rimPen.Width * 0.5f));
            g.DrawPath(rimPen, rimPath);
        }

        float glyphSize = rect.Width * 0.62f;
        var glyphRect = new RectangleF(
            rect.Left + (rect.Width - glyphSize) * 0.5f,
            rect.Top + (rect.Height - glyphSize) * 0.5f,
            glyphSize,
            glyphSize);

        var fg = Color.FromArgb(248, 255, 255, 255);
        var shadow = Color.FromArgb(50, Darken(baseColor, 0.45f));
        var cutout = baseColor;
        DrawGlyph(g, preset, fg, cutout, shadow, glyphRect);

        return bmp;
    }

    private static Bitmap RenderFolderBadgeIcon(Color baseColor, FolderIconPreset preset, int size)
    {
        var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        ConfigureHighQuality(g);
        g.Clear(Color.Transparent);

        var darkColor = Darken(baseColor, 0.22f);
        var highlightColor = Lighten(baseColor, 0.22f);

        float s = size;
        float marginX = s * 0.08f;
        float width = s - marginX * 2f;
        float backTop = s * 0.15f;
        float tabWidth = width * 0.44f;
        float tabHeight = s * 0.14f;
        float frontTop = s * 0.27f;
        float bottom = s * 0.87f;
        float radius = Math.Max(1.5f, s * 0.09f);

        // Back plate + tab
        using (var backPath = new GraphicsPath())
        {
            float r = Math.Max(1.5f, radius * 0.8f);
            backPath.AddArc(marginX, backTop, r * 2, r * 2, 180, 90);
            backPath.AddArc(marginX + tabWidth - r * 2, backTop, r * 2, r * 2, 270, 90);
            backPath.AddLine(marginX + tabWidth, backTop + tabHeight * 0.7f, marginX + tabWidth + s * 0.06f, frontTop);
            backPath.AddArc(marginX + width - r * 2, frontTop, r * 2, r * 2, 270, 90);
            backPath.AddArc(marginX + width - r * 2, bottom - r * 2, r * 2, r * 2, 0, 90);
            backPath.AddArc(marginX, bottom - r * 2, r * 2, r * 2, 90, 90);
            backPath.CloseFigure();

            using var backBrush = new SolidBrush(darkColor);
            g.FillPath(backBrush, backPath);
        }

        // Front flap
        var frontRect = new RectangleF(marginX, frontTop + s * 0.03f, width, bottom - (frontTop + s * 0.03f));
        using (var frontPath = CreateRoundedRectPath(frontRect, radius))
        {
            var flapTop = Lighten(baseColor, 0.05f);
            var flapBottom = Darken(baseColor, 0.08f);
            using var frontBrush = new LinearGradientBrush(frontRect, flapTop, flapBottom, LinearGradientMode.Vertical);
            g.FillPath(frontBrush, frontPath);

            // Subtle top highlight line
            using var pen = new Pen(Color.FromArgb(90, highlightColor), Math.Max(1f, s * 0.025f));
            g.DrawLine(pen, frontRect.Left + radius, frontRect.Top + pen.Width * 0.6f, frontRect.Right - radius, frontRect.Top + pen.Width * 0.6f);
        }

        // Emblem on the front flap for non-plain folder presets
        if (preset != FolderIconPreset.Folder)
        {
            float glyphSize = frontRect.Height * 0.68f;
            var glyphRect = new RectangleF(
                frontRect.Left + (frontRect.Width - glyphSize) * 0.5f,
                frontRect.Top + (frontRect.Height - glyphSize) * 0.52f,
                glyphSize,
                glyphSize);

            var fg = Color.FromArgb(245, 255, 255, 255);
            var shadow = Color.FromArgb(48, Darken(baseColor, 0.45f));
            var cutout = baseColor;
            DrawGlyph(g, preset, fg, cutout, shadow, glyphRect);
        }

        return bmp;
    }

    private static void DrawGlyph(Graphics g, FolderIconPreset preset, Color fg, Color cutout, Color shadow, RectangleF bounds)
    {
        // Soft drop shadow on larger sizes for subtle tactile relief
        if (shadow.A > 0 && bounds.Width >= 14f)
        {
            var shadowOffset = Math.Max(0.6f, bounds.Height * 0.035f);
            var shadowRect = new RectangleF(bounds.X, bounds.Y + shadowOffset, bounds.Width, bounds.Height);
            DrawGlyphCore(g, preset, shadow, shadow, shadowRect, isShadowPass: true);
        }

        DrawGlyphCore(g, preset, fg, cutout, bounds, isShadowPass: false);
    }

    private static void DrawGlyphCore(Graphics g, FolderIconPreset preset, Color fg, Color cutout, RectangleF bounds, bool isShadowPass)
    {
        var state = g.Save();
        try
        {
            g.TranslateTransform(bounds.X, bounds.Y);
            g.ScaleTransform(bounds.Width / 24f, bounds.Height / 24f);

            using var fgBrush = new SolidBrush(fg);
            using var cutoutBrush = new SolidBrush(cutout);

            switch (preset)
            {
                case FolderIconPreset.Folder:
                    DrawFolderGlyph(g, fgBrush);
                    break;
                case FolderIconPreset.Robot:
                    DrawRobotGlyph(g, fg, fgBrush, cutoutBrush, isShadowPass);
                    break;
                case FolderIconPreset.Joystick:
                    DrawJoystickGlyph(g, fgBrush, cutoutBrush, isShadowPass);
                    break;
                case FolderIconPreset.Wrench:
                    DrawWrenchGlyph(g, fgBrush, cutoutBrush, isShadowPass);
                    break;
                case FolderIconPreset.Terminal:
                    DrawTerminalGlyph(g, fg);
                    break;
                case FolderIconPreset.Briefcase:
                    DrawBriefcaseGlyph(g, fg, cutout, fgBrush, cutoutBrush, isShadowPass);
                    break;
                case FolderIconPreset.Book:
                    DrawBookGlyph(g, fgBrush);
                    break;
                case FolderIconPreset.Chat:
                    DrawChatGlyph(g, fgBrush, cutoutBrush, isShadowPass);
                    break;
                case FolderIconPreset.Palette:
                    DrawPaletteGlyph(g, fgBrush, cutoutBrush, isShadowPass);
                    break;
                case FolderIconPreset.Music:
                    DrawMusicGlyph(g, fg, fgBrush);
                    break;
                case FolderIconPreset.Play:
                    DrawPlayGlyph(g, fg, fgBrush);
                    break;
                case FolderIconPreset.Globe:
                    DrawGlobeGlyph(g, fg);
                    break;
                case FolderIconPreset.Bolt:
                    DrawBoltGlyph(g, fgBrush);
                    break;
                case FolderIconPreset.Shield:
                    DrawShieldGlyph(g, cutout, fgBrush, isShadowPass);
                    break;
                case FolderIconPreset.Star:
                    DrawStarGlyph(g, fgBrush);
                    break;
                case FolderIconPreset.Cloud:
                    DrawCloudGlyph(g, fgBrush);
                    break;
            }
        }
        finally
        {
            g.Restore(state);
        }
    }

    private static void DrawFolderGlyph(Graphics g, SolidBrush fgBrush)
    {
        using var path = new GraphicsPath();
        float r = 1.8f;
        path.AddArc(2.5f, 5.2f, r * 2, r * 2, 180, 90);
        path.AddArc(10.6f - r * 2, 5.2f, r * 2, r * 2, 270, 90);
        path.AddLine(10.6f, 6.8f, 12.2f, 8.4f);
        path.AddArc(21.5f - r * 2, 8.4f, r * 2, r * 2, 270, 90);
        path.AddArc(21.5f - r * 2, 18.8f - r * 2, r * 2, r * 2, 0, 90);
        path.AddArc(2.5f, 18.8f - r * 2, r * 2, r * 2, 90, 90);
        path.CloseFigure();
        g.FillPath(fgBrush, path);
    }

    private static void DrawRobotGlyph(Graphics g, Color fg, SolidBrush fgBrush, SolidBrush cutoutBrush, bool isShadowPass)
    {
        // Antenna stem + tip
        using (var pen = CreateRoundPen(fg, 1.9f))
        {
            g.DrawLine(pen, 12f, 3.2f, 12f, 6.6f);
        }
        g.FillEllipse(fgBrush, 10.4f, 1.5f, 3.2f, 3.2f);

        // Side ears
        using (var leftEar = CreateRoundedRectPath(new RectangleF(1.6f, 10.6f, 2.2f, 4.8f), 1.0f))
        using (var rightEar = CreateRoundedRectPath(new RectangleF(20.2f, 10.6f, 2.2f, 4.8f), 1.0f))
        {
            g.FillPath(fgBrush, leftEar);
            g.FillPath(fgBrush, rightEar);
        }

        // Head body
        using (var head = CreateRoundedRectPath(new RectangleF(4.2f, 6.4f, 15.6f, 13.8f), 3.3f))
        {
            g.FillPath(fgBrush, head);
        }

        if (isShadowPass) return;

        // Eyes + visor mouth
        g.FillEllipse(cutoutBrush, 7.5f, 10.2f, 3.2f, 3.2f);
        g.FillEllipse(cutoutBrush, 13.3f, 10.2f, 3.2f, 3.2f);
        using var mouth = CreateRoundedRectPath(new RectangleF(8.6f, 15.6f, 6.8f, 1.8f), 0.9f);
        g.FillPath(cutoutBrush, mouth);
    }

    private static void DrawJoystickGlyph(Graphics g, SolidBrush fgBrush, SolidBrush cutoutBrush, bool isShadowPass)
    {
        // Left angled grip
        var s1 = g.Save();
        g.TranslateTransform(5.9f, 13.8f);
        g.RotateTransform(17f);
        using (var leftGrip = CreateRoundedRectPath(new RectangleF(-3.1f, -5.8f, 6.2f, 11.6f), 3.0f))
            g.FillPath(fgBrush, leftGrip);
        g.Restore(s1);

        // Right angled grip
        var s2 = g.Save();
        g.TranslateTransform(18.1f, 13.8f);
        g.RotateTransform(-17f);
        using (var rightGrip = CreateRoundedRectPath(new RectangleF(-3.1f, -5.8f, 6.2f, 11.6f), 3.0f))
            g.FillPath(fgBrush, rightGrip);
        g.Restore(s2);

        // Center bridge
        using (var bridge = CreateRoundedRectPath(new RectangleF(4.8f, 6.4f, 14.4f, 9.2f), 4.0f))
            g.FillPath(fgBrush, bridge);

        if (isShadowPass) return;

        // D-pad (left)
        using (var hBar = CreateRoundedRectPath(new RectangleF(6.2f, 10.2f, 4.4f, 1.5f), 0.65f))
        using (var vBar = CreateRoundedRectPath(new RectangleF(7.65f, 8.75f, 1.5f, 4.4f), 0.65f))
        {
            g.FillPath(cutoutBrush, hBar);
            g.FillPath(cutoutBrush, vBar);
        }

        // Action buttons (right)
        g.FillEllipse(cutoutBrush, 13.7f, 9.0f, 2.3f, 2.3f);
        g.FillEllipse(cutoutBrush, 16.0f, 11.1f, 2.3f, 2.3f);
    }

    private static void DrawWrenchGlyph(Graphics g, SolidBrush fgBrush, SolidBrush cutoutBrush, bool isShadowPass)
    {
        var s = g.Save();
        g.TranslateTransform(12f, 12f);
        g.RotateTransform(45f);
        g.TranslateTransform(-12f, -12f);

        // Handle
        using (var handle = CreateRoundedRectPath(new RectangleF(9.8f, 9.2f, 4.4f, 12.6f), 2.1f))
            g.FillPath(fgBrush, handle);

        // Wrench head
        g.FillEllipse(fgBrush, 7.1f, 2.1f, 9.8f, 9.8f);

        if (!isShadowPass)
        {
            // Open jaw cutout
            using var jaw = CreateRoundedRectPath(new RectangleF(9.7f, 1.0f, 4.6f, 6.9f), 1.8f);
            g.FillPath(cutoutBrush, jaw);

            // Handle end hole
            g.FillEllipse(cutoutBrush, 11.0f, 18.4f, 2.0f, 2.0f);
        }

        g.Restore(s);
    }

    private static void DrawTerminalGlyph(Graphics g, Color fg)
    {
        using var pen = CreateRoundPen(fg, 2.75f);
        g.DrawLines(pen, new[]
        {
            new PointF(4.0f, 6.8f),
            new PointF(10.0f, 12.0f),
            new PointF(4.0f, 17.2f)
        });
        g.DrawLine(pen, 12.2f, 17.2f, 20.2f, 17.2f);
    }

    private static void DrawBriefcaseGlyph(Graphics g, Color fg, Color cutout, SolidBrush fgBrush, SolidBrush cutoutBrush, bool isShadowPass)
    {
        // Top handle
        using (var handlePen = CreateRoundPen(fg, 2.0f))
        using (var handlePath = new GraphicsPath())
        {
            handlePath.AddLine(8.6f, 7.8f, 8.6f, 5.4f);
            handlePath.AddArc(8.6f, 4.0f, 2.8f, 2.8f, 180, 90);
            handlePath.AddLine(10.0f, 4.0f, 14.0f, 4.0f);
            handlePath.AddArc(12.6f, 4.0f, 2.8f, 2.8f, 270, 90);
            handlePath.AddLine(15.4f, 5.4f, 15.4f, 7.8f);
            g.DrawPath(handlePen, handlePath);
        }

        // Body
        using (var body = CreateRoundedRectPath(new RectangleF(2.8f, 7.6f, 18.4f, 12.4f), 2.5f))
            g.FillPath(fgBrush, body);

        if (isShadowPass) return;

        // Horizontal seam + clasp
        using (var seamPen = new Pen(cutout, 1.35f))
        {
            g.DrawLine(seamPen, 2.6f, 13.0f, 21.4f, 13.0f);
        }

        using (var claspOutline = CreateRoundedRectPath(new RectangleF(9.8f, 11.1f, 4.4f, 3.8f), 1.1f))
            g.FillPath(cutoutBrush, claspOutline);

        using (var clasp = CreateRoundedRectPath(new RectangleF(10.6f, 11.9f, 2.8f, 2.2f), 0.6f))
            g.FillPath(fgBrush, clasp);
    }

    private static void DrawBookGlyph(Graphics g, SolidBrush fgBrush)
    {
        // Left page
        using (var left = new GraphicsPath())
        {
            left.AddBezier(3.0f, 5.6f, 6.2f, 5.2f, 9.5f, 5.8f, 11.3f, 7.4f);
            left.AddLine(11.3f, 7.4f, 11.3f, 19.2f);
            left.AddBezier(11.3f, 19.2f, 9.2f, 17.8f, 6.2f, 17.4f, 3.0f, 17.8f);
            left.CloseFigure();
            g.FillPath(fgBrush, left);
        }

        // Right page
        using (var right = new GraphicsPath())
        {
            right.AddBezier(21.0f, 5.6f, 17.8f, 5.2f, 14.5f, 5.8f, 12.7f, 7.4f);
            right.AddLine(12.7f, 7.4f, 12.7f, 19.2f);
            right.AddBezier(12.7f, 19.2f, 14.8f, 17.8f, 17.8f, 17.4f, 21.0f, 17.8f);
            right.CloseFigure();
            g.FillPath(fgBrush, right);
        }
    }

    private static void DrawChatGlyph(Graphics g, SolidBrush fgBrush, SolidBrush cutoutBrush, bool isShadowPass)
    {
        using (var bubble = CreateRoundedRectPath(new RectangleF(2.8f, 3.8f, 18.4f, 13.0f), 3.6f))
            g.FillPath(fgBrush, bubble);

        g.FillPolygon(fgBrush, new[]
        {
            new PointF(6.2f, 16.0f),
            new PointF(4.4f, 20.6f),
            new PointF(10.8f, 16.2f)
        });

        if (isShadowPass) return;

        g.FillEllipse(cutoutBrush, 6.8f, 9.2f, 2.2f, 2.2f);
        g.FillEllipse(cutoutBrush, 10.9f, 9.2f, 2.2f, 2.2f);
        g.FillEllipse(cutoutBrush, 15.0f, 9.2f, 2.2f, 2.2f);
    }

    private static void DrawPaletteGlyph(Graphics g, SolidBrush fgBrush, SolidBrush cutoutBrush, bool isShadowPass)
    {
        // Classic artist palette silhouette using smooth closed curve
        var pts = new[]
        {
            new PointF(12.0f, 3.2f),
            new PointF(18.6f, 5.6f),
            new PointF(20.6f, 11.4f),
            new PointF(17.6f, 14.2f),
            new PointF(14.8f, 14.8f),
            new PointF(15.6f, 18.2f),
            new PointF(12.2f, 20.6f),
            new PointF(6.0f, 18.8f),
            new PointF(3.4f, 13.0f),
            new PointF(5.4f, 6.2f)
        };
        using (var path = new GraphicsPath())
        {
            path.AddClosedCurve(pts, 0.45f);
            g.FillPath(fgBrush, path);
        }

        if (isShadowPass) return;

        // Paint dots
        g.FillEllipse(cutoutBrush, 6.4f, 10.6f, 2.5f, 2.5f);
        g.FillEllipse(cutoutBrush, 8.2f, 6.4f, 2.5f, 2.5f);
        g.FillEllipse(cutoutBrush, 12.6f, 5.8f, 2.5f, 2.5f);
        g.FillEllipse(cutoutBrush, 15.9f, 8.6f, 2.4f, 2.4f);

        // Thumb hole
        g.FillEllipse(cutoutBrush, 10.2f, 15.5f, 2.9f, 2.9f);
    }

    private static void DrawMusicGlyph(Graphics g, Color fg, SolidBrush fgBrush)
    {
        // Beam
        g.FillPolygon(fgBrush, new[]
        {
            new PointF(9.0f, 5.4f),
            new PointF(19.6f, 3.4f),
            new PointF(19.6f, 6.4f),
            new PointF(9.0f, 8.4f)
        });

        // Stems
        using (var pen = CreateRoundPen(fg, 2.1f))
        {
            g.DrawLine(pen, 10.0f, 6.8f, 10.0f, 17.2f);
            g.DrawLine(pen, 18.5f, 5.0f, 18.5f, 15.2f);
        }

        // Note heads
        DrawTiltedNoteHead(g, fgBrush, 7.8f, 17.4f);
        DrawTiltedNoteHead(g, fgBrush, 16.3f, 15.4f);
    }

    private static void DrawTiltedNoteHead(Graphics g, SolidBrush brush, float cx, float cy)
    {
        var s = g.Save();
        g.TranslateTransform(cx, cy);
        g.RotateTransform(-18f);
        g.FillEllipse(brush, -3.1f, -2.2f, 6.2f, 4.4f);
        g.Restore(s);
    }

    private static void DrawPlayGlyph(Graphics g, Color fg, SolidBrush fgBrush)
    {
        var pts = new[]
        {
            new PointF(7.4f, 5.2f),
            new PointF(19.0f, 12.0f),
            new PointF(7.4f, 18.8f)
        };
        g.FillPolygon(fgBrush, pts);
        using var pen = CreateRoundPen(fg, 2.2f);
        g.DrawPolygon(pen, pts);
    }

    private static void DrawGlobeGlyph(Graphics g, Color fg)
    {
        using var outerPen = CreateRoundPen(fg, 2.0f);
        using var innerPen = CreateRoundPen(fg, 1.55f);

        g.DrawEllipse(outerPen, 3.4f, 3.4f, 17.2f, 17.2f);
        g.DrawEllipse(innerPen, 8.0f, 3.4f, 8.0f, 17.2f);
        g.DrawLine(innerPen, 3.6f, 12.0f, 20.4f, 12.0f);
        g.DrawLine(innerPen, 5.1f, 7.6f, 18.9f, 7.6f);
        g.DrawLine(innerPen, 5.1f, 16.4f, 18.9f, 16.4f);
    }

    private static void DrawBoltGlyph(Graphics g, SolidBrush fgBrush)
    {
        g.FillPolygon(fgBrush, new[]
        {
            new PointF(13.8f, 2.0f),
            new PointF(5.0f, 13.2f),
            new PointF(11.3f, 13.2f),
            new PointF(10.0f, 22.0f),
            new PointF(19.0f, 10.8f),
            new PointF(12.7f, 10.8f)
        });
    }

    private static void DrawShieldGlyph(Graphics g, Color cutout, SolidBrush fgBrush, bool isShadowPass)
    {
        using (var shield = new GraphicsPath())
        {
            shield.AddLine(12.0f, 2.4f, 19.8f, 5.3f);
            shield.AddLine(19.8f, 5.3f, 19.8f, 11.2f);
            shield.AddBezier(19.8f, 15.8f, 16.6f, 19.2f, 12.0f, 21.6f, 12.0f, 21.6f);
            shield.AddBezier(12.0f, 21.6f, 7.4f, 19.2f, 4.2f, 15.8f, 4.2f, 11.2f);
            shield.AddLine(4.2f, 11.2f, 4.2f, 5.3f);
            shield.CloseFigure();
            g.FillPath(fgBrush, shield);
        }

        if (isShadowPass) return;

        using var checkPen = CreateRoundPen(cutout, 2.2f);
        g.DrawLines(checkPen, new[]
        {
            new PointF(8.4f, 12.0f),
            new PointF(10.9f, 14.5f),
            new PointF(15.8f, 9.4f)
        });
    }

    private static void DrawStarGlyph(Graphics g, SolidBrush fgBrush)
    {
        var pts = new PointF[10];
        const float cx = 12f;
        const float cy = 12.4f;
        const float outerR = 9.5f;
        const float innerR = 4.3f;

        for (int i = 0; i < 10; i++)
        {
            double angle = -Math.PI / 2.0 + i * Math.PI / 5.0;
            float r = i % 2 == 0 ? outerR : innerR;
            pts[i] = new PointF(cx + (float)(Math.Cos(angle) * r), cy + (float)(Math.Sin(angle) * r));
        }

        g.FillPolygon(fgBrush, pts);
    }

    private static void DrawCloudGlyph(Graphics g, SolidBrush fgBrush)
    {
        using var baseRect = CreateRoundedRectPath(new RectangleF(3.0f, 12.4f, 18.0f, 6.4f), 3.2f);
        g.FillPath(fgBrush, baseRect);
        g.FillEllipse(fgBrush, 4.4f, 9.6f, 6.8f, 6.8f);
        g.FillEllipse(fgBrush, 7.6f, 5.4f, 9.2f, 9.2f);
        g.FillEllipse(fgBrush, 13.6f, 10.4f, 6.8f, 6.8f);
    }

    private static Pen CreateRoundPen(Color color, float width)
    {
        return new Pen(color, width)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round,
            LineJoin = LineJoin.Round
        };
    }

    private static void ConfigureHighQuality(Graphics g)
    {
        g.SmoothingMode = SmoothingMode.HighQuality;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.CompositingQuality = CompositingQuality.HighQuality;
    }

    private static void WriteMultiSizeIco(string outputPath, Func<int, Bitmap> frameRenderer)
    {
        var pngFrames = new List<(int Size, byte[] Data)>();
        foreach (var size in IconSizes)
        {
            using var bmp = frameRenderer(size);
            using var ms = new MemoryStream();
            bmp.Save(ms, ImageFormat.Png);
            pngFrames.Add((size, ms.ToArray()));
        }

        Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);
        using var fs = new FileStream(outputPath, FileMode.Create, FileAccess.Write);
        using var bw = new BinaryWriter(fs);

        // ICONDIR header
        bw.Write((ushort)0); // Reserved
        bw.Write((ushort)1); // Type: 1 = ICO
        bw.Write((ushort)pngFrames.Count);

        int offset = 6 + (16 * pngFrames.Count);
        foreach (var frame in pngFrames)
        {
            bw.Write((byte)(frame.Size >= 256 ? 0 : frame.Size)); // Width
            bw.Write((byte)(frame.Size >= 256 ? 0 : frame.Size)); // Height
            bw.Write((byte)0);  // Color palette
            bw.Write((byte)0);  // Reserved
            bw.Write((ushort)1); // Color planes
            bw.Write((ushort)32); // Bits per pixel
            bw.Write((uint)frame.Data.Length);
            bw.Write((uint)offset);
            offset += frame.Data.Length;
        }

        foreach (var frame in pngFrames)
        {
            bw.Write(frame.Data);
        }
    }

    private static GraphicsPath CreateRoundedRectPath(RectangleF rect, float radius)
    {
        var path = new GraphicsPath();
        float d = Math.Min(radius * 2f, Math.Min(rect.Width, rect.Height));
        if (d <= 0.01f)
        {
            path.AddRectangle(rect);
            return path;
        }
        path.AddArc(rect.Left, rect.Top, d, d, 180, 90);
        path.AddArc(rect.Right - d, rect.Top, d, d, 270, 90);
        path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
        path.AddArc(rect.Left, rect.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    private static Color ParseColor(string? hex)
    {
        if (!string.IsNullOrWhiteSpace(hex))
        {
            try
            {
                return ColorTranslator.FromHtml(hex);
            }
            catch
            {
            }
        }
        return Color.FromArgb(59, 130, 246);
    }

    private static Color Darken(Color c, float amount)
        => Color.FromArgb(
            c.A,
            Math.Max(0, (int)(c.R * (1f - amount))),
            Math.Max(0, (int)(c.G * (1f - amount))),
            Math.Max(0, (int)(c.B * (1f - amount))));

    private static Color Lighten(Color c, float amount)
        => Color.FromArgb(
            c.A,
            Math.Min(255, (int)(c.R + (255 - c.R) * amount)),
            Math.Min(255, (int)(c.G + (255 - c.G) * amount)),
            Math.Min(255, (int)(c.B + (255 - c.B) * amount)));
}
