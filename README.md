# Orchard

A small Windows tray app for the **Apple Magic Mouse and Magic Keyboard**. It makes them feel at home on a PC.

> Not made by or affiliated with Apple. Magic Mouse and Magic Keyboard are trademarks of Apple Inc.

## What it does

**Magic Mouse**
- Its own pointer speed and "enhance pointer precision", separate from your other mice (it switches as soon as one moves)
- Scroll speed and reverse scrolling
- Click shortcuts: hold any keys and click to get a middle click, Back, Forward, a double click or any key combo (Ctrl + click = middle click to start)
- Swap left and right click, for left hands

**Magic Keyboard**
- Remap keys by drag and drop, for example swap option and command to get the PC order Ctrl, Win, Alt
- Ctrl + Alt + K turns key changes on or off from anywhere
- Battery level, with a low battery warning
- Key test page that shows every key Windows receives, plus a small typing test

Your other keyboard and mice are left alone.

## Requirements

- Windows 10 or 11, 64-bit
- [.NET 8 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/8.0)
- **Scrolling on the Magic Mouse:** Windows has no scroll driver for it, and Orchard can't add one. On a Mac running Windows, Apple's Boot Camp drivers include it. On other PCs, a paid app like Magic Utilities provides one. Everything else in Orchard (pointer speed, click shortcuts, the left/right swap and all keyboard features) works without it.

> **A word of caution about mouse drivers.** A driver runs with full control of your PC, so only get one from its real maker. Many "Magic Mouse driver" downloads on other sites are repackaged, and some contain malware. If you use an AI assistant or a script from the internet to install a driver, read what it does before you run it: driver scripts run as administrator and a mistake can leave your mouse not working.
- fn and the eject key can't be remapped: they send nothing Windows can see.

## Install

1. Download the latest release, unzip it anywhere, and run `Orchard.exe`.
2. Windows may show "Windows protected your PC" because the app isn't code-signed. Click **More info**, then **Run anyway**.
3. The app lives in the tray. Click the tray icon for quick switches, or open the window for everything else. Settings → Start with Windows keeps it running.

## Build from source

```
cd app
dotnet build -c Release -o out
out\Orchard.exe --selftest
```

## Privacy

The app reads input from your mouse and keyboard **on your own PC only**, to change keys, pointer speed and scrolling. It does not record what you type, has no accounts, and never connects to the internet. Settings are kept in `%APPDATA%\Orchard\settings.json`. A small `log.txt` next to them notes which device is in use and errors; it never contains keys you press.

## Support

The app is free. If it helps you, the ☕ button in the app lets you buy me a coffee.

Found a bug or have an idea? Use **Settings → Help make it better** in the app, or [open an issue](../../issues/new/choose).

## License

[MIT](LICENSE). No warranty: use it at your own risk.
