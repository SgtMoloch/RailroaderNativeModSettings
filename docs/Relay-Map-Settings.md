# Relay Settings and Map Reload

**Railroader Mod Settings v0.4.0 — developer and maintainer guide**

**Game target:** Railroader 0.6.2

**Manifest schema:** `1` (`ModSettings.json`)

This guide covers the Relay settings bridge, declarative settings, local and external mod dependencies, the **Apply Map Changes** operation, and camera restoration. It documents the behavior of the v0.4.0 implementation, not a proposed future API.

## 1. What this feature does

A Relay asset pack can declare settings in a **pack-root `ModSettings.json`** without writing a native DLL. Railroader Mod Settings discovers the enabled pack, creates controls in its shared settings UI, persists the player's choices, and exposes the **effective** values to that pack's Relay scripts.

Map packs can set `"mapMod": true` to opt into an in-game **Apply Map Changes** button. The button saves the current railroad and reloads the game session through Railroader's normal save-load path, so all enabled map mods get another opportunity to run their `modifyMap` logic.

The framework does **not** invent or edit map geometry. A map mod must implement its own conditional map changes, usually in `Scripts/Data.rl`.

## 2. Requirements and pack layout

- Railroader **0.6.2** and **Railroader Mod Settings v0.4.0**.
- A loaded/enabled Relay asset pack with a pack identifier in `author/mod-name` format.
- A valid `ModSettings.json` in the pack's root folder (not inside `Data/` or `Scripts/`).
- For map edits, a Relay script that reads the settings when the map is loaded.

Example pack structure:

```text
MyMapPack/
├── Info.json
├── ModSettings.json
├── Scripts/
│   └── Data.rl
└── Data/
    ├── MainMap.json
    ├── HumpYard.json
    └── OtherMapCompatibility.json
```

The pack's `Info.json` should declare Railroader Mod Settings as a **required** dependency if the script imports `modsettings`. For example, its `dependencies` section may contain:

```json
{
  "required": [
    "rr/game >=0.6.2",
    "sgtmoloch/mod-settings >=0.4.0"
  ]
}
```

This is the `dependencies` portion of `Info.json`; it is not a complete pack manifest. Version operators have **no whitespace** between `>=` and the version.

## 3. Declaring the settings

A complete example with a main map, a dependent hump yard, and a patch for somebody else's map:

```json
{
  "schemaVersion": 1,
  "mapMod": true,
  "settings": [
    {
      "key": "enable_map",
      "label": "Enable Map Expansion",
      "type": "bool",
      "default": true,
      "section": "Map Features",
      "order": 0,
      "tooltip": "Adds the main track and industries.",
      "requiresReload": true
    },
    {
      "key": "enable_humpyard",
      "label": "Enable Hump Yard",
      "type": "bool",
      "default": true,
      "section": "Map Features",
      "order": 10,
      "dependsOn": "enable_map",
      "requiresReload": true
    },
    {
      "key": "enable_other_map_compat",
      "label": "Other Map Compatibility",
      "type": "bool",
      "default": true,
      "section": "Compatibility",
      "order": 20,
      "dependsOn": {
        "setting": "enable_map",
        "mod": "otherauthor/other-map"
      },
      "requiresReload": true
    }
  ]
}
```

Replace `otherauthor/other-map` with the **actual asset-pack identifier**, not its display name. The identifiers above are illustrative.

### Manifest root fields

| Property | Required? | Meaning |
| --- | --- | --- |
| `schemaVersion` | Yes | Must be integer `1`. |
| `settings` | Yes | Array of setting objects; may be empty, but a pack with no settings does not currently receive a settings page or reload button. |
| `mapMod` | No | Boolean. Defaults to `false`. When `true`, enables the per-mod **Apply Map Changes** action in a live, eligible session. It does **not** make a pack modify the map by itself. |

### Setting object fields

| Property | Required? | Meaning |
| --- | --- | --- |
| `key` | Yes | Unique within the pack. Must start with an ASCII letter or `_`, followed by up to 79 letters/digits/`_`/`-`. |
| `label` | Yes | Nonempty visible label. |
| `type` | Yes | `bool`, `int`, `float`, `string`, or `color`. |
| `default` | Yes | Value matching the type; `color` uses a valid hex color string. |
| `section` | No | Group heading; otherwise `General`. |
| `tooltip` | No | Description shown in the settings UI. |
| `order` | No | Integer sort order; defaults to `0`. |
| `hostOnly` | No | Boolean; hides the control from non-hosts in the **in-game** window. Not a networking/synchronization mechanism. |
| `requiresReload` | No | Boolean; adds a reload indicator and tooltip. Does **not** trigger a reload automatically. |
| `min`, `max`, `step` | No | Numeric limits/slider step for `int` and `float` only. |
| `precision` | No | Numeric display precision, `-1` (automatic) through `8`. |
| `dependsOn` | No | Dependency on a local boolean setting, an enabled mod, or both (see below). Only valid on `bool` settings. |

