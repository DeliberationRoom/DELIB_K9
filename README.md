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
