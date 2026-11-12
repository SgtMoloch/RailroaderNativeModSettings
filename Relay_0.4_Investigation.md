# Railroader Mod Settings 0.4.0 — Relay Integration Investigation

Research basis: user-supplied decompiled Railroader 0.6.2 and Relay 0.6.2 source ZIPs, native Railroader Mod Settings v0.3.0 source/patches, and the official Railroader modding documentation. This is an engineering investigation, **not a compiled or tested patch**.

## Finding

**Feasible in architecture.** Relay `Data.rl` can conditionally call `map.merge(json.load("Modules/BranchLine.json"))`, and native DLL mods initialize *before* Data.rl startup/definition processing. A native module named `modsettings` can be added to pack-scoped Relay interpreters with a Harmony postfix on `Game.Scripting.Modding.ScriptInterpreterFactory.CreatePackScopedBuilder(...)`, then `IInterpreterBuilderFluent.RegisterNamedModule(NativeModule)`. This applies even to `DataOnly` scripts, because the `InterpreterBuilder.Build()` implementation only restricts the `railroader` module, and always registers modules explicitly supplied via `.RegisterNamedModule()`.

## Exact 0.6.2 load path

1. `Model.Database.AssetPackManager.LoadPacks()`: sorts and assigns `_orderedPacks`.
2. Same method: if `Preferences.AllowDllMods`, loops `_orderedPacks` calling `ModAssemblyManager.LoadAssembliesForPack`, which calls `IModEntryPoint.OnModLoad`.
3. Same method: calls `_definitions = LoadDefinitions()`.
4. `DataScriptManager.ExecuteDataScriptForStore()`: loads `Scripts/Data.rl`, builds a pack-scoped interpreter with `ScriptCapabilityTier.DataOnly`, then invokes `modifyDefinitions` (if present).
5. `Game.MapLoader.LoadMapData()`: invokes `MapDataScriptManager.ExecuteOnMapData` through `MutateMapJson` unless in map-editor mode.
6. `MapDataScriptManager.ExecuteOnMapData()`: builds a **fresh** pack-scoped interpreter for each pack's `Data.rl`, then invokes `modifyMap`, when defined.
7. `ScriptInterpreterFactory.CreatePackScopedBuilder()` provides `assetPackIdentifier` and `assetPackBasePath` in `Interpreter` call-context data; `JsonFileModule` uses the latter to constrain `json.load()` to the asset pack.

This confirms ordering but **does not verify a Harmony bridge compiles or behaves correctly in the actual game**.

## Recommended MVP

A map pack contains **a declarative `ModSettings.json`** in its root, automatically discovered by the Mod Settings DLL when `OnModLoad()` runs. This avoids requiring each Relay mod author to create a native DLL, avoids repeated registration during `Data.rl` interpretation, and makes its setting controls visible on the main menu. The framework scans `AssetPackManager.Shared.OrderedPacks`, which has already been populated at that point in the main boot path.

Example proposed format (**not implemented**):

```json
{
  "schemaVersion": 1,
  "settings": [
    {
      "key": "enable_branch",
      "label": "Enable Branch Line",
      "type": "bool",
      "default": true,
      "section": "Map Features",
      "requiresReload": true
    },
    {
      "key": "enable_yard",
      "label": "Enable New Yard",
      "type": "bool",
      "default": false,
      "section": "Map Features",
      "requiresReload": true
    }
  ]
}
```

Proposed API for pack-scoped Relay (not yet implemented):

```relay
import json
import modsettings

func modifyMap(map) {
    if modsettings.get("enable_branch") {
        map.merge(json.load("Modules/BranchLine.json"))
    }
    if modsettings.get("enable_yard") {
        map.merge(json.load("Modules/NewYard.json"))
    }
}
```

`Info.json` would declare a required dependency such as `"sgtmoloch/mod-settings >=0.4.0"`. The framework still requires enabling native DLL mods; **no per-map DLL** is necessary. Syntax and schema above are proposed, not shipping APIs.

Alternative: `modsettings.register({ ... })` from inside `Data.rl`; viable, but script initialization repeats (startup plus map load) and is disabled in editor, so requires idempotence and has awkward lifecycle. Manifest-first is more predictable for map authors. Both may be supported eventually.

## Implementation structure

### Relay bridge

