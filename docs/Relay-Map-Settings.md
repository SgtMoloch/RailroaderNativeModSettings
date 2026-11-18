# Relay Settings and Map Reload

**Railroader Mod Settings v0.4.0 — developer and maintainer guide**

**Game target:** Railroader 0.6.2

**Manifest schema:** `1` (`ModSettings.json`)

This guide covers Relay settings, local and cross-mod conditions, exclusive choices, and **Apply Map Changes** in v0.4.0.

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
      "key": "yard_size",
      "label": "Yard Size",
      "type": "choice",
      "default": "6",
      "options": [
        { "value": "none", "label": "Disabled" },
        { "value": "6", "label": "Six tracks" },
        { "value": "8", "label": "Eight tracks" }
      ],
      "section": "Map Features",
      "order": 20,
      "requiresReload": true
    },
    {
      "key": "enable_other_map_compat",
      "label": "Other Map Compatibility",
      "type": "bool",
      "default": true,
      "section": "Compatibility",
      "order": 30,
      "dependsOn": {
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
| `type` | Yes | `bool`, `int`, `float`, `string`, `color`, or `choice`. |
| `default` | Yes | Value matching the type; `color` uses a valid hex color string. |
| `section` | No | Group heading; otherwise `General`. |
| `tooltip` | No | Description shown in the settings UI. |
| `order` | No | Integer sort order; defaults to `0`. |
| `hostOnly` | No | Boolean; hides the control from non-hosts in the **in-game** window. Not a networking/synchronization mechanism. |
| `requiresReload` | No | Boolean; adds a reload indicator and tooltip. Does **not** trigger a reload automatically. |
| `min`, `max`, `step` | No | Numeric limits/slider step for `int` and `float` only. |
| `precision` | No | Numeric display precision, `-1` (automatic) through `8`. |
| `options` | For `choice` | Nonempty list of strings or `{ "value": "...", "label": "..." }` pairs; unique string values. |
| `dependsOn` | No | One condition or a nonempty array (all must match). Accepts local setting, loaded mod, or cross-mod setting checks. |
| `conflictsWith` | No | One condition or a nonempty array (any match blocks the feature). |
| `disabledValue` | Conditional `choice` | Safe effective choice value when `dependsOn` / `conflictsWith` blocks it. Must be listed in `options`. |

Conditions can be declared on `bool` or `choice` settings. When a boolean is blocked, Relay sees `false`. When a choice is blocked, Relay sees its `disabledValue`. Non-conditional choices have no need for `disabledValue`.

Integer settings require whole-number range and step values. Numeric defaults must fit their declared constraints. Invalid manifests are rejected for that pack and the error is logged; unrelated packs can still register.

## 4. Feature conditions and mutually exclusive choices

`dependsOn` and `conflictsWith` share the same condition shape. Each accepts one condition or a **nonempty array** of conditions:

- `dependsOn`: **AND** — every condition must match before the feature is available.
- `conflictsWith`: **OR** — any matching condition blocks the feature.

The old single-condition object and local `dependsOn` string shorthand remain valid. Arrays may contain object conditions; `dependsOn` arrays may also contain the legacy local string shorthand. Nested boolean expressions are not supported. These conditions affect **settings**, not Railroader's mod loader or any loaded asset packs.

| Condition | Meaning |
| --- | --- |
| `{ "setting": "enable_map" }` | Local setting, within this pack. |
| `"enable_map"` | Legacy shorthand for a local `dependsOn`. |
| `{ "mod": "otherauthor/other-map" }` | Other asset pack is currently loaded. |
| `{ "mod": "otherauthor/other-map", "setting": "enable_extension" }` | Read a setting belonging to the other loaded pack. |
| `{ "setting": "yard_size", "equals": "8" }` | Local setting is an exact choice value. `equals` also supports bool/numeric/string comparisons. |
| `{ "setting": "yard_size", "notEquals": "none" }` | Match any declared yard-size option except `none`. |

When both `equals` and `notEquals` are omitted on a setting reference, the setting must be a boolean and effectively `true`. Set **either** `equals` **or** `notEquals`, never both. Comparison values must match the referenced setting's type; choice comparisons must name a declared option (including when using `notEquals`). `"none"` has no special framework meaning—it is a value defined by the mod author. Empty condition arrays are rejected.

For local conditions, invalid references, invalid comparisons, and circular conditions reject that manifest. For cross-mod conditions, unavailable or incompatible setting references fail the comparison safely; a missing referenced setting does **not** count as a match for `notEquals`.

**Cross-mod fallback:** If the referenced mod is *not loaded*, the condition is `false`. If it **is loaded but has no registered settings**, the condition is `true`, even if a `setting` was specified. If it does have registered settings but the named setting is missing, the condition is `false` (likely a typo). This rule is identical for `dependsOn` and `conflictsWith`—only the interpretation changes:

- `dependsOn`: all declared conditions must **match**.
- `conflictsWith`: none of the declared conditions may **match**.
- With both on a setting, both rules must allow it.

### Examples

```json
{
  "key": "extension",
  "label": "Connecting Track",
  "type": "bool",
  "default": true,
  "dependsOn": { "mod": "otherauthor/other-map", "setting": "enable_connection" }
}
```

If `otherauthor/other-map` is loaded and uses Mod Settings, check `enable_connection`. If it is loaded without Mod Settings, only its loaded status is checked.

```json
{
  "key": "legacy_yard",
  "label": "Legacy Yard",
  "type": "bool",
  "default": true,
  "conflictsWith": { "mod": "otherauthor/new-yard", "setting": "enable_yard" }
}
```

A conflicting feature is disabled, not the entire mod. The framework does not toggle mod status, modify dependencies, or resolve load order.

### Multiple conditions and a non-disabled choice

A hump-yard interchange can require both the main yard and hump yard to have non-disabled configurations, and it can conflict with either of two competing features:

```json
{
  "key": "enable_hump_interchange",
  "label": "Use Hump Yard as Interchange",
  "type": "bool",
  "default": false,
  "dependsOn": [
    { "setting": "yard_size", "notEquals": "none" },
    { "setting": "hump_yard_size", "notEquals": "none" }
  ],
  "conflictsWith": [
    { "setting": "legacy_hump_layout" },
    { "mod": "otherauthor/alternate-interchange", "setting": "enable_interchange" }
  ],
  "requiresReload": true
}
```

Here `yard_size`, `hump_yard_size`, and `legacy_hump_layout` must be declared elsewhere in the **same** manifest; the other pack is illustrative. In an array, the first unsatisfied dependency or active conflict is displayed as the disabled control's explanation. Saved preferences remain untouched.

### Exclusive `choice` settings

A `choice` allows exactly one option. The UI shows a dropdown; Relay receives the option's **string value**, not its label.

```json
{
  "key": "yard_size",
  "label": "Yard Size",
  "type": "choice",
  "default": "6",
  "options": [
    { "value": "none", "label": "Disabled" },
    { "value": "6", "label": "Six tracks" },
    { "value": "8", "label": "Eight tracks" }
  ],
  "dependsOn": { "setting": "enable_map" },
  "disabledValue": "none",
  "requiresReload": true
}
```

`disabledValue` is returned while the choice is blocked. The user's selection stays saved and becomes effective again when the condition clears. Pick a fallback that is safe for your map.

### Saved versus effective values

If a condition blocks a setting, the UI disables the control and explains why. The saved value in `ModSettings/<author>/<mod>.json` does **not** change. Relay reads `false` for blocked booleans and `disabledValue` for blocked choices. Conditions also use these effective values, so chained dependencies work as expected. Circular cross-mod references are treated as blocked.

**Migration note:** Earlier 0.4.0 demos treated `dependsOn` with both `mod` and `setting` as a loaded-mod check plus a **local** setting check. It now checks the setting **inside the specified mod**. To retain both requirements, put the mod-only condition and the local setting condition in the same `dependsOn` array. Local-only and mod-only forms are unchanged; `schemaVersion` remains `1`.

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
        if modsettings.read("yard_size") == "8" {
            map.merge(json.load("Data/EightTrackYard.json"))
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
5. It calls Railroader's `SaveManager.Save()`, which publishes `WorldWillSave`; Railroader's native camera persistence handler captures the camera state. If saving fails, it **does not reload**.
6. It reads the **post-save** railroad path and looks up the **primary save slug**.
7. It asks `StateManager.TryLoadSave(railroadPath, primarySlug)` to load that save via Railroader's normal session-reload path.
8. A small Harmony lifecycle guard prevents a stale `PlayerPropertiesManager.OnDestroy()` from unregistering the new map's player properties. Railroader then restores those properties and its camera through its own `PlayerCameraPersistence.TryRestore()`.
9. The game reruns map-loading/Relay behavior and applies all enabled map mods' effective settings.

The lifecycle guard addresses a verified Unity deferred-destruction ordering bug in Railroader 0.6.2. The former camera-capture/prefix workaround and duplicate save-time camera setter were removed after confirming property registration now survives the reload.

### Save and safety implications

**Important:** `SaveManager.Save()` updates the railroad's **primary save**. If the user initially loaded a different named save, this is **not** a reload of that named slot. The save may also rename the railroad archive, so the implementation looks up the path **after** saving. Advise users to back up a railroad before testing a new map arrangement.

Map removal or track relocation can displace rolling stock. Railroader's own restoration logic handles the result (including possible Lost & Found moves), not this framework. The action does not patch map objects live, rewrite `Data.rl`, or promise all rolling stock will remain in place.

## 9. Implementation map

| File | Responsibility |
| --- | --- |
| `Loader.cs` | Mod entry point, Harmony install/uninstall, Relay discovery during initialization. |
| `RelaySettingsDiscovery.cs` | Scans loaded asset packs for pack-root `ModSettings.json`. |
| `RelaySettingsSchema.cs` | Parses and validates schema, choices, defaults, `mapMod`, and conditions. |
| `RelaySettingsBridge.cs` | Registers the pack-scoped `modsettings` native Relay module. |
| `SettingField.cs` | Common field metadata and Relay choice/condition definitions. |
| `SettingsRegistry.cs` | Registers/unregisters both native and Relay settings. |
| `SettingsRegistration.cs` | JSON persistence; effective condition-aware values; external pack/setting checks. |
| `ManageModsSettingsPatch.cs` | Shared settings renderer, condition-aware disabled controls, choice dropdowns, and map-reload button. |
| `InGameSettingsWindow.cs` | Ctrl+F10 window using the shared renderer. |
| `MapReloadController.cs` | Confirmation, single-player eligibility, native save/reload, player-properties lifecycle guard. |

The framework's native C# settings API remains available. `mapMod`, `dependsOn`, `conflictsWith`, `options`, and `disabledValue` in this guide are **Relay manifest** declarations; they are not automatically equivalent to new properties on native `[ModSetting]` attributes.

## 10. Practical test checklist

- [ ] Valid manifest registers; invalid root version or malformed field rejects with a helpful log entry.
- [ ] Settings show in Ctrl+F10 and Manage Mods and persist after a restart.
- [ ] Disabling `enable_map` grays out the hump-yard option, Relay reads `false`, and the saved hump-yard preference stays unchanged.
- [ ] Re-enabling `enable_map` restores the hump-yard preference.
- [ ] A compatibility checkbox is disabled when the referenced map is **not loaded**, even if installed; it becomes available when that pack is loaded.
- [ ] Cross-mod setting condition follows the other mod's effective value when registered; when loaded with no registered settings, it falls back to loaded status.
- [ ] A cross-mod reference to a missing key in a registered settings mod is treated as false, not an exception.
- [ ] `conflictsWith` disables a feature when the conflict is active, without disabling either mod or erasing the saved value.
- [ ] Single-condition manifests still work; empty arrays and malformed entries reject the manifest.
- [ ] `dependsOn` arrays require **every** condition; `conflictsWith` arrays block on **any** matching condition.
- [ ] `notEquals` matches a different declared choice, but not a missing or incompatible cross-mod setting.
- [ ] A condition cannot declare both `equals` and `notEquals`; invalid local comparisons and cycles through array entries reject the manifest.
- [ ] Choice dropdown persists its selected string, rejects out-of-range values, and only exposes one option at a time.
- [ ] Conditional choices return their `disabledValue` while blocked and restore the original value afterward.
- [ ] Local condition cycles reject registration; cross-mod condition cycles fail closed.
- [ ] Change settings in two map mods, click one **Apply Map Changes** button, and verify both packs' `modifyMap` behavior on reload.
- [ ] Cancel confirmation: no forced save/reload.
- [ ] Test on a backup save with affected rolling stock; inspect Lost & Found.
- [ ] In the tracking/strategy view, move away from the player, apply changes, and verify **camera mode and position** return without visible snapping.
- [ ] Check a normal load from the game's main menu for regression.
- [ ] Confirm unavailable sessions do not expose an active map-reload button.

## 11. Known boundaries

- Reload is **single-player only**; this implementation deliberately does not attempt multiplayer world reconstruction.
- `dependsOn` and `conflictsWith` accept a single condition or a flat array on `bool`/`choice` feature settings. Dependencies are AND; conflicts are OR. Nested or arbitrary Boolean expressions are not supported.
- External requirements test whether a mod is **loaded/enabled**; they do not assert a minimum version of that mod. Use pack `Info.json` dependencies when hard version constraints matter.
- The map-reload button is **manual**, available on a mod settings page with visible settings, and does not track a dirty/pending-changes flag.
- Map mods still decide which fragments to load. The optional shared `sgtmoloch/mapcomposer` Relay module can assemble those fragments without copying its implementation into each map mod (see [Map Composer](Map-Composer.md)).
- A minimal player-properties lifecycle guard prevents stale cleanup from removing newly registered player properties. Camera restoration itself is handled by Railroader's native persistence code.
- API signatures and Harmony targets were inspected against **Railroader 0.6.2**; future game releases may require changes.
