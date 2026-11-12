# Railroader Mod Settings 0.4.0 — Pass 02

## What's implemented

This patch extends the already-working Pass 01 `modsettings` Relay bridge. It discovers `ModSettings.json` in each enabled asset pack and registers it in the **existing** SettingsRegistry, UI, and persistence. No companion DLL is necessary for the Relay mod.

Manifest schema version 1 supports:

- `bool`, `int`, `float`, `string`, `color` (a hex string using the in-game color picker)
- `key`, `label`, `default`, optional `section`, `tooltip`, `order`, `hostOnly`, `requiresReload`, `min`, `max`, `step`, `precision` (numeric options where applicable)

The framework stores choices in `Documents/Railroader/ModSettings/<author>/<mod>.json`. Unknown saved keys survive a settings edit, making a temporary schema removal reversible. Malformed manifest JSON is logged and skipped. Missing saved fields use defaults. Invalid saved values are logged and replaced by their defaults in memory.

## Installation

1. Apply `RailroaderModSettings_v0.4.0_Pass02_RelayManifest.patch` to your source **after Pass 01** (already verified by the earlier smoke test). Build/deploy the framework.
2. For the smoke pack, copy `RelaySettingsSmoke` into `Documents/Railroader/ModDev/RelaySettingsSmoke` (or Mods), enable it in Manage Mods, and load a save.
3. Expand **Relay Settings Smoke Test** in Manage Mods or Ctrl+F10. Check toggles, numeric controls, text, and color. The smoke pack does not change the map.
4. Disable `Enable Branch Line`, reload the save, and look for `Mod Settings Relay branch: OFF` in the Relay log. Re-enable it, reload, and see `ON`.
5. Confirm saved JSON exists at `Documents/Railroader/ModSettings/sgtmoloch/relay-settings-smoke.json` and preserves choices across full game restarts.

`Info.json`'s smoke test dependency uses the framework identifier without a version restriction to avoid blocking a local development build with an older version string. **For a public Relay mod release, require `sgtmoloch/mod-settings >=0.4.0` with no space after `>=`.**

## For Kater

`KaterTemplate` contains a `ModSettings.json` and a conditional `Data.rl` example. It is **not a standalone map pack**. The `Modules/*.json` files must be actual map merge patches from Kater's project; don't install the template as a separate mod. The extension only controls which patches the game applies; it does not generate map geometry itself.

## Scope and limitations

- Single-player development testing first. Settings aren't synchronized between multiplayer peers: map-changing settings can create mismatched track graphs. Host-only visibility is not synchronization.
- Disabling track or industries on an existing save can leave saved entities referencing missing geometry. Test on a new save or backup.
- `requiresReload` is a UI indicator; it does not automatically reload the world.
- A declarative manifest is read when the framework loads, not watched live for file edits.
- You still need to enable native DLL mods and install the framework, but the Relay-only map author doesn't distribute a DLL.
- The patch has been checked for application against the reconstructed latest v0.3.0 + tested Pass 01 source, but has **not** been compiled with the game's DLLs or tested in-game.