Integer settings require whole-number range and step values. Numeric defaults must fit their declared constraints. Invalid manifests are rejected for that pack and the error is logged; unrelated packs can still register.

## 4. Dependencies (`dependsOn`)

Dependencies determine whether a boolean setting is **available** and what value Relay sees. They do **not** automatically turn off a checkbox in the saved JSON.

Three supported forms:

```json
"dependsOn": "enable_map"
```

Requires another **boolean setting in this same manifest** to be effectively enabled.

```json
"dependsOn": { "mod": "otherauthor/other-map" }
```

Requires that asset pack to be **loaded and enabled**, not just present on disk or installed but disabled.

```json
"dependsOn": {
  "setting": "enable_map",
  "mod": "otherauthor/other-map"
}
```

Requires **both** conditions. You can chain local dependencies (for example, *main map → yard → hump yard*). Missing/non-boolean local parents, self-dependencies, and cycles cause manifest validation errors. The present schema accepts **one** local parent and **one** external mod per setting, not arbitrary `AND`/`OR` arrays.

**When a dependency is not satisfied:**

1. The checkbox is shown as unchecked, grayed out, and not clickable.
2. The UI shows a `Requires ...` label identifying the blocking setting or mod.
3. `modsettings.read("child_key")` returns `false`, even if its stored preference is `true`.
4. The saved preference is preserved. When the requirement becomes available again, the previous preference is restored.

External mod dependencies are compared by pack identifier against Railroader's **loaded packs** (`AssetPackManager.OrderedPacks`), not its list of available/installed packs. Changing enabled packs normally requires the game's mod loading/reloading process; this is not an automatic hot-install system.

## 5. Reading settings from Relay

In a **pack-scoped** Relay script:

```relay
import json
import log
import modsettings

func modifyMap(map) {
    if modsettings.read("enable_map") {
        log.info("Main map enabled")
        map.merge(json.load("Data/MainMap.json"))

        if modsettings.read("enable_humpyard") {
            map.merge(json.load("Data/HumpYard.json"))
        }

        if modsettings.read("enable_other_map_compat") {
            map.merge(json.load("Data/OtherMapCompatibility.json"))
        }
    }
}
```

Supported `modsettings` functions:

| Function | Returns | Notes |
| --- | --- | --- |
| `modsettings.packId()` | String | Current pack's identifier. |
| `modsettings.has("key")` | Boolean | Whether the key is declared/registered; **not** whether it is currently enabled or unblocked. |
| `modsettings.read("key")` | Bool, number, or string | Current effective setting value. Throws an error for a nonexistent key. |

**Use `read`, not `get`**: `get` is reserved by Relay. These functions read settings for the **current pack**; they do not grant general access to another pack's settings.

The hump-yard example deliberately uses a separate map fragment. If the main `Map.json` already contains the hump yard, disabling `enable_humpyard` will **not** remove it. The author must split the content or implement equivalent conditional map changes.

## 6. Storage and lifetime

- Settings are **per user**, not per railroad save. They are persisted as JSON under `Documents/Railroader/ModSettings/<author>/<mod-name>.json` (the actual Documents path may be redirected by Windows).
- Changing a setting in the UI calls the normal settings registration logic and **writes immediately**; no separate settings-save button is required.
- Reloading a railroad does not reset the player's settings. Values are re-read by the framework as the asset pack is registered.
- New manifest keys take their declared defaults. Previously saved keys not in the current manifest are preserved when the file is saved again.
- Invalid individual saved values are logged and ignored in favor of defaults. An unreadable saved JSON document produces a load error; editing a setting may overwrite that file.
- Dependencies affect the **effective read value**, not the underlying stored preference.

`requiresReload` is **metadata**, not a deferred-commit mechanism. The stored value changes immediately, but map geometry that was already loaded does not get reconstructed until a session reload.

## 7. What the player sees

Settings appear in both the game's **Manage Mods** interface and the shared in-game Mod Settings window (default shortcut **Ctrl+F10**, configurable in framework settings).

For a manifest with `"mapMod": true`, the in-game settings page displays **Apply Map Changes** when the current session supports reloading. The action is shown on that mod's page, but it is **global in effect**: if the player changed several map mods, clicking the button on **any** opted-in map mod reloads all of them together.

The action is manual. Toggling checkboxes does **not** reload the world. It is only available while a world is loaded in an eligible **single-player host session**, with saving permitted. In other session modes the UI displays a single-player-only note rather than an active reload button.

## 8. Apply Map Changes — complete sequence

