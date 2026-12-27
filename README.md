# KeycardPouch — English Edition (SPT 5.0)

A key-storage equipment slot for Single Player Tushonka 5.0. The pouch sits between the backpack and secure container and offers 18 map pages, each with a 5x6 (30-cell) grid. Keys fit only their own map's page; Other and Other 2-5 accept any key. The mod also includes right-click **Auto-Fill Keys** and a server-side guard that keeps the pouch and its contents through death.

This repository contains the English edition source and a ready-to-install release package.

## Download / install

Download `dist/KeycardPouch-5.0-English.zip` and extract it into your SPT 5.0 root folder. It contains:

- Client: `BepInEx/plugins/KeycardPouch/KeycardPouch.Client.dll` + `keycard-pouch.png`
- Server: `SPT_Runtime/user/mods/KeycardPouch/KeycardPouch.Server.dll`

Restart the SPT server and game after installing. Do not install it over the Chinese KeycardPouch edition at the same time — they share the same plugin GUID and item template IDs.

## English edition

- Client: English item slot/selector labels (Factory, Customs, Ground Zero, ... Other) and **Auto-Fill Keys** menu/notifications.
- Server: English item name (`Keycard Pouch`), description, locale strings and server logs.
- Client 1.4.2 and server 1.4.2 (includes the death-retention guard).

Save compatibility: the English server intentionally keeps the original Chinese internal grid names (`LegacyGridTitles` in `source/KeycardPouch-EN/Server/Mod.cs`). EFT stores loose grid items' slotId using the grid Name; changing those names makes SPT move existing keys out of the pouch to the stash. Only the visible UI labels are translated.

## Features

- Dedicated `keycardpouch` equipment slot between Backpack and Secure Container
- 18 selectable map pages, 30 cells per page
- Automatic key classification by SPT's key handbook with fallback name matching
- Right-click **Auto-Fill Keys** on the pouch: recursively scans stash containers (key tools, cases, backpacks, etc.) and carried containers (pockets, backpack, secure container), then moves one copy of each key into its map page
- Pouch cannot be insured; legacy insured/returned pouches are cleaned from mail/insurance
- Death-retention guard (server 1.4.2): snapshots the pouch subtree and restores missing pouch items after PMC death settlement

## Changes in 1.4.2

- **Auto-Fill Keys** now recursively scans all stash containers (key tools, cases, backpacks, etc.) instead of only top-level stash items.
- It now also scans the character's carried containers (pockets, backpack, secure container and other equipped gear).
- Still moves at most one copy of each key template, skips keys already in the pouch, and respects map-page filters and capacity.
- Added `KeycardPouch auto-fill: scanned stash=..., equipment=..., candidates=...` to the BepInEx log.
- Client and server versions are both 1.4.2 for Forge verification.

## Build

Requirements: .NET 10 SDK, SPT 5.0 server/client libraries and the NuGet packages referenced by the csproj files.

The server csproj looks for SPT server libraries under the `SPTRuntimeDir` MSBuild property (default `C:\SPT\SPT_Runtime`). Override it for your installation, for example:

```powershell
dotnet build source/KeycardPouch-EN/Server/KeycardPouch.Server.csproj -c Release -p:SPTRuntimeDir="D:\SPT\SPT_Runtime"
dotnet build source/KeycardPouch-EN/Client/KeycardPouch.Client.csproj -c Release
```

## Notes

- Target: SPT 5.0.x. Client plugin version 1.4.2; server module version 1.4.2.