- New C# bridge with `[HarmonyPatch(typeof(ScriptInterpreterFactory), nameof(ScriptInterpreterFactory.CreatePackScopedBuilder))]` and a postfix that attaches a `Relay.Native.NativeModule("modsettings")` to `IInterpreterBuilderFluent __result` through `RegisterNamedModule`.
- Add a game assembly reference for `Relay` in `RailroaderModSettings.csproj`; the game scripting types are in the Railroader assembly.
- `modsettings.get(key)` retrieves `Interpreter.CurrentCallContext.ContextData["assetPackIdentifier"]` and looks up a setting **only for the calling pack**. No caller-supplied arbitrary pack ID.
- Require a known key and supported scalar value; return corresponding `Relay.Value.Bool`, `.Integer`, `.Float` or `.String`. Log/raise a clear error if registration is missing rather than silently changing track geometry.
- No direct file access, arbitrary path arguments, or modification of the Relay sandbox itself.

### Dynamic registrations

Existing `SettingsRegistry.Register<T>()`, `SettingsRegistration`, `SettingField`, and the shared renderer currently assume CLR attributes, reflection members, and `DataContractJsonSerializer`. Relay map settings have no CLR members.

- Introduce a schema-backed path to `SettingsRegistration` so it exposes the same `Fields`, `TrySet`, reset, persistence, and `Values` API to existing UI/Hubs.
- Make `SettingField` support delegate-backed getter/setter for dynamic settings alongside existing member-backed reflection.
- Persist schema-backed values under the **same** `Documents/Railroader/ModSettings/<author>/<mod>.json` convention; validate and merge default values without resetting a user's selections when a schema evolves.
- Reuse `SettingsRegistry.Registrations` and `RegistrationsChanged` so Mod Settings Hub (and Ctrl+F10/Manage Mods) will see Relay registrations. **Do not create a separate registry or duplicate renderer.**
- For the first release support booleans, int/float slider ranges, text, and perhaps color; dynamic keybind/enum groups can follow.
- Require `requiresReload` marker on map-affecting settings; the UI should indicate changes apply on next map load.

## Risks and non-goals

1. **Multiplayer consistency**: `Snapshot.ModConfig` contains mod identifier/version/enabled status, not the ModSettings JSON values. Both peers load map data locally. Two users with the same map-pack version but different toggle selections could construct *different track graphs*. Existing `HostOnly` only filters UI; it does not synchronize values. Do **not** label this safe for multiplayer until host-to-client synchronization/validation **before map loading** is designed and tested. Initial milestone can be single-player-only or explicitly require all participants to match settings.
2. **Existing-save compatibility**: disabling previously loaded track, industries, or other map objects can strand cars, waybills or save references. Changing a setting should *not* live-unload geometry. Label as reload-required and recommend saving a backup before changing an established map.
3. **Sandbox/installation**: normal `Data.rl` can only `json.load()` within its pack. It cannot directly open the user's settings file. Native DLL loading is off by default, so using Mod Settings as a Relay dependency requires the user to enable it (official docs).
4. **Map-editor behavior**: `Data.rl` deliberately does not execute in the editor; its edits are not previewed/saved there. A manifest-based settings list remains discoverable independently of editor execution.
5. **Merge rules**: `map.merge()` recursively merges dictionaries, deletes keys with `null`, and **replaces arrays wholesale**. Separate module patches must use stable, noncolliding IDs, and avoid accidentally replacing shared arrays. See official docs.
6. **Lifecycle**: handle unload, framework hot reload, mod disable/re-enable, schema compatibility, and orphaned settings. Always scope Harmony unpatching to the framework's Harmony ID (the v0.3.0 bug fix).

## Suggested small incremental passes

- **Pass 1 — Bridge smoke test:** add the `modsettings` native module through the factory postfix and verify import works in `Data.rl`'s `DataOnly` interpreter and in `Main.rl`. Test pack identity and read an existing typed registration. No public schema promise yet.
- **Pass 2 — Schema-backed registry:** parse `ModSettings.json` from enabled packs before definitions; register boolean fields through existing renderer and storage without breaking the public CLR API.
- **Pass 3 — Map proof:** two boolean options, two separate JSON patches, settings save/reload, verify enabled and disabled geometry in a **new test save**.
- **Pass 4 — Reliability:** menu reload, bad JSON, missing dependency, map editor, migration/default behavior, save compatibility warnings.
- **Pass 5 — Multiplayer:** separately resolve how host-selected options are provided or validated before map load. Do not assume `HostOnly` solves this.

## Sources

- https://docs.railroadergame.com/modding/data-rl/
- https://docs.railroadergame.com/modding/map-modding/
- https://docs.railroadergame.com/modding/dll-mods/
- https://docs.railroadergame.com/modding/relay-api/json/

The user-supplied 0.6.2 source archives provide the precise load and interpreter call paths above. Game internal APIs are not guaranteed stable across future releases.
