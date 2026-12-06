# DELIB_K9

A new LSPDFR/RAGE Plugin Hook mod for a controllable K9 partner.

This is the initial project scaffold. Partner equipment and behavior will be expanded in later updates.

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
