using System.Windows;
using System.Windows.Interop;
using Microsoft.Win32;
using YetAnotherTaskDrawer.Models;
using YetAnotherTaskDrawer.Native;

namespace YetAnotherTaskDrawer.Services;

public sealed class ThemeService : IDisposable
{
    private const string PersonalizeKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    private ThemePreference _preference = ThemePreference.System;
    private ResourceDictionary? _currentThemeDict;

    public bool IsDarkMode { get; private set; }

    public event Action<bool>? ThemeChanged;

    public ThemeService()
    {
        SystemEvents.UserPreferenceChanged += OnSystemPreferenceChanged;
    }

    public void ApplyTheme(ThemePreference preference)
    {
        _preference = preference;
        bool useDark = preference switch
        {
            ThemePreference.Dark => true,
            ThemePreference.Light => false,
            _ => IsSystemDarkMode()
        };

        IsDarkMode = useDark;

        var uri = new Uri(
            useDark ? "Themes/DarkTheme.xaml" : "Themes/LightTheme.xaml",
            UriKind.Relative);

        var newDict = new ResourceDictionary { Source = uri };
        var appResources = System.Windows.Application.Current.Resources.MergedDictionaries;

        if (_currentThemeDict is not null)
        {
            appResources.Remove(_currentThemeDict);
        }

        appResources.Insert(0, newDict);
        _currentThemeDict = newDict;

        foreach (Window win in System.Windows.Application.Current.Windows)
        {
            ApplyWindowDwm(win, useDark, useAcrylic: win is Views.FlyoutWindow);
        }

        ThemeChanged?.Invoke(useDark);
    }

    public void ApplyWindowDwm(Window window, bool? darkOverride = null, bool useAcrylic = false)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero) return;

        int useDark = (darkOverride ?? IsDarkMode) ? 1 : 0;
        _ = Win32Interop.DwmSetWindowAttribute(handle, Win32Interop.DWMWA_USE_IMMERSIVE_DARK_MODE, ref useDark, sizeof(int));

        int cornerPref = Win32Interop.DWMWCP_ROUND;
        _ = Win32Interop.DwmSetWindowAttribute(handle, Win32Interop.DWMWA_WINDOW_CORNER_PREFERENCE, ref cornerPref, sizeof(int));

        if (useAcrylic)
        {
            if (HwndSource.FromHwnd(handle)?.CompositionTarget is HwndTarget target)
            {
                target.BackgroundColor = System.Windows.Media.Colors.Transparent;
            }
            int backdrop = Win32Interop.DWMSBT_TRANSIENTWINDOW;
            _ = Win32Interop.DwmSetWindowAttribute(handle, Win32Interop.DWMWA_SYSTEMBACKDROP_TYPE, ref backdrop, sizeof(int));
        }
    }

    private void OnSystemPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category == UserPreferenceCategory.General && _preference == ThemePreference.System)
        {
            System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => ApplyTheme(ThemePreference.System));
        }
    }

    private static bool IsSystemDarkMode()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(PersonalizeKeyPath);
            var val = key?.GetValue("AppsUseLightTheme");
            if (val is int intVal)
            {
                return intVal == 0;
            }
        }
        catch
        {
        }
        return true;
    }

    public void Dispose()
    {
        SystemEvents.UserPreferenceChanged -= OnSystemPreferenceChanged;
    }
}
