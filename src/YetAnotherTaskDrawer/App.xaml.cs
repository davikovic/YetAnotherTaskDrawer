using System.Threading;
using System.Windows;
using YetAnotherTaskDrawer.Services;
using YetAnotherTaskDrawer.Views;
using Forms = System.Windows.Forms;

namespace YetAnotherTaskDrawer;

public partial class App : System.Windows.Application
{
    private readonly string _initialCommand;
    private readonly string? _initialFolderId;

    private ConfigService? _configService;
    private IconGeneratorService? _iconGenerator;
    private ShortcutService? _shortcutService;
    private ShellIconService? _shellIconService;
    private RealFolderService? _realFolderService;
    private LaunchService? _launchService;
    private ThemeService? _themeService;
    private IpcService? _ipcService;

    private FlyoutWindow? _flyoutWindow;
    private ManagerWindow? _managerWindow;
    private Forms.NotifyIcon? _trayIcon;

    public App(string initialCommand = "MANAGER", string? initialFolderId = null)
    {
        _initialCommand = initialCommand;
        _initialFolderId = initialFolderId;
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var command = _initialCommand;
        var folderId = _initialFolderId;

        // Primary resident instance
        _configService = new ConfigService();
        _configService.Load();

        _iconGenerator = new IconGeneratorService(_configService);
        _shortcutService = new ShortcutService(_configService, _iconGenerator);
        _shellIconService = new ShellIconService();
        _realFolderService = new RealFolderService();
        _launchService = new LaunchService();
        _themeService = new ThemeService();
        _themeService.ApplyTheme(_configService.Config.Theme);

        // Ensure icons and shortcuts exist for all configured folders
        foreach (var folder in _configService.Config.Folders)
        {
            try
            {
                _shortcutService.EnsureFolderShortcut(folder);
            }
            catch
            {
            }
        }

        _flyoutWindow = new FlyoutWindow(
            _configService,
            _shellIconService,
            _realFolderService,
            _launchService,
            _themeService,
            OpenManager);

        _configService.ConfigChanged += () => Dispatcher.BeginInvoke(() =>
        {
            RebuildTrayMenu();
            _flyoutWindow?.RefreshIfVisible();
        });

        SetupTrayIcon();

        _ipcService = new IpcService();
        _ipcService.MessageReceived += msg => Dispatcher.BeginInvoke(() => HandleIpcMessage(msg));
        _ipcService.StartServer();

        if (command == "OPEN" && !string.IsNullOrWhiteSpace(folderId))
        {
            OpenFolderFlyout(folderId);
        }
        else if (command != "BACKGROUND")
        {
            OpenManager(null);
        }
    }

    private void HandleIpcMessage(string message)
    {
        if (message.StartsWith("OPEN:", StringComparison.OrdinalIgnoreCase))
        {
            var id = message["OPEN:".Length..].Trim();
            OpenFolderFlyout(id);
        }
        else if (string.Equals(message, "MANAGER", StringComparison.OrdinalIgnoreCase))
        {
            OpenManager(null);
        }
    }

    private void OpenFolderFlyout(string folderId)
    {
        if (_configService is null || _flyoutWindow is null) return;
        var folder = _configService.GetFolder(folderId);
        if (folder is not null)
        {
            _flyoutWindow.ShowForFolder(folder);
        }
        else
        {
            OpenManager(null);
        }
    }

    private void OpenManager(string? folderId)
    {
        if (_configService is null || _iconGenerator is null || _shortcutService is null ||
            _shellIconService is null || _themeService is null || _flyoutWindow is null)
        {
            return;
        }

        _managerWindow ??= new ManagerWindow(
            _configService,
            _iconGenerator,
            _shortcutService,
            _shellIconService,
            _themeService,
            folder => _flyoutWindow.ShowForFolder(folder));

        _managerWindow.ShowAndSelectFolder(folderId);
    }

    private void SetupTrayIcon()
    {
        if (_iconGenerator is null) return;
        _trayIcon = new Forms.NotifyIcon
        {
            Icon = _iconGenerator.CreateTrayIcon(),
            Text = "YetAnotherTaskDrawer",
            Visible = true
        };

        _trayIcon.DoubleClick += (_, _) => Dispatcher.BeginInvoke(() => OpenManager(null));
        RebuildTrayMenu();
    }

    private void RebuildTrayMenu()
    {
        if (_trayIcon is null || _configService is null) return;

        var menu = new Forms.ContextMenuStrip();

        foreach (var folder in _configService.Config.Folders)
        {
            var captured = folder;
            var item = new Forms.ToolStripMenuItem(captured.Name);
            item.Click += (_, _) => Dispatcher.BeginInvoke(() => OpenFolderFlyout(captured.Id));
            menu.Items.Add(item);
        }

        if (_configService.Config.Folders.Count > 0)
        {
            menu.Items.Add(new Forms.ToolStripSeparator());
        }

        var manageItem = new Forms.ToolStripMenuItem("Gerenciar pastas...");
        manageItem.Click += (_, _) => Dispatcher.BeginInvoke(() => OpenManager(null));
        menu.Items.Add(manageItem);

        var exitItem = new Forms.ToolStripMenuItem("Sair");
        exitItem.Click += (_, _) => Dispatcher.BeginInvoke(ExitApplication);
        menu.Items.Add(exitItem);

        _trayIcon.ContextMenuStrip = menu;
    }

    private void ExitApplication()
    {
        _trayIcon?.Dispose();
        _trayIcon = null;
        _ipcService?.Dispose();
        _themeService?.Dispose();
        _managerWindow?.ForceClose();
        _flyoutWindow?.Close();
        Shutdown(0);
    }
}
