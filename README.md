# KeycardPouch 1.6.0 — Lossless Recovery Update

Version **1.6.0** — client **1.6.0** / server **1.6.0**
Download: `dist/KeycardPouch-1.6.0.zip`

KeycardPouch brings the Delta Force-style key pouch to SPT 5.0. The pouch sits after the secure container and has 18 map pages with 30 cells each. Auto-Fill Keys fills it from stash containers and carried equipment in the hideout, or from carried equipment only inside a raid.

## Who should update

**1.6.0 is recommended for all users of 1.5.2 and earlier**, especially anyone who uses Skills Extended or has experienced keys disappearing after death. This is a full release: update both the client and server files.

## Player feedback and the Skills Extended compatibility report

**Players have reported a compatibility problem when Keycard Pouch and Skills Extended are installed together: after death settlement, keys previously stored in the pouch could disappear.**

This is a cross-mod compatibility report from players. It does not by itself establish that the root cause is inside Skills Extended, and KeycardPouch 1.6.0 does not modify any Skills Extended files. The 1.5.2-type deletion path inside KeycardPouch made this situation destructive: a settlement-time replacement pouch could be kept, while the original pouch and all keys under it were deleted. 1.6.0 removes that deletion path, reconciles the surviving pouch trees instead, and keeps the existing death-restoration fallback. If the problem continues while both mods are installed, please include the exact Keycard Pouch and Skills Extended versions and the server log in a bug report.

## Changes in 1.6.0

- **No periodic inventory mutation:** `OnUpdateAsync` no longer calls `EnsureAll()` every update tick. Startup and profile loading still create or repair the fixed-slot pouch normally.
- **Lossless duplicate reconciliation:** when more than one pouch exists, the pouch with the most contents is kept; ties prefer the pouch already seated in the `keycardpouch` slot. Contents from other pouches are adopted into it.
- **Collision-safe placement:** an item keeps its original cell when available; otherwise it is moved to a free cell on the same 5×6 page. Duplicate shells are removed only after every child item has a valid destination.
- **No forced deletion on overflow:** if the combined contents cannot fit, or the item tree is ambiguous, the server leaves everything untouched and logs the reason.
- **Immediate settlement reconciliation:** the merged `DeathGuard.Postfix` runs the same reconciliation after death restoration and before the profile can be saved again.
- **Existing safeguards retained:** the bilingual client/server, 18 pages, auto-fill, anti-insurance handling, fixed-slot enforcement, death retention, raid journal, and silent key restoration remain in place.

## 中文发布说明

### 谁需要更新

**建议所有使用 1.5.2 及更早版本的用户更新到 1.6.0**，尤其是同时使用 Skills Extended 的玩家，以及遇到过死亡后钥匙消失的玩家。本次需要同时更新客户端和服务端。

### 玩家反馈与 Skills Extended 兼容性

**玩家反馈：同时安装 Keycard Pouch 与 Skills Extended 时存在兼容性问题，死亡结算后，原本放在卡包里的钥匙可能消失。**

这是来自玩家的跨 mod 兼容性反馈，不能仅凭该反馈认定根因就在 Skills Extended；1.6.0 没有修改 Skills Extended 的任何文件。Keycard Pouch 1.5.2 自身的清理路径会让这个时间窗口变成永久丢物品：结算时生成的新空包可能被保留，旧包却连同其中全部钥匙一起被删除。1.6.0 删除了这条破坏性清理路径，改为合并仍然存在的钥匙包树，并保留原有的死亡补回保护。若两个 mod 同装后仍然异常，请在问题反馈中附上 Keycard Pouch、Skills Extended 的准确版本和服务端日志。

### 1.6.0 更新内容

- **停止周期性改动背包：** `OnUpdateAsync` 不再每个更新周期调用 `EnsureAll()`；启动和角色档案加载时仍会正常创建或修复固定槽位里的卡包。
- **无损合并重复卡包：** 出现多只卡包时，优先保留内容最多的一只；数量相同时优先保留已经坐在 `keycardpouch` 槽位中的一只，并把其它包里的物品迁入主包。
- **安全处理格子冲突：** 原坐标可用时保持不动，否则改放到同一 5×6 页面中的空格。只有所有子物品都确认有位置后，才移除多余的空包壳。
- **放不下时不强删：** 如果合并后的物品超过单页容量，或物品树存在歧义，服务端保持原样并记录原因，不删除任何一只包。
- **死亡结算后立即对账：** 合并后的 `DeathGuard.Postfix` 会在恢复旧包之后、档案再次保存之前立即执行同样的合并。
- **保留已有功能：** 中英双语客户端与服务端、18 个地图页、一键填入、防保险复制、固定槽位、死亡保留、战局钥匙记录和静默补回均保留。

## Contents / 发布包内容

- `BepInEx/plugins/KeycardPouch/KeycardPouch.Client.dll` — bilingual client **1.6.0**
- `BepInEx/plugins/KeycardPouch/keycard-pouch.png`
- `SPT_Runtime/user/mods/KeycardPouch/KeycardPouch.Server.dll` — server **1.6.0**
- `README-KeycardPouch.md` and `LICENSE`

## Install / 安装

Fully close the game and SPT server. Extract the archive into the SPT 5.0 root folder, replacing both older Keycard Pouch DLLs. Start the server and game normally. Do not keep a separate English or Chinese edition, and remove any test-only `KeycardPouchGuard` directory because its protection is built into 1.6.0.

请先完全关闭游戏和 SPT 服务端，再把压缩包解压到 SPT 5.0 根目录并覆盖旧版的两个 Keycard Pouch DLL，然后正常启动服务端与游戏。不要与单独的中文版或英文版同时安装；若装过测试用的独立 `KeycardPouchGuard`，请删除它，因为 1.6.0 已内置保护。

## Save compatibility / 存档兼容

Existing pouches, item IDs, grid IDs, and internal grid names remain compatible. The fix cannot recreate keys already removed from a current profile; affected players should recover keys from an older backup before resuming play. Do not overwrite a newer whole profile with a much older backup if preserving later progress matters.

已有卡包、物品 ID、格子 ID 和内部格子名称保持兼容。本修复不能凭空重建已经从当前档案删除的钥匙；受影响玩家应先从旧备份恢复，再继续游玩。若需要保留事故发生后的其它进度，不要直接用很旧的整份档案覆盖当前档案。

## Source and license

Source: https://github.com/hajijimimi/KeycardPouch
License: MIT License.
