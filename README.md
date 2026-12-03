# Daemonic

A desktop GUI for managing systemd services on Linux, built with Avalonia 12 and .NET 10.

## Features

- Browse **system** and **user** (`systemctl --user`) services, search and filter by state
- **Start / stop / restart / enable / disable** services; state updates live via D-Bus signals
- **Journal logs** per service with live follow, priority colouring and copy
- **Favorites**: star services to pin them in the sidebar and at the top of the list
- **Create new services** from a form with live unit-file preview
- **Settings** (⚙): accent colour follows the desktop or uses a preset / custom hex colour

Privileged actions on system services are authorized by **polkit**, so your desktop's polkit agent asks for
your password when needed. New system unit files are written to `/etc/systemd/system` via `pkexec`.
User units go to `~/.config/systemd/user`.

Favorites and settings are stored in `~/.config/Daemonic/` (`favorites.json`, `settings.json`).
Application logs are written to `~/.local/share/Daemonic/logs/` (the newest 30 files are kept).

## Project layout

| Project | Purpose |
| --- | --- |
| `src/Daemonic.Systemd` | UI-independent library: systemd D-Bus client (`SystemdManager`), journal reader, unit-file writer |
| `src/Daemonic.App` | Avalonia MVVM desktop app |
| `lib/FileLib` | Submodule: resolves OS config/data paths (sudo-aware) |
| `lib/LoggerLib` | Submodule: application log files |
| `tests/Daemonic.Systemd.Tests` | xUnit tests (incl. read-only smoke tests against the local systemd) |

## Build & run

The project uses [FileLib](https://github.com/BonitoCat/FileLib) and [LoggerLib](https://github.com/BonitoCat/LoggerLib) as git submodules, so clone recursively:

```sh
git clone --recursive https://github.com/Tobias2888/Daemonic.git
# or, in an existing clone:
git submodule update --init
dotnet run --project src/Daemonic.App
dotnet test
```

Requires systemd, `journalctl`, and a running polkit agent (standard on KDE/GNOME).
