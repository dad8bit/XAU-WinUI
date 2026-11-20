# XAU.WinUI

A WinUI 3 front end for XAU, built alongside the WPF app (`..\XAU`). It's a work in progress.

## Build and run (Windows)

You need the .NET 9 SDK. Visual Studio isn't required.

```powershell
dotnet build XAU.WinUI -c Debug
.\XAU.WinUI\bin\x64\Debug\net9.0-windows10.0.19041.0\win-x64\XAU.WinUI.exe
```

To get a self-contained folder you can copy anywhere, publish a Release build:

```powershell
dotnet publish XAU.WinUI -c Release
```

## How it's put together

- **The core is shared, not copied.** The models, Xbox REST client, token scanner, presence spoofer, memory reader and XboxAuthNet are compiled straight from `..\XAU` as linked files. Those files are unchanged, so upstream merges still apply cleanly.
- **`Compat/LegacyShims.cs`** covers the few places where that core reaches into the WPF app: `HomeViewModel.XAUTH/Settings/EventsLog` and the WinForms `PlatformManager`.
- **`Services/Session.cs`** handles sign-in. It reads the token from the running Xbox app's memory, the same way the CLI and the WPF memory-scan login do.
- **`ViewModels/SpooferViewModel.cs`** is a port of the WPF spoofer loop. Heartbeats go out every 5 minutes. On a 401 it re-signs in once; on a 403, or after 3 failures in a row, it stops.
- **`settings.json`** (`Documents\XAU`) is shared with the WPF app. Saving only rewrites the keys this build changed and keeps everything else. The OAuth flag is never written.

## Ported so far

- [x] Window shell (Mica, navigation)
- [x] Home: sign in from the Xbox app
- [x] Spoofer: game search from your title history, title ID entry, start/stop, game card
- [x] Achievements: load a game, search and filter, unlock one, unlock all (only when "Unlock all" is switched on in Settings, as in WPF), and "Spoof this game". Xbox 360 titles are read-only.
- [x] Settings: Unlock all, fake signature, Force English, privacy mode, diagnostics log
- [ ] Microsoft-account (OAuth) sign-in, which needs a WinUI WebView2 `IWebUI`
- [ ] Event-based achievements (events token and Events data)
- [ ] Games, Stats, Info, Debug pages
- [ ] Auto-spoofer, HTTP server, title-search database, events
