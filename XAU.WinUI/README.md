# XAU.WinUI

A WinUI 3 front end for XAU, built alongside the WPF app (`..\XAU`). It's a work in progress.

## Build and run (Windows)

You need the .NET 9 SDK. Visual Studio isn't required.

```powershell
dotnet build XAU.WinUI -c Debug
.\XAU.WinUI\bin\Debug\net9.0-windows10.0.19041.0\win-x64\XAU.WinUI.exe
```

Tests for the UI-free logic (they link those files, since xunit can't reference the WinUI app):

```powershell
dotnet test XAU.WinUI.Tests
```

To get a self-contained folder you can copy anywhere, publish a Release build:

```powershell
dotnet publish XAU.WinUI -c Release
```

## Packaging an installer

The app is unpackaged and self-contained (no MSIX, no certificate), so distributing it
is a matter of laying that publish folder down and making a shortcut. `Packaging\build-installer.ps1`
does the whole thing:

```powershell
# Publishes Release, then writes dist\XAU.WinUI-<ver>-win-x64.zip
# and (if Inno Setup is installed) dist\XAU.WinUI-Setup-<ver>.exe
XAU.WinUI\Packaging\build-installer.ps1
```

- The version comes from `<Version>` in `XAU.WinUI.csproj`.
- The **zip** is the publish folder as-is: unzip and run `XAU.WinUI.exe`.
- The **installer** (`Packaging\XAU.WinUI.iss`) is a per-user install - no admin needed,
  a Start Menu shortcut, an optional desktop icon, and a clean uninstaller. The app still
  runs `asInvoker` and only asks for elevation at runtime when it needs it (events-token
  capture).
- Inno Setup supplies the `ISCC.exe` compiler: `winget install JRSoftware.InnoSetup`
  (or `choco install innosetup -y`). Without it the script still produces the zip.
- Everything lands in the repo-root `dist\` folder, which is gitignored.

There's also a **manual** GitHub Actions workflow (`Build WinUI Installer`,
`workflow_dispatch` only) that runs the same script on a Windows runner and uploads the
installer + zip as artifacts. It never runs on push and never creates a release, so it
can't ship to users on its own; the real-user release pipeline is the WPF app's
`Build-Release.yml`, which this doesn't touch.

## How it's put together

- **The core is shared, not copied.** The models, Xbox REST client, token scanner, presence spoofer, memory reader and XboxAuthNet are compiled straight from `..\XAU` as linked files. Those files are unchanged, so upstream merges still apply cleanly.
- **`Compat/LegacyShims.cs`** covers the few places where that core reaches into the WPF app: `HomeViewModel.XAUTH/Settings/EventsLog` and the WinForms `PlatformManager`.
- **`Services/Session.cs`** handles sign-in. It reads the token from the running Xbox app's memory, the same way the CLI and the WPF memory-scan login do.
- **`ViewModels/SpooferViewModel.cs`** is a port of the WPF spoofer loop. Heartbeats go out every 5 minutes. On a 401 it re-signs in once; on a 403, or after 3 failures in a row, it stops.
- **`settings.json`** (`Documents\XAU`) is shared with the WPF app. Saving only rewrites the keys this build changed and keeps everything else.
- **Event-based achievements** use three files:
  - `Services/EventsTokenService.cs` holds the events token. It reuses the token the WPF app caches in `settings.json` (`CachedEventsToken` / `EventsTokenObtainedAt` / `EventsUserHash`), with the same 23-hour expiry and same-account check. Refreshing runs the WPF flow: launch Solitaire, capture an ETW network trace, extract the ticket. That needs administrator rights, so Settings offers "Restart as administrator".
  - `Services/EventsUnlocker.cs` reads `Documents\XAU\Events` (`Data.json` plus one `{titleId}.json` template per game), sends the unlock event, and downloads or updates the Events data, keeping the old files in `Events\Backup`.
  - `Services/EventsLogic.cs` holds the pure rules (Replace / RangeInt / RangeFloat / LDAP timestamp, then REPLACETIME / REPLACESEQ / REPLACEXUID, plus the token policy). It's covered by `XAU.WinUI.Tests`.

  Differences from WPF:
  - Numbers and times are written with the invariant culture. WPF used the Windows locale, which produces invalid JSON on comma-decimal systems.
  - Achievements whose rules XAU doesn't know (such as `Loop`), or whose filled-in template isn't valid JSON, are shown as not unlockable, with the reason. WPF only failed when you clicked them.
  - The shared REST client doesn't report whether Xbox accepted an event (it only logs the status to `events_debug.log`), so the app says "sent", not "unlocked".

## Ported so far

- [x] Window shell (Mica, navigation)
- [x] Home: sign in from the Xbox app
- [x] Spoofer: game search from your title history, title ID entry, start/stop, game card
- [x] Achievements: load a game, search, filter, and sort by rarity (rarest or most common first), unlock one, unlock all (only when "Unlock all" is switched on in Settings, as in WPF), and "Spoof this game". Xbox 360 titles are read-only.
- [x] Settings: Unlock all, fake signature, Force English, privacy mode, diagnostics log
- [x] Events token: cached token from settings.json, status, created/expires, manual refresh (needs admin), "Restart as administrator"
- [x] Event-based achievements: unlock one at a time using the Events data; partial and unsupported titles are flagged; missing Events data can be downloaded
- [x] Games: grid of your played titles with search and a platform/incomplete filter, click a game to open it in Achievements (shares the one title-list fetch with the game pickers)
- [x] Stats: profile header (gamerpic, gamerscore, tier, followers) plus library totals and a platform breakdown computed from the shared title history. WPF never implemented its Stats page (blank grid), so this is new.
- [x] Auto-spoofer: with the Settings toggle on, opening a game on the Achievements page starts a background spoof of it and re-targets as you open other games; a manual spoof always keeps priority. Status shows as "Auto-spoofing …" on the Spoofer page.
- [x] Title-search database: the game pickers also search the full Xbox catalog (Documents\XAU\TitleSearch\xbox_games.db, downloaded/updated from GitHub by SHA), so you can pick titles you've never played, tagged "catalog".
- [x] Info page: version, credits, Discord/GitHub links, about text.
- [x] Debug page: live session/token/Events/catalog diagnostics and on-disk paths (token shown only by length), plus Run Events self-test (the WPF "Test All Events Replacements"), Update Events data, Update games catalog, Open log folder.
- [x] Automatic events-token refresh (WPF's "auto grab"): a Settings toggle (off by default); when on, elevated and signed in, a background timer re-captures the events token when it's missing or expired, at most every 10 minutes.
- [x] Startup maintenance: on launch, silently checks for newer Events data and the games catalog in the background (same checks the WPF app runs).
- [x] Microsoft-account (OAuth) sign-in: off by default, enabled by a Settings toggle. When on, the Home page offers "Sign in with Microsoft account" via a WinUI WebView2 login window (`Compat/WinUiWebUI.cs`, an `IWebUI` returned by the `PlatformManager` shim), then the device-token + SISU exchange yields the same XBL3.0 token the memory scan does. Sets the shared `OAuthLogin` flag so the spoofer uses its hybrid presence path (OAuth tokens get 403s on heartbeats, so it falls back to an Xbox-app token). The interactive login itself can't be automated, so it's verified only up to the Microsoft sign-in page loading.

Intentionally not ported: HTTP server / local API.
