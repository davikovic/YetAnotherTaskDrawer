# YetAnotherTaskDrawer

Native Windows 11 taskbar folders (C# / .NET 8 WPF) with fast Acrylic flyouts, independent taskbar pins, and real-time directory mirroring.

![YetAnotherTaskDrawer Demo](docs/assets/demo-motion.gif)

## Features

- **Two Folder Modes:**
  - **Shortcut Collection:** Group applications, files, folders, and `http://`/`https://` links without moving the originals, with drag-and-drop and manual reordering.
  - **Real Folder Stack:** Mirror any Windows directory in real time using `FileSystemWatcher`. Clicking subfolders navigates inside the flyout with a back button and an option to open in Explorer.
- **Independent Taskbar Pins:** Each drawer generates its own `.lnk` shortcut with a unique `System.AppUserModel.ID` (`YetAnotherTaskDrawer.Folder.<id>`), keeping every pinned folder separate on the Windows 11 taskbar.
- **Customizable Folder Icons:** Choose from 16 built-in vector presets (`Pasta`, `Robô`, `Joystick`, `Utilitários`, `Terminal`, `Trabalho`, `Estudos`, `Comunicação`, `Design`, `Áudio`, `Mídia`, `Web`, `Ações Rápidas`, `Segurança`, `Favoritos`, `Nuvem`) in **Folder** or **Tile** styles with custom accent colors, or use any `.ico` / `.png` / `.jpg` image.
- **Fast Resident Flyout:** Single-instance tray app using Named Pipe IPC (`CurrentUserOnly`) for instant flyout opening above the clicked taskbar icon, Grid/List view toggle, and automatic Windows light/dark theme sync.

## Screenshots

### Manager & Icon Picker
| Manager (Dark Theme) | 16-Preset Icon Picker |
| --- | --- |
| ![Manager Dark](docs/assets/manager-dark.png) | ![Icon Picker](docs/assets/icon-picker.png) |

### Acrylic Flyout (Grid & List Views)
![Acrylic Flyout Grid and List](docs/assets/flyout-grid.png)

## Quick Start

### Requirements
- Windows 11 (or Windows 10)
- [.NET 8 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/8.0) (to run) or [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) (to build from source)

### Build & Publish
```powershell
dotnet build YetAnotherTaskDrawer.sln -c Release
dotnet publish src\YetAnotherTaskDrawer\YetAnotherTaskDrawer.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o dist
```

### Usage
1. Run `dist\YetAnotherTaskDrawer.exe` to open the Manager.
2. Create or customize your folders (Collection or Real Folder) and pick an icon/accent color.
3. Click **Fixar na barra** to reveal the generated `.lnk` shortcut in Explorer, then right-click it and select **Pin to taskbar**.
4. Click the pinned icon on your taskbar to open its flyout.

## Architecture

| Component | Responsibility |
| --- | --- |
| `Program.cs` | Single-instance `Mutex` check and fast IPC forwarding for `--open <id>` / `--manager` |
| `Services/IpcService.cs` | `NamedPipeServerStream` (`CurrentUserOnly`) for sub-50ms flyout activation |
| `Services/ShortcutService.cs` | Generates `.lnk` files with unique `AppUserModelID` and syncs `User Pinned\TaskBar` |
| `Services/IconGeneratorService.cs` | Renders multi-size `.ico` files for 16 presets, styles, and custom images |
| `Services/ShellIconService.cs` | Extracts and caches native Windows Shell icons (resolving `.lnk` without shortcut arrows) |
| `Views/FlyoutWindow.xaml` | DWM Acrylic flyout with cursor-anchored positioning, Grid/List toggle, and drag-and-drop |
| `Views/ManagerWindow.xaml` | Integrated titlebar manager for folders, items, presets, and theme settings |

## Security & Privacy

- **100% Local:** All configuration and generated icons live locally under `%LOCALAPPDATA%\YetAnotherTaskDrawer` (or `YATD_DATA_DIR` if overridden). No telemetry or external network calls.
- **Scoped IPC:** The Named Pipe server uses `PipeOptions.CurrentUserOnly` so only processes under the same Windows user SID can send commands.
- **URL & Path Safety:** Web links are restricted to `http://` and `https://` schemes, folder IDs are sanitized before shortcut generation, and recursive directory copies skip reparse points/junctions.
