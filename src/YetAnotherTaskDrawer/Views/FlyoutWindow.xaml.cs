using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using YetAnotherTaskDrawer.Models;
using YetAnotherTaskDrawer.Native;
using YetAnotherTaskDrawer.Services;

namespace YetAnotherTaskDrawer.Views;

public sealed class FlyoutItemViewModel
{
    public required DrawerItem Model { get; init; }
    public required string DisplayName { get; init; }
    public required string ToolTipText { get; init; }
    public ImageSource? Icon { get; init; }
    public Visibility SubfolderChevronVisibility { get; init; } = Visibility.Collapsed;
}

public partial class FlyoutWindow : Window
{
    private readonly ConfigService _configService;
    private readonly ShellIconService _shellIconService;
    private readonly RealFolderService _realFolderService;
    private readonly LaunchService _launchService;
    private readonly ThemeService _themeService;
    private readonly Action<string?> _openManagerCallback;

    private DrawerFolder? _currentFolder;
    private readonly Stack<string> _navigationStack = new();
    private string? _currentRealPath;
    private FileSystemWatcher? _watcher;
    private readonly DispatcherTimer _reloadDebounceTimer;
    private DateTime _shownAtUtc = DateTime.MinValue;
    private bool _suppressAutoClose;

    private readonly ObservableCollection<FlyoutItemViewModel> _items = new();

    public string? ActiveFolderId => IsVisible ? _currentFolder?.Id : null;

    public FlyoutWindow(
        ConfigService configService,
        ShellIconService shellIconService,
        RealFolderService realFolderService,
        LaunchService launchService,
        ThemeService themeService,
        Action<string?> openManagerCallback)
    {
        InitializeComponent();

        _configService = configService;
        _shellIconService = shellIconService;
        _realFolderService = realFolderService;
        _launchService = launchService;
        _themeService = themeService;
        _openManagerCallback = openManagerCallback;

        GridItemsControl.ItemsSource = _items;
        ListItemsControl.ItemsSource = _items;

        _reloadDebounceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(160) };
        _reloadDebounceTimer.Tick += (_, _) =>
        {
            _reloadDebounceTimer.Stop();
            if (IsVisible) ReloadCurrentItems();
        };

