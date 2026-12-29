# KeycardPouch — Bilingual Edition (SPT 5.0)

Version **1.5.2** — client **1.5.2** / server **1.5.2**

Download: [`dist/KeycardPouch-1.5.2.zip`](dist/KeycardPouch-1.5.2.zip)

## Who should update?

**This update is only for players who have actually experienced keys in the keycard pouch dropping after death.** If keys have never gone missing for you after death, **ordinary players do not need to update**; the previous 1.5.0 release remains usable.

A small number of players have reported keys being lost after death. The cause is **not confirmed**. It may be a bug caused by a conflict with some other mod, but I cannot identify which mod: I do not have those mods installed, and only a few players have mentioned this issue. This update is a safety fallback for affected players, not a confirmed fix for a specific mod conflict.

## 谁需要更新

**本次更新只针对少数确实遇到过“死亡后卡包里的钥匙丢失”的玩家。没有遇到这个问题的普通玩家无需更新**，继续使用原来的 1.5.0 即可。

死亡后钥匙丢失可能是某些 mod 冲突导致的 bug，但目前**无法确认原因**。我没有安装那些 mod，只有少数玩家反馈过这个问题。因此本次不是针对某个已确认冲突的修复，而是为受影响玩家增加的一层兜底保护。

## Changes in 1.5.2

- **In-raid key journal:** while a raid is active, the client keeps a record of the keys currently in the pouch. This covers both manually dragged keys and keys placed with Auto-Fill Keys.
- **Silent restoration after death:** at death settlement, if a recorded key's item ID is actually missing, the server rebuilds it into the pouch. If the key is still present, nothing is changed.
- **No notification:** restoration does not show a pop-up, chat message or other in-game notice.
- **In-raid only:** nothing is recorded in the hideout or outside a raid. The record is cleared after every raid settlement, including successful extracts.
- **Bilingual client and server:** the same package supports Chinese and English. Visible UI text follows the current game language while internal grid names and save data stay compatible with previous versions.

## 1.5.2 更新内容

- **战局内钥匙记录：** 战局进行中，客户端会记录卡包里当前的钥匙；手动拖入和一键填入都包括在内。
- **死亡后静默补回：** 死亡结算时，如果记录中的某把钥匙真正丢失，服务端会把它重建并放回卡包；没有丢失就不改动。
- **不弹提示：** 补回过程不会显示弹窗、聊天消息或其它游戏内提示。
- **只记录战局内：** 藏身处和战局外不记录；每次战局结算后都会清空记录，成功撤离也会清空。
- **客户端和服务端中英双语：** 同一个发布包同时支持中文和英文，可见界面跟随当前游戏语言；内部格子名称和存档格式保持兼容。

## Contents

The release archive contains:

- `BepInEx/plugins/KeycardPouch/KeycardPouch.Client.dll` — bilingual client 1.5.2
- `BepInEx/plugins/KeycardPouch/keycard-pouch.png`
- `SPT_Runtime/user/mods/KeycardPouch/KeycardPouch.Server.dll` — bilingual server 1.5.2 (includes the raid-journal safeguard)
- `README-KeycardPouch.md` and `LICENSE`

## Install

Extract the archive into the SPT 5.0 root folder, replacing an older KeycardPouch installation. Update **both** the client and server DLLs, then fully restart the server and the game.

This package replaces the separate English and Chinese editions. They share the same plugin GUID and item template IDs, so do not install multiple editions at the same time.

将压缩包解压到 SPT 5.0 根目录并覆盖旧文件。请同时更新客户端和服务端 DLL，然后完全重启服务端与游戏。不要与单独的中文版或英文版同时安装。

## Save compatibility

The mod keeps the original internal grid names (`LegacyGridTitles` in the server source). Existing pouches, keys, item IDs and grid IDs remain compatible. Only the visible UI labels are localized.

## Build

Requirements: .NET 10 SDK, SPT 5.0 server/client libraries and the NuGet packages referenced by the csproj files.

The server csproj looks for SPT server libraries under the `SPTRuntimeDir` MSBuild property (default `C:\SPT\SPT_Runtime`). Override it for your installation, for example:

```powershell
dotnet build source/KeycardPouch/Server/KeycardPouch.Server.csproj -c Release -p:SPTRuntimeDir="D:\SPT\SPT_Runtime"
dotnet build source/KeycardPouch/Client/KeycardPouch.Client.csproj -c Release
```

## License

MIT License. Anyone is welcome to continue modifying, forking, translating, or redistributing this mod without needing separate permission.
