using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using YetAnotherTaskDrawer.Models;
using YetAnotherTaskDrawer.Services;

namespace YetAnotherTaskDrawer.Views;

public sealed class SidebarFolderItem
{
    public required DrawerFolder Folder { get; init; }
    public string Name => Folder.Name;
    public string ModeLabel => Folder.Mode == FolderMode.RealFolder ? "Pasta real" : $"{Folder.Items.Count} {(Folder.Items.Count == 1 ? "item" : "itens")}";
    public ImageSource? IconPreview { get; init; }
}

public sealed class ManagerCollectionItem
{
    public required DrawerItem Model { get; init; }
    public string DisplayName => Model.Name;
    public string TargetPath => Model.TargetPath;
    public ImageSource? Icon { get; init; }
}

public sealed class IconPresetItemViewModel
{
    public required FolderIconPreset Preset { get; init; }
    public required string DisplayName { get; init; }
    public required string ToolTipText { get; init; }
    public required ImageSource Preview { get; init; }
    public required System.Windows.Media.Brush BackgroundBrush { get; init; }
    public required System.Windows.Media.Brush BorderBrush { get; init; }
}

public partial class ManagerWindow : Window, INotifyPropertyChanged
{
    private static readonly string[] AccentPalette =
    {
        "#3B82F6", "#10B981", "#F59E0B", "#EF4444",
        "#8B5CF6", "#06B6D4", "#64748B", "#EC4899"
    };

    private readonly ConfigService _configService;
    private readonly IconGeneratorService _iconGenerator;
    private readonly ShortcutService _shortcutService;
    private readonly ShellIconService _shellIconService;
    private readonly ThemeService _themeService;
    private readonly Action<DrawerFolder> _previewFlyoutCallback;

    private readonly ObservableCollection<SidebarFolderItem> _sidebarFolders = new();
    private readonly ObservableCollection<ManagerCollectionItem> _collectionItems = new();

    private DrawerFolder? _selectedFolder;
    private ImageSource? _iconPreview;
    private bool _isLoadingUi;
    private bool _allowClose;

    public event PropertyChangedEventHandler? PropertyChanged;