        SourceInitialized += (_, _) => _themeService.ApplyWindowDwm(this, useAcrylic: true);
    }

    public void ShowForFolder(DrawerFolder folder)
    {
        // Toggle off if already open for the same folder
        if (IsVisible && string.Equals(_currentFolder?.Id, folder.Id, StringComparison.OrdinalIgnoreCase))
        {
            HideFlyout();
            return;
        }

        _currentFolder = folder;
        _navigationStack.Clear();
        _currentRealPath = folder.Mode == FolderMode.RealFolder ? folder.RealFolderPath : null;

        ApplyFolderVisuals();
        ReloadCurrentItems();
        SetupWatcher();

        _shownAtUtc = DateTime.UtcNow;
        Show();
        UpdateLayout();
        PositionNearCursor();
        Activate();

        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
        {
            Win32Interop.SetForegroundWindow(hwnd);
        }
    }

    public void RefreshIfVisible()
    {
        if (!IsVisible || _currentFolder is null) return;
        var updated = _configService.GetFolder(_currentFolder.Id);
        if (updated is null)
        {
            HideFlyout();
            return;
        }
        _currentFolder = updated;
        ApplyFolderVisuals();
        ReloadCurrentItems();
    }

    public void HideFlyout()
    {
        DisposeWatcher();
        DropOverlay.Visibility = Visibility.Collapsed;
        Hide();
    }

    private void ApplyFolderVisuals()
    {
        if (_currentFolder is null) return;

        bool isReal = _currentFolder.Mode == FolderMode.RealFolder;
        OpenExplorerButton.Visibility = isReal ? Visibility.Visible : Visibility.Collapsed;
        BackButton.Visibility = _navigationStack.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        if (isReal && !string.IsNullOrWhiteSpace(_currentRealPath) && _navigationStack.Count > 0)
        {
            TitleText.Text = new DirectoryInfo(_currentRealPath).Name;
            TitleText.ToolTip = _currentRealPath;
        }
        else
        {
            TitleText.Text = _currentFolder.Name;
            TitleText.ToolTip = isReal ? _currentFolder.RealFolderPath : null;
        }

        bool isGrid = _currentFolder.ViewMode == FlyoutViewMode.Grid;
        GridItemsControl.Visibility = isGrid ? Visibility.Visible : Visibility.Collapsed;
        ListItemsControl.Visibility = isGrid ? Visibility.Collapsed : Visibility.Visible;
        ToggleViewButton.Content = isGrid ? "\uE8FD" : "\uE80A";
        ToggleViewButton.ToolTip = isGrid ? "Mudar para lista" : "Mudar para grade";

        UpdateAdaptiveWidth();
    }

    private void UpdateAdaptiveWidth()
    {
        if (_currentFolder is null) return;

        if (_currentFolder.ViewMode == FlyoutViewMode.List)
        {
            Width = 264;
            return;
        }

        // Compact adaptive grid width: 2 cols for 1-2 items, 3 cols for 3 items, 4 cols for 4+ items
        int cols = _items.Count == 0 ? 3 : Math.Clamp(_items.Count, 2, 4);
        Width = (cols * 78) + 20;
    }

    private void ReloadCurrentItems()
    {
        _items.Clear();
        if (_currentFolder is null) return;

        List<DrawerItem> sourceItems;
        if (_currentFolder.Mode == FolderMode.RealFolder)
        {
            sourceItems = !string.IsNullOrWhiteSpace(_currentRealPath)
                ? _realFolderService.ListDirectoryItems(_currentRealPath)
                : new List<DrawerItem>();
        }
        else
        {
            sourceItems = _currentFolder.Items;
        }

        bool isRealMode = _currentFolder.Mode == FolderMode.RealFolder;
        foreach (var item in sourceItems)
        {
            _items.Add(new FlyoutItemViewModel
            {
                Model = item,
                DisplayName = item.Name,
                ToolTipText = item.TargetPath,
                Icon = _shellIconService.GetItemIcon(item),
                SubfolderChevronVisibility = (isRealMode && item.IsDirectory) ? Visibility.Visible : Visibility.Collapsed
            });
        }

        if (_items.Count == 0)
        {
            EmptyStatePanel.Visibility = Visibility.Visible;
            EmptyStateText.Text = _currentFolder.Mode == FolderMode.RealFolder
                ? (string.IsNullOrWhiteSpace(_currentRealPath) || !Directory.Exists(_currentRealPath)
                    ? "Pasta real não encontrada.\nConfigure o caminho no gerenciador."
                    : "Pasta vazia — arraste arquivos para cá")
                : "Arraste arquivos, pastas ou atalhos aqui";
        }
        else
        {
            EmptyStatePanel.Visibility = Visibility.Collapsed;
        }

        UpdateAdaptiveWidth();
        ItemsScrollViewer.ScrollToTop();
    }

    private void PositionNearCursor()
    {
        Win32Interop.GetCursorPos(out var pt);
        var screen = System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point(pt.X, pt.Y));
        var workArea = screen.WorkingArea;

        var dpi = VisualTreeHelper.GetDpi(this);
        double scaleX = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1.0;
        double scaleY = dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1.0;

        double workLeft = workArea.Left / scaleX;
        double workTop = workArea.Top / scaleY;
        double workRight = workArea.Right / scaleX;
        double workBottom = workArea.Bottom / scaleY;

        double cursorX = pt.X / scaleX;
        double cursorY = pt.Y / scaleY;

        Measure(new System.Windows.Size(Width, MaxHeight));
        double popupWidth = ActualWidth > 1 ? ActualWidth : Width;
        double measuredHeight = ActualHeight > 1 ? ActualHeight : DesiredSize.Height;
        double popupHeight = Math.Min(MaxHeight, Math.Max(90, measuredHeight));
        const double margin = 6;

        double targetLeft = cursorX - (popupWidth / 2.0);
        targetLeft = Math.Max(workLeft + margin, Math.Min(targetLeft, workRight - popupWidth - margin));

        double targetTop;
        if (cursorY >= workBottom - 4)
        {
            // Taskbar at bottom (standard Windows 11)
            targetTop = workBottom - popupHeight - margin;
        }
        else if (cursorY <= workTop + 4)
        {
            // Taskbar at top
            targetTop = workTop + margin;
        }
        else
        {
            // Dock above cursor or near bottom of work area
            targetTop = Math.Min(workBottom - popupHeight - margin, Math.Max(workTop + margin, cursorY - popupHeight - margin));
        }

        Left = targetLeft;
        Top = targetTop;
    }

    private void SetupWatcher()
    {
        DisposeWatcher();
        if (_currentFolder?.Mode != FolderMode.RealFolder ||
            string.IsNullOrWhiteSpace(_currentRealPath) ||
            !Directory.Exists(_currentRealPath))
        {
            return;
        }

        try
        {
            _watcher = new FileSystemWatcher(_currentRealPath)
            {
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite,
                IncludeSubdirectories = false,
                EnableRaisingEvents = true
            };

            FileSystemEventHandler onChange = (_, _) => Dispatcher.BeginInvoke(() =>
            {
                _reloadDebounceTimer.Stop();
                _reloadDebounceTimer.Start();
            });

            _watcher.Created += onChange;
            _watcher.Deleted += onChange;
            _watcher.Renamed += (_, _) => onChange(this, null!);
        }
        catch
        {
            DisposeWatcher();
        }
    }

    private void DisposeWatcher()
    {
        if (_watcher is not null)
        {
            _watcher.EnableRaisingEvents = false;
            _watcher.Dispose();
            _watcher = null;
        }
    }

    private void ItemButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { Tag: FlyoutItemViewModel vm } || _currentFolder is null)
            return;

        // In RealFolder mode, clicking a subfolder navigates inside the flyout
        if (_currentFolder.Mode == FolderMode.RealFolder && vm.Model.IsDirectory && Directory.Exists(vm.Model.TargetPath))
        {
            if (!string.IsNullOrWhiteSpace(_currentRealPath))
            {
                _navigationStack.Push(_currentRealPath);
            }
            _currentRealPath = vm.Model.TargetPath;
            ApplyFolderVisuals();
            ReloadCurrentItems();
            SetupWatcher();
            return;
        }

        _launchService.LaunchItem(vm.Model);
        HideFlyout();
    }

    private void ItemButton_RightClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: FlyoutItemViewModel vm } || _currentFolder is null)
            return;

        var menu = new ContextMenu();
        menu.Opened += (_, _) => _suppressAutoClose = true;
        menu.Closed += (_, _) => _suppressAutoClose = false;

        var openItem = new MenuItem { Header = "Abrir" };
        openItem.Click += (_, _) =>
        {
            _launchService.LaunchItem(vm.Model);
            HideFlyout();
        };
        menu.Items.Add(openItem);

        if (!vm.Model.IsUrl)
        {
            var explorerItem = new MenuItem
            {
                Header = vm.Model.IsDirectory ? "Abrir no Explorer" : "Mostrar no Explorer"
            };
            explorerItem.Click += (_, _) =>
            {
                _launchService.OpenInExplorer(vm.Model.TargetPath);
                HideFlyout();
            };
            menu.Items.Add(explorerItem);
        }

        if (_currentFolder.Mode == FolderMode.Collection)
        {
            menu.Items.Add(new Separator());
            var removeItem = new MenuItem { Header = "Remover da coleção" };
            removeItem.Click += (_, _) =>
            {
                _currentFolder.Items.RemoveAll(i => i.Id == vm.Model.Id);
                _configService.Save();
                ReloadCurrentItems();
            };
            menu.Items.Add(removeItem);
        }

        menu.PlacementTarget = sender as UIElement;
        menu.IsOpen = true;
        e.Handled = true;
    }

    private void BackButton_Click(object sender, RoutedEventArgs e)
    {
        if (_navigationStack.Count == 0) return;
        _currentRealPath = _navigationStack.Pop();
        ApplyFolderVisuals();
        ReloadCurrentItems();
        SetupWatcher();
    }

    private void OpenExplorerButton_Click(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(_currentRealPath))
        {
            _launchService.OpenInExplorer(_currentRealPath);
            HideFlyout();
        }
    }

    private void ToggleViewButton_Click(object sender, RoutedEventArgs e)
    {
        if (_currentFolder is null) return;
        _currentFolder.ViewMode = _currentFolder.ViewMode == FlyoutViewMode.Grid
            ? FlyoutViewMode.List
            : FlyoutViewMode.Grid;
        _configService.Save();
        ApplyFolderVisuals();
    }

    private void ManageButton_Click(object sender, RoutedEventArgs e)
    {
        var folderId = _currentFolder?.Id;
        HideFlyout();
        _openManagerCallback(folderId);
    }

    private void Window_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            HideFlyout();
            e.Handled = true;
        }
        else if (e.Key == Key.Back && _navigationStack.Count > 0)
        {
            BackButton_Click(sender, e);
            e.Handled = true;
        }
    }

    private void Window_Deactivated(object sender, EventArgs e)
    {
        if (_suppressAutoClose) return;
        if ((DateTime.UtcNow - _shownAtUtc).TotalMilliseconds < 180) return;
        HideFlyout();
    }

    private void Window_PreviewDragEnter(object sender, System.Windows.DragEventArgs e)
    {
        if (CanAcceptDrop(e.Data))
        {
            DropOverlayText.Text = _currentFolder?.Mode == FolderMode.RealFolder
                ? "Soltar para copiar nesta pasta"
                : "Soltar para adicionar à coleção";
            DropOverlay.Visibility = Visibility.Visible;
            e.Effects = System.Windows.DragDropEffects.Copy;
            e.Handled = true;
        }
        else
        {
            e.Effects = System.Windows.DragDropEffects.None;
        }
    }

    private void Window_PreviewDragOver(object sender, System.Windows.DragEventArgs e)
    {
        e.Effects = CanAcceptDrop(e.Data) ? System.Windows.DragDropEffects.Copy : System.Windows.DragDropEffects.None;
        e.Handled = true;
    }

    private void Window_PreviewDragLeave(object sender, System.Windows.DragEventArgs e)
    {
        DropOverlay.Visibility = Visibility.Collapsed;
    }

    private void Window_Drop(object sender, System.Windows.DragEventArgs e)
    {
        DropOverlay.Visibility = Visibility.Collapsed;
        if (_currentFolder is null) return;

        if (e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop))
        {
            var paths = (string[]?)e.Data.GetData(System.Windows.DataFormats.FileDrop);
            if (paths is null || paths.Length == 0) return;

            if (_currentFolder.Mode == FolderMode.RealFolder)
            {
                if (!string.IsNullOrWhiteSpace(_currentRealPath))
                {
                    _realFolderService.CopyDroppedEntriesIntoDirectory(paths, _currentRealPath);
                    ReloadCurrentItems();
                }
            }
            else
            {
                bool changed = false;
                foreach (var path in paths)
                {
                    if (!_currentFolder.Items.Any(i => string.Equals(i.TargetPath, path, StringComparison.OrdinalIgnoreCase)))
                    {
                        _currentFolder.Items.Add(LaunchService.CreateFromPath(path));
                        changed = true;
                    }
                }
                if (changed)
                {
                    _configService.Save();
                    ReloadCurrentItems();
                }
            }
            e.Handled = true;
        }
        else if (_currentFolder.Mode == FolderMode.Collection && e.Data.GetDataPresent(System.Windows.DataFormats.UnicodeText))
        {
            var text = (e.Data.GetData(System.Windows.DataFormats.UnicodeText) as string)?.Trim();
            if (LaunchService.IsAllowedHttpUrl(text))
            {
                _currentFolder.Items.Add(LaunchService.CreateFromUrl(text!));
                _configService.Save();
                ReloadCurrentItems();
                e.Handled = true;
            }
        }
    }

    private bool CanAcceptDrop(System.Windows.IDataObject data)
    {
        if (data.GetDataPresent(System.Windows.DataFormats.FileDrop))
            return true;

        if (_currentFolder?.Mode == FolderMode.Collection && data.GetDataPresent(System.Windows.DataFormats.UnicodeText))
        {
            var text = (data.GetData(System.Windows.DataFormats.UnicodeText) as string)?.Trim();
            return !string.IsNullOrWhiteSpace(text) &&
                   (text.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || text.StartsWith("https://", StringComparison.OrdinalIgnoreCase));
        }

        return false;
    }
}
