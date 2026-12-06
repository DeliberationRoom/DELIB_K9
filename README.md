# DELIB_K9

A LSPDFR/RAGE Plugin Hook mod for a controllable K9 partner.

## v0.1 features

- Equip one German Shepherd bite partner or Labrador drug partner per shift
- Equip, follow, stay, remove, and release through the End-key menu
- Target a ped with the crosshair and Enter
- Target a vehicle with the crosshair and Enter for drug search
- Bite suspects are kept under K9 control until LSPDFR or Policing Redefined reports a cuff/arrest
- Drug indications support sit, bark, or notification-only behavior
- Custom hotkeys can be assigned inside the Keybind Settings menu
- Partner is removed when going off duty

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