    public ImageSource? IconPreview
    {
        get => _iconPreview;
        set
        {
            _iconPreview = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IconPreview)));
        }
    }

    public ManagerWindow(
        ConfigService configService,
        IconGeneratorService iconGenerator,
        ShortcutService shortcutService,
        ShellIconService shellIconService,
        ThemeService themeService,
        Action<DrawerFolder> previewFlyoutCallback)
    {
        InitializeComponent();

        _configService = configService;
        _iconGenerator = iconGenerator;
        _shortcutService = shortcutService;
        _shellIconService = shellIconService;
        _themeService = themeService;
        _previewFlyoutCallback = previewFlyoutCallback;

        ColorSwatchesControl.ItemsSource = AccentPalette;
        FoldersListBox.ItemsSource = _sidebarFolders;
        CollectionItemsListBox.ItemsSource = _collectionItems;

        SourceInitialized += (_, _) => _themeService.ApplyWindowDwm(this);
        SyncThemeRadios();
        ReloadSidebar(selectFolderId: _configService.Config.Folders.FirstOrDefault()?.Id);
    }

    public void ShowAndSelectFolder(string? folderId = null)
    {
        ReloadSidebar(folderId ?? _selectedFolder?.Id ?? _configService.Config.Folders.FirstOrDefault()?.Id);
        if (!IsVisible)
        {
            Show();
        }
        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }
        Activate();
    }

    public void ForceClose()
    {
        _allowClose = true;
        Close();
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (!_allowClose)
        {
            e.Cancel = true;
            Hide();
        }
    }

    private void MinimizeWindow_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void CloseWindow_Click(object sender, RoutedEventArgs e) => Hide();

    private void SyncThemeRadios()
    {
        _isLoadingUi = true;
        ThemeSystemRadio.IsChecked = _configService.Config.Theme == ThemePreference.System;
        ThemeDarkRadio.IsChecked = _configService.Config.Theme == ThemePreference.Dark;
        ThemeLightRadio.IsChecked = _configService.Config.Theme == ThemePreference.Light;
        _isLoadingUi = false;
    }

    private void ReloadSidebar(string? selectFolderId)
    {
        _isLoadingUi = true;
        _sidebarFolders.Clear();

        foreach (var folder in _configService.Config.Folders)
        {
            var icoPath = _iconGenerator.EnsureFolderIcon(folder);
            _sidebarFolders.Add(new SidebarFolderItem
            {
                Folder = folder,
                IconPreview = _shellIconService.LoadIcoPreview(icoPath)
            });
        }

        var match = _sidebarFolders.FirstOrDefault(f => string.Equals(f.Folder.Id, selectFolderId, StringComparison.OrdinalIgnoreCase))
                    ?? _sidebarFolders.FirstOrDefault();

        FoldersListBox.SelectedItem = match;
        _isLoadingUi = false;

        LoadSelectedFolder(match?.Folder);
    }

    private void LoadSelectedFolder(DrawerFolder? folder)
    {
        _selectedFolder = folder;
        EditorRoot.IsEnabled = folder is not null;
        if (folder is null)
        {
            FolderNameTextBox.Text = string.Empty;
            RealFolderPathTextBox.Text = string.Empty;
            IconPreview = null;
            _collectionItems.Clear();
            return;
        }

        _isLoadingUi = true;
        FolderNameTextBox.Text = folder.Name;
        RealFolderPathTextBox.Text = folder.RealFolderPath ?? string.Empty;

        CollectionModeRadio.IsChecked = folder.Mode == FolderMode.Collection;
        RealFolderModeRadio.IsChecked = folder.Mode == FolderMode.RealFolder;

        CollectionConfigPanel.Visibility = folder.Mode == FolderMode.Collection ? Visibility.Visible : Visibility.Collapsed;
        RealFolderConfigPanel.Visibility = folder.Mode == FolderMode.RealFolder ? Visibility.Visible : Visibility.Collapsed;
        bool hasCustomImg = !string.IsNullOrWhiteSpace(folder.CustomIconSourcePath);
        ResetIconButton.Visibility = hasCustomImg ? Visibility.Visible : Visibility.Collapsed;
        PopupResetIconButton.Visibility = hasCustomImg ? Visibility.Visible : Visibility.Collapsed;

        StyleFolderBadgeRadio.IsChecked = folder.IconStyle == FolderIconStyle.FolderBadge;
        StyleTileRadio.IsChecked = folder.IconStyle == FolderIconStyle.Tile;

        RefreshIconPreview(folder);
        ReloadCollectionItems(folder);
        StatusText.Text = string.Empty;
        _isLoadingUi = false;
    }

    private void RefreshIconPresetsGrid()
    {
        if (_selectedFolder is null) return;

        var selectedBg = (System.Windows.Media.Brush)FindResource("SelectedBgBrush");
        var selectedBorder = (System.Windows.Media.Brush)FindResource("AccentBrush");
        var transparent = System.Windows.Media.Brushes.Transparent;
        bool usingPreset = string.IsNullOrWhiteSpace(_selectedFolder.CustomIconSourcePath);

        var items = new List<IconPresetItemViewModel>(IconPresetCatalog.All.Count);
        foreach (var info in IconPresetCatalog.All)
        {
            bool isSelected = usingPreset && _selectedFolder.IconPreset == info.Preset;
            items.Add(new IconPresetItemViewModel
            {
                Preset = info.Preset,
                DisplayName = info.DisplayName,
                ToolTipText = $"{info.DisplayName} — {info.Description}",
                Preview = _iconGenerator.RenderPresetPreview(info.Preset, _selectedFolder.IconStyle, _selectedFolder.AccentColor, 48),
                BackgroundBrush = isSelected ? selectedBg : transparent,
                BorderBrush = isSelected ? selectedBorder : transparent
            });
        }

        IconPresetsControl.ItemsSource = items;
    }

    private void IconPickerButton_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedFolder is null) return;
        RefreshIconPresetsGrid();
        IconPickerPopup.IsOpen = !IconPickerPopup.IsOpen;
    }

    private void IconStyleRadio_Checked(object sender, RoutedEventArgs e)
    {
        if (_isLoadingUi || _selectedFolder is null) return;
        var newStyle = StyleTileRadio.IsChecked == true ? FolderIconStyle.Tile : FolderIconStyle.FolderBadge;
        if (_selectedFolder.IconStyle == newStyle) return;

        _selectedFolder.IconStyle = newStyle;
        _selectedFolder.CustomIconSourcePath = null;
        SaveAndRebuildShortcut("Estilo do ícone atualizado");
        if (IconPickerPopup.IsOpen)
        {
            RefreshIconPresetsGrid();
        }
    }

    private void IconPreset_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedFolder is null || sender is not System.Windows.Controls.Button { Tag: IconPresetItemViewModel vm }) return;
        _selectedFolder.IconPreset = vm.Preset;
        _selectedFolder.CustomIconSourcePath = null;
        IconPickerPopup.IsOpen = false;
        SaveAndRebuildShortcut($"Ícone '{vm.DisplayName}' aplicado");
    }

    private void RefreshIconPreview(DrawerFolder folder)
    {
        var icoPath = _iconGenerator.EnsureFolderIcon(folder);
        IconPreview = _shellIconService.LoadIcoPreview(icoPath);
    }

    private void ReloadCollectionItems(DrawerFolder folder)
    {
        _collectionItems.Clear();
        foreach (var item in folder.Items)
        {
            _collectionItems.Add(new ManagerCollectionItem
            {
                Model = item,
                Icon = _shellIconService.GetItemIcon(item)
            });
        }
        CollectionEmptyHint.Visibility = _collectionItems.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void SaveAndRebuildShortcut(string statusMessage = "Salvo")
    {
        if (_selectedFolder is null) return;
        _configService.Save();
        _shortcutService.EnsureFolderShortcut(_selectedFolder);
        ReloadSidebar(_selectedFolder.Id);
        StatusText.Text = statusMessage;
    }

    private void FoldersListBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isLoadingUi) return;
        if (FoldersListBox.SelectedItem is SidebarFolderItem item)
        {
            LoadSelectedFolder(item.Folder);
        }
    }

    private void NewFolderButton_Click(object sender, RoutedEventArgs e)
    {
        var nextIndex = _configService.Config.Folders.Count + 1;
        var folder = new DrawerFolder
        {
            Name = $"Pasta {nextIndex}",
            Mode = FolderMode.Collection,
            ViewMode = FlyoutViewMode.Grid,
            AccentColor = AccentPalette[(nextIndex - 1) % AccentPalette.Length]
        };

        _configService.Config.Folders.Add(folder);
        _configService.Save();
        _shortcutService.EnsureFolderShortcut(folder);
        ReloadSidebar(folder.Id);
        FolderNameTextBox.Focus();
        FolderNameTextBox.SelectAll();
    }

    private void FolderNameTextBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (_isLoadingUi || _selectedFolder is null) return;
        var newName = FolderNameTextBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(newName))
        {
            FolderNameTextBox.Text = _selectedFolder.Name;
            return;
        }
        if (!string.Equals(newName, _selectedFolder.Name, StringComparison.Ordinal))
        {
            _selectedFolder.Name = newName;
            SaveAndRebuildShortcut("Nome e atalho atualizados");
        }
    }

    private void ColorSwatch_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedFolder is null || sender is not System.Windows.Controls.Button { Tag: string hex }) return;
        _selectedFolder.AccentColor = hex;
        _selectedFolder.CustomIconSourcePath = null;
        SaveAndRebuildShortcut("Ícone atualizado (refixe o atalho se já estiver na barra)");
    }

    private void PickCustomIconButton_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedFolder is null) return;
        IconPickerPopup.IsOpen = false;
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Escolher imagem ou ícone",
            Filter = "Imagens e Ícones (*.ico;*.png;*.jpg;*.jpeg;*.bmp)|*.ico;*.png;*.jpg;*.jpeg;*.bmp"
        };

        if (dlg.ShowDialog() == true)
        {
            _selectedFolder.CustomIconSourcePath = dlg.FileName;
            SaveAndRebuildShortcut("Ícone atualizado");
        }
    }

    private void ResetIconButton_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedFolder is null) return;
        _selectedFolder.CustomIconSourcePath = null;
        IconPickerPopup.IsOpen = false;
        SaveAndRebuildShortcut("Ícone restaurado");
    }

    private void ModeRadio_Changed(object sender, RoutedEventArgs e)
    {
        if (_isLoadingUi || _selectedFolder is null) return;
        var newMode = RealFolderModeRadio.IsChecked == true ? FolderMode.RealFolder : FolderMode.Collection;
        if (_selectedFolder.Mode == newMode) return;

        _selectedFolder.Mode = newMode;
        CollectionConfigPanel.Visibility = newMode == FolderMode.Collection ? Visibility.Visible : Visibility.Collapsed;
        RealFolderConfigPanel.Visibility = newMode == FolderMode.RealFolder ? Visibility.Visible : Visibility.Collapsed;
        SaveAndRebuildShortcut("Modo atualizado");
    }

    private void RealFolderPathTextBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (_isLoadingUi || _selectedFolder is null) return;
        var path = RealFolderPathTextBox.Text.Trim();
        if (!string.Equals(path, _selectedFolder.RealFolderPath, StringComparison.Ordinal))
        {
            _selectedFolder.RealFolderPath = path;
            SaveAndRebuildShortcut("Caminho atualizado");
        }
    }

    private void BrowseRealFolderButton_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedFolder is null) return;
        using var dlg = new System.Windows.Forms.FolderBrowserDialog
        {
            Description = "Escolha a pasta do Windows para espelhar",
            UseDescriptionForTitle = true,
            SelectedPath = Directory.Exists(_selectedFolder.RealFolderPath) ? _selectedFolder.RealFolderPath : string.Empty
        };

        if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK)
        {
            _selectedFolder.RealFolderPath = dlg.SelectedPath;
            RealFolderPathTextBox.Text = dlg.SelectedPath;
            SaveAndRebuildShortcut("Pasta vinculada");
        }
    }

    private void AddFilesButton_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedFolder is null) return;
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Adicionar arquivos ou aplicativos",
            Multiselect = true,
            DereferenceLinks = false
        };

        if (dlg.ShowDialog() == true)
        {
            AddPathsToSelectedCollection(dlg.FileNames);
        }
    }

    private void AddDirectoryButton_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedFolder is null) return;
        using var dlg = new System.Windows.Forms.FolderBrowserDialog
        {
            Description = "Escolha uma pasta para adicionar à coleção",
            UseDescriptionForTitle = true
        };

        if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK)
        {
            AddPathsToSelectedCollection(new[] { dlg.SelectedPath });
        }
    }

    private void ToggleAddUrlPanel_Click(object sender, RoutedEventArgs e)
    {
        AddUrlBar.Visibility = AddUrlBar.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
        if (AddUrlBar.Visibility == Visibility.Visible)
        {
            UrlValueTextBox.Focus();
        }
    }

    private void ConfirmAddUrlButton_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedFolder is null) return;
        var url = UrlValueTextBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(url)) return;

        try
        {
            _selectedFolder.Items.Add(LaunchService.CreateFromUrl(url, UrlTitleTextBox.Text));
            UrlTitleTextBox.Text = string.Empty;
            UrlValueTextBox.Text = string.Empty;
            AddUrlBar.Visibility = Visibility.Collapsed;
            SaveAndRebuildShortcut("Link adicionado");
        }
        catch (ArgumentException)
        {
            StatusText.Text = "URL inválida (use http:// ou https://)";
        }
    }

    private void CollectionItems_Drop(object sender, System.Windows.DragEventArgs e)
    {
        if (_selectedFolder?.Mode != FolderMode.Collection) return;
        if (e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop))
        {
            var paths = (string[]?)e.Data.GetData(System.Windows.DataFormats.FileDrop);
            if (paths is not null && paths.Length > 0)
            {
                AddPathsToSelectedCollection(paths);
            }
        }
    }

    private void AddPathsToSelectedCollection(IEnumerable<string> paths)
    {
        if (_selectedFolder is null) return;
        bool changed = false;
        foreach (var path in paths)
        {
            if (!_selectedFolder.Items.Any(i => string.Equals(i.TargetPath, path, StringComparison.OrdinalIgnoreCase)))
            {
                _selectedFolder.Items.Add(LaunchService.CreateFromPath(path));
                changed = true;
            }
        }
        if (changed)
        {
            SaveAndRebuildShortcut("Itens adicionados");
        }
    }

    private void MoveItemUp_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedFolder is null || sender is not System.Windows.Controls.Button { Tag: ManagerCollectionItem vm }) return;
        var idx = _selectedFolder.Items.FindIndex(i => i.Id == vm.Model.Id);
        if (idx > 0)
        {
            (_selectedFolder.Items[idx - 1], _selectedFolder.Items[idx]) = (_selectedFolder.Items[idx], _selectedFolder.Items[idx - 1]);
            SaveAndRebuildShortcut("Ordem atualizada");
        }
    }

    private void MoveItemDown_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedFolder is null || sender is not System.Windows.Controls.Button { Tag: ManagerCollectionItem vm }) return;
        var idx = _selectedFolder.Items.FindIndex(i => i.Id == vm.Model.Id);
        if (idx >= 0 && idx < _selectedFolder.Items.Count - 1)
        {
            (_selectedFolder.Items[idx + 1], _selectedFolder.Items[idx]) = (_selectedFolder.Items[idx], _selectedFolder.Items[idx + 1]);
            SaveAndRebuildShortcut("Ordem atualizada");
        }
    }

    private void RemoveItem_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedFolder is null || sender is not System.Windows.Controls.Button { Tag: ManagerCollectionItem vm }) return;
        _selectedFolder.Items.RemoveAll(i => i.Id == vm.Model.Id);
        SaveAndRebuildShortcut("Item removido");
    }

    private void OpenShortcutButton_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedFolder is null) return;
        _shortcutService.RevealShortcutInExplorer(_selectedFolder);
        StatusText.Text = "Botão direito no atalho → Fixar na barra de tarefas";
    }

    private void TestFlyoutButton_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedFolder is null) return;
        _previewFlyoutCallback(_selectedFolder);
    }

    private void DeleteFolderButton_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedFolder is null) return;
        var confirm = System.Windows.MessageBox.Show(
            $"Excluir a pasta \"{_selectedFolder.Name}\" da barra de tarefas?\n(Os arquivos originais do Windows não serão apagados.)",
            "Excluir pasta",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (confirm != MessageBoxResult.Yes) return;

        var id = _selectedFolder.Id;
        _configService.Config.Folders.RemoveAll(f => f.Id == id);
        _shortcutService.DeleteFolderArtifacts(id);
        _configService.Save();
        ReloadSidebar(_configService.Config.Folders.FirstOrDefault()?.Id);
    }

    private void ThemeRadio_Checked(object sender, RoutedEventArgs e)
    {
        if (_isLoadingUi) return;

        var pref = ThemeDarkRadio.IsChecked == true ? ThemePreference.Dark
                 : ThemeLightRadio.IsChecked == true ? ThemePreference.Light
                 : ThemePreference.System;

        if (_configService.Config.Theme == pref) return;
        _configService.Config.Theme = pref;
        _configService.Save();
        _themeService.ApplyTheme(pref);
    }
}