1. The player edits one or more map settings; each edit is already saved to the framework's JSON.
2. The player clicks **Apply Map Changes** on an opted-in map mod's settings page.
3. A confirmation dialog titled **Map Changes** warns that the railroad will be saved to its **primary save** and that track changes may send affected cars to **Lost & Found**.
4. If confirmed, the code yields once to let the dialog dismiss, then checks that the game is still eligible for reloading.
5. Immediately before the railroad save, the framework updates the game's player properties with the active camera selection and strategy-camera state.
6. It calls Railroader's `SaveManager.Save()`. If saving fails, it **does not reload**.
7. It captures the selected camera and relevant strategy-camera state for the next session, then reads the **post-save** railroad path and looks up the **primary save slug**.
8. It asks `StateManager.TryLoadSave(railroadPath, primarySlug)` to load that save via the game's own session-reload path.
9. During the next `CameraSelector.InitializeCameras`, a Harmony **prefix** prepares the saved camera selection and strategy-camera pose in `PlayerPropertiesManager`, **before** the game's normal `PlayerCameraPersistence.TryRestore()` runs.
10. Railroader initializes its normal camera jump and world, reruns map-loading/Relay behavior, and applies all enabled map mods' settings.

The camera fix is intentionally **initialization-time**. Earlier versions corrected the view after loading, resulting in a visible snap from behind the player to the saved strategy-camera location. The working Pass 09 behavior avoids that late correction. Its transient camera state is consumed once, cleared on error, and expires after five minutes if not used.

### Save and safety implications

**Important:** `SaveManager.Save()` updates the railroad's **primary save**. If the user initially loaded a different named save, this is **not** a reload of that named slot. The save may also rename the railroad archive, so the implementation looks up the path **after** saving. Advise users to back up a railroad before testing a new map arrangement.

Map removal or track relocation can displace rolling stock. Railroader's own restoration logic handles the result (including possible Lost & Found moves), not this framework. The action does not patch map objects live, rewrite `Data.rl`, or promise all rolling stock will remain in place.

## 9. Implementation map

| File | Responsibility |
| --- | --- |
| `Loader.cs` | Mod entry point, Harmony install/uninstall, Relay discovery during initialization. |
| `RelaySettingsDiscovery.cs` | Scans loaded asset packs for pack-root `ModSettings.json`. |
| `RelaySettingsSchema.cs` | Parses and validates schema, types, defaults, `mapMod`, and dependencies. |
| `RelaySettingsBridge.cs` | Registers the pack-scoped `modsettings` native Relay module. |
| `SettingField.cs` | Common field metadata for native and Relay registrations, including dependency identifiers. |
| `SettingsRegistry.cs` | Registers/unregisters both native and Relay settings. |
| `SettingsRegistration.cs` | JSON persistence; effective dependency-aware values; external pack checks. |
| `ManageModsSettingsPatch.cs` | Shared settings renderer, dependent-checkbox disabling, and map-reload button. |
| `InGameSettingsWindow.cs` | Ctrl+F10 window using the shared renderer. |
| `MapReloadController.cs` | Confirmation, single-player eligibility, save/reload, camera initialization prefix. |

The framework's native C# settings API remains available. `mapMod` and `dependsOn` in this guide are **Relay manifest** declarations; they are not automatically equivalent to new properties on native `[ModSetting]` attributes.

## 10. Practical test checklist

- [ ] Valid manifest registers; invalid root version or malformed field rejects with a helpful log entry.
- [ ] Settings show in Ctrl+F10 and Manage Mods and persist after a restart.
- [ ] Disabling `enable_map` grays out the hump-yard option, Relay reads `false`, and the saved hump-yard preference stays unchanged.
- [ ] Re-enabling `enable_map` restores the hump-yard preference.
- [ ] A compatibility checkbox is disabled when the referenced map is **not loaded**, even if installed; it becomes available when that pack is loaded.
- [ ] Change settings in two map mods, click one **Apply Map Changes** button, and verify both packs' `modifyMap` behavior on reload.
- [ ] Cancel confirmation: no forced save/reload.
- [ ] Test on a backup save with affected rolling stock; inspect Lost & Found.
- [ ] In the tracking/strategy view, move away from the player, apply changes, and verify **camera mode and position** return without visible snapping.
- [ ] Check a normal load from the game's main menu for regression.
- [ ] Confirm unavailable sessions do not expose an active map-reload button.

## 11. Known boundaries

- Reload is **single-player only**; this implementation deliberately does not attempt multiplayer world reconstruction.
- The current `dependsOn` schema supports only **boolean child settings**, with at most one local setting and one external mod requirement, combined as AND.
- External requirements test whether a mod is **loaded/enabled**; they do not assert a minimum version of that mod. Use pack `Info.json` dependencies when hard version constraints matter.
- The map-reload button is **manual**, available on a mod settings page with visible settings, and does not track a dirty/pending-changes flag.
- Map features must be implemented in the pack's own Relay logic; this framework only supplies configuration and the save/reload operation.
- The camera override specifically reuses Railroader's own camera persistence and strategy-camera state. Non-strategy camera positioning remains governed by the game's ordinary persistence behavior and should be regression-tested separately.
- API signatures and Harmony targets were inspected against **Railroader 0.6.2**; future game releases may require changes.
