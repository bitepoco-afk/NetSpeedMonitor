# Net Speed Monitor

A lightweight, neon-styled network speed widget for Windows.
It shows your live download and upload speed in a small floating glowing bar.

## Screenshots

| Orange | White | Red |
|--------|-------|-----|
| ![Orange](screenshots/orange-full.png) | ![White](screenshots/white-full.png) | ![Red](screenshots/red-full.png) |

Compact mode (bar only):

![Compact](screenshots/compact.png)

## Features

- Live download / upload speed (KB/s and MB/s)
- Animated wave graph based on your real traffic history
- Three glowing themes: Orange, White and Red
- Full mode (with wave) and Compact mode (bar only)
- Wi-Fi / Ethernet / offline icon that updates automatically
- Resizable: right-click menu, or Ctrl + mouse wheel over the widget
- Adjustable animation quality (Off / 15 / 30 / 60 FPS) to keep CPU usage low
- Remembers theme, size, mode and position
- Optional "Start with Windows"

## Download

Download the latest `NetSpeedMonitor.zip` from the **Releases** page, extract it and run `NetSpeedMonitor.exe`.
No installation is needed. The runtime is included, so it works on Windows 10 and 11 (64-bit).

**Windows SmartScreen:** the file is not digitally signed, so Windows may show "Windows protected your PC".
Click **More info**, then **Run anyway**. The source code is open, so you can also build it yourself (see below).

## Usage

- Drag with the left mouse button to move the widget.
- Right-click for Mode, Theme, Size, Animation, Start with Windows and Exit.
- Ctrl + mouse wheel over the widget changes its size.

Settings are stored in `%AppData%\NetSpeedMonitor\settings.json`.

## Build from source

Requirements: Windows 10/11 and the .NET 10 SDK.

```
dotnet build
dotnet run
```

Single-file release build:

```
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true
```

The output is in `bin\Release\net10.0-windows\win-x64\publish\`.

## Known limitations

- Only IPv4 traffic is counted for now.
- Speeds are shown in bytes per second (KB/s, MB/s), not bits (Mbps). 8 megabits = 1 megabyte.
- The value comes from the network adapters' counters, so it includes protocol overhead and may be slightly higher than the speed shown by your browser or download manager.
- The widget floats above windows. It is not embedded in the taskbar, because Windows 11 does not support that.

## License

MIT, see the [LICENSE](LICENSE.txt) file.