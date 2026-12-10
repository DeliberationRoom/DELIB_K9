# DELIB_K9

A LSPDFR/RAGE Plugin Hook mod for a controllable K9 partner.

## v0.1 features

- Equip one German Shepherd bite partner or Labrador drug partner per shift
- Equip, follow, stay, remove, and release through the End-key menu
- Sniff: look at a person or vehicle (no weapon aim) and press Enter, or sniff the nearest valid target. World-menu K9 Sniff (Left Alt) still works, drug K9 only (hidden for the bite dog). Cops and police vehicles are skipped.
- Send (bite K9): hold T (INI `[Send] SendPickKey`) for a slow-motion picker, click a boxed person (red = suspect). The dog sprints, plays a leap (	akedown_from_front) and holds the suspect in a plain prone pose (no combat, no injury) — the suspect is also invincible for the Send (the suspect is invincible for the Send, `[Send] KillProtection=true`); walk up within 15 m and it is handed to Policing Redefined as arrested. Recall (End menu, self menu, `DELIB_K9_Recall`, optional `RecallKey`) stops it. A new Send clears leftover follow/hold tasks and will not keep resetting the sprint if the suspect is running. Ped handles are not read on the render thread (that AccessViolation would shut LSPDFR down).
- Bite (older): aim at a ped with the crosshair and press Enter (pursuits only; sniff never uses free-aim)
- Bite suspects are kept under K9 control until LSPDFR or Policing Redefined reports a cuff/arrest
- Drug indications support sit, bark, or notification-only behavior
- Custom hotkeys can be assigned inside the Keybind Settings menu
- Partner is removed when going off duty
- Map blip is a small friendly blue dog icon named K9 (not a red enemy blip)

## v0.2 — F18 tablet

Screen overlay only (no prop, hands or animation), navy/gold. **F18** opens/closes (`[Tablet] TabletKey` in DELIB_K9.ini, letters/numbers/F13–F24 only; console `DELIB_K9_Tablet`). Arrows navigate, Enter selects, Backspace/Esc goes back. Phone / pause controls are blocked while it is open. Works without Policing Redefined (Settings), K9 controls still need it.

- **Home**: K9 Unit and Settings tiles, plus tiles other mods register; K9 card (name, level, XP, five 0–100 stats).
- **K9 Unit**: create your career dog once — name, breed (German Shepherd, Belgian Malinois*, Labrador, Golden Retriever, Rottweiler, Husky), specialty Bite or Sniff — all **locked** after creation. Dog controls (deploy, follow, stay, load/exit vehicle, sniff or Send, recall, stand down), Give Treat (+5 XP, +3 bond, 90 s cooldown, dog within 15 m), Service Record (sniffs, finds, bitten/held, apprehensions, tracks, shifts, deployments, treats, time deployed).
  - XP: find 100, takedown 150, apprehension +50, track 120 (Track itself is still a stub). Levels 1–20 with a level-up notification.
  - Bite levels raise **move/run speed only** (1.00 → 1.15 move rate). Bite/hold strength never changes.
  - Sniff levels: sniff time 100% → 60%, detection of narcotics that are really there 75% → 100%. **No false positives** for the career dog (FalseAlertPercent only applies to the old non-career dogs), no range change. No wear, fatigue or injury.
  - Saved to `plugins\LSPDFR\DELIB_K9\K9Career.json`.
  - *GTA has no Malinois model; it uses the shepherd model.
- **Settings**: Weather (Clear, Extra Sunny, Clouds, Overcast, Rain, Thunder, Fog, Smog, Snow, Xmas, Clearing; 15 s smooth change, persists), Time (hour/minute, Morning/Noon/Evening/Night presets), Freeze Time, Day Length (06:00–21:00) and Night Length (21:00–06:00) separately: 12 min … real-time, Default = GTA's. Custom lengths pause GTA's clock and advance it at our own ms-per-game-minute (day or night rate by hour); with both on Default and freeze off GTA's clock is untouched. Saved to `plugins\LSPDFR\DELIB_K9\Settings.json` (weather is not re-applied on load).
- End menu and notifications restyled to match (K9 UNIT header notifications).

### Tablet API (other DELIB mods, by reflection)

`DELIB_K9.TabletApi` — static, BCL types only, never throws:

| Method | |
|---|---|
| `int GetApiVersion()` | 1 |
| `bool RegisterApp(string id, string title, string icon, Func<List<Dictionary<string,string>>> getRows, Action<string> onAction)` | home tile + app screen; rows: `text`, `detail`, `action`, `style` (header/muted/good/bad/gold); icons: paw, gear, camera, shield, radar, computer, else letter |
| `bool RegisterSettingToggle(string id, string label, Func<bool> get, Action<bool> set)` | ON/OFF row under Settings → Other mods |
| `bool Unregister(string id)`, `bool IsRegistered(string id)`, `string[] GetRegisteredIds()` | |
| `bool IsOpen()`, `bool Open(string appId)`, `void Close()` | |

Callbacks run on the tablet GameFiber (never the render thread); one that throws 3× in a row is disabled. DELIB_Bodycam is wired in by DELIB_K9 itself (reflection on `DELIB_Bodycam.Api`): a **Bodycam** log app and a **Real Recording** toggle appear only when it is loaded.

### Tests

`dotnet run --project tests/CoreTests` — leveling, detection/no-false-positive, clock math, JSON, registry.

## Requirements

- RAGE Plugin Hook
- LSPDFR
- .NET Framework 4.8 runtime

## RPH console commands

- `DELIB_K9_Equip` - spawns and equips the K9 partner beside the player
- `DELIB_K9_Remove` - removes the K9 partner
- `DELIB_K9_Status` - reports whether the partner is equipped

## Build

```powershell
dotnet build -c Release
```

The build stages the DLL at:

```text
Install\plugins\LSPDFR\DELIB_K9.dll
```
