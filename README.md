# KeycardPouch — English Edition (SPT 5.0)

Version **1.5.0** — client **1.5.0** / server **1.5.0**

## Contents

- `BepInEx/plugins/KeycardPouch/KeycardPouch.Client.dll` — English client 1.5.0
- `BepInEx/plugins/KeycardPouch/keycard-pouch.png`
- `SPT_Runtime/user/mods/KeycardPouch/KeycardPouch.Server.dll` — English server 1.5.0 (includes death-retention fixes)

## Changes in 1.5.0

- The key pouch slot is now shown **after the secure container** instead of between the backpack and the secure container.
- **Auto-Fill Keys** now works both in the hideout/stash and **inside a raid**.
  - In the hideout it scans the stash containers and carried equipment.
  - In a raid it scans carried equipment only (pockets, backpack, secure container, etc.).
  - It never accesses the stash from a raid.
- Auto-Fill never moves a second key of a template that is already in the pouch, so the pouch cannot get duplicate keys through auto-fill.
- Automatic pickup on item acquisition was removed; filling is user-triggered via the **Auto-Fill Keys** button.
- Death retention now snapshots the client post-raid pouch before settlement and marks all pouch-tree items as kept during SPT's death cleanup. Pre-raid snapshot restoration remains as a fallback.
- Client and server versions are both 1.5.0.

## Install

Extract the archive into the SPT 5.0 root folder, replacing an older KeycardPouch installation, then restart the server and game.

Both editions share the same plugin GUID and item template IDs. Do not install the Chinese and English editions at the same time.

## Save compatibility

The server intentionally keeps the original Chinese internal grid names (`LegacyGridTitles` in `source/KeycardPouch-EN/Server/Mod.cs`). EFT stores a grid item's slot ID using the grid Name, so changing these internal names makes SPT move existing keys out of the pouch. Only the visible UI labels are translated.

## License

MIT License. Anyone is welcome to continue modifying, forking, translating, or redistributing this mod — no permission is required.

## Build

Requirements: .NET 10 SDK, SPT 5.0 server/client libraries and the NuGet packages referenced by the csproj files.

The server csproj looks for SPT server libraries under the `SPTRuntimeDir` MSBuild property (default `C:\SPT\SPT_Runtime`). Override it for your installation, for example:

```powershell
dotnet build source/KeycardPouch-EN/Server/KeycardPouch.Server.csproj -c Release -p:SPTRuntimeDir="D:\SPT\SPT_Runtime"
dotnet build source/KeycardPouch-EN/Client/KeycardPouch.Client.csproj -c Release
```
