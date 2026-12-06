# Xbox Achievement Unlocker — WinUI edition

A WinUI 3 (Fluent, Windows 11) front end for Xbox Achievement Unlocker: unlock
Microsoft/Xbox achievements, spoof play time, and browse your library, from a
modern Windows app.

> This is a personal fork. It is **not** meant to be merged back upstream — it's a
> parallel project with its own WinUI interface. All the hard parts (the Xbox
> token extraction, REST client, presence spoofer, events engine) are the original
> authors' work; see [Credit & original work](#credit--original-work).

## Credit & original work

Xbox Achievement Unlocker was created and is maintained by **Draff / ItsLogic** and
the contributors of the **Fumo-Unlockers** community. This fork would not exist
without their work, and it reuses their core unchanged.

- Original project: <https://github.com/ItsLogic/Xbox-Achievement-Unlocker>
- Current upstream: <https://github.com/Fumo-Unlockers/Xbox-Achievement-Unlocker>
- Author: [ItsLogic](https://github.com/ItsLogic) (Draff)
- Community & guides: [Discord](https://discord.gg/fCqM7287jG)

All of the achievement-unlocking logic, the Xbox networking, the token scanner, the
presence spoofer and the events data in this repo come from that project. The WinUI
app is only a new user interface on top of it. Please support and star the original.

## What this fork adds

The original app ships a WPF interface (the [`XAU/`](./XAU) folder, kept here
unchanged so upstream fixes still merge cleanly). This fork adds a second, separate
front end in [`XAU.WinUI/`](./XAU.WinUI) — a WinUI 3 app — plus packaging to
install it.

New in the WinUI edition:

- A WinUI 3 Fluent shell (Mica, left navigation) instead of the WPF window.
- Games library grid, Achievements, Spoofer, Stats, Info and Debug pages.
- Sort achievements by rarity (rarest / most common first).
- Full-catalog title search (pick a game you've never played).
- Auto-spoofer and background events-token / data maintenance on startup.
- Optional Microsoft-account (OAuth) sign-in, off by default.
- A per-user installer and a self-contained zip (see [Packaging](#packaging)).

## How it works

Xbox Achievement Unlocker reads the user's **XAuth token** from a running Xbox app
process (via memory scanning, the same approach as `memory.dll`), or optionally
through a Microsoft-account OAuth login. That token is used to call Xbox REST APIs:
to list a profile's games and achievements, to report achievements as unlocked
(for "title-managed" games), to send game **events** that unlock event-based
achievements, and to spoof presence / play time in a title.

The core that does all of this is shared between the two front ends:

- **`XAU/`** — the original WPF app and the shared core: models, the Xbox REST
  client, the token scanner, the presence spoofer, the memory reader and the
  XboxAuthNet auth library. These files are **unchanged** from upstream.
- **`XAU.WinUI/`** — this fork's WinUI 3 app. It does **not** copy the core: it
  compiles the same files from `XAU/` as linked sources, so an upstream update to
  the core flows in with an ordinary merge. The few places the core reaches into
  the WPF app are covered by small compatibility shims. See
  [`XAU.WinUI/README.md`](./XAU.WinUI/README.md) for the full breakdown.

Both apps share the same `settings.json` (in `Documents\XAU`) and the same Events
data, so you can run either one.

## Requirements

- Windows 10 / 11 (x64)
- [.NET 9 (Windows)](https://dotnet.microsoft.com/en-us/download/dotnet/9.0)
- [The Xbox app](https://apps.microsoft.com/store/detail/xbox/9MV0B5HZVK9Z), signed in
- Some features (the events-token capture) need administrator rights

## Build & run (WinUI)

Windows only — WinUI's XAML compiler doesn't run elsewhere.

```powershell
dotnet build XAU.WinUI -c Debug
.\XAU.WinUI\bin\Debug\net9.0-windows10.0.19041.0\win-x64\XAU.WinUI.exe
```

The original WPF app still builds from the solution:

```powershell
dotnet build XAU.sln
```

## Packaging

The WinUI app is unpackaged and self-contained, so distributing it is a matter of
laying the publish folder down and making a shortcut. One script does it all:

```powershell
# Writes dist\XAU.WinUI-<ver>-win-x64.zip and (with Inno Setup installed)
# a per-user installer dist\XAU.WinUI-Setup-<ver>.exe
XAU.WinUI\Packaging\build-installer.ps1
```

The installer needs no administrator rights, adds a Start Menu shortcut and a clean
uninstaller. See [`XAU.WinUI/README.md`](./XAU.WinUI/README.md#packaging-an-installer)
for details.

## Events guide

See [Doc/Events.md](./Doc/Events.md) for how event-based achievements work.

## License

Unchanged from upstream. The UI of the original program was built on top of the
WPF-UI Fluent template
([this commit](https://github.com/lepoco/wpfui/tree/c8cd75f6f82414a52a94d2a55fe2a21dd5db83d7),
MIT licensed). Modifications and additions are GNU GPL licensed; copies of the
licenses are in [LICENSE](LICENSE) and [LICENSE.MIT](LICENSE.MIT). The tool uses the XboxAuthNet
library, which is MIT licensed. This WinUI fork is distributed under the same terms.
