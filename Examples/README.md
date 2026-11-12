# Relay bridge proof-of-concept (development only)

**Not a release-ready feature and not yet compiled or game-tested.** The patch is intentionally limited to read-only access to **existing C# registrations** from pack-scoped Relay scripts. It does not implement settings declaration, persistence, or UI for Relay-only packs. It establishes the actual bridging path first.

To smoke-test after compiling the experimental patch, put `Relay_Bridge_Smoke_Data.rl` into the framework mod pack as `Scripts/Data.rl`. This script imports `modsettings` in a `DataOnly` interpreter and checks that `FrameworkPreferences.ToggleWindow` is already registered by native `OnModLoad`. It does not change map JSON. Monitor the game's Relay log for the two informational lines. Remove `Scripts/Data.rl` after the test.

Make sure the Railroader game install contains the `Relay` managed assembly and the `.csproj` `GameAssembly` resolution handles it. This is a provisional code path until real compilation validates the references and Harmony target signature.

Only after the bridge works in-game should the registry be extended to declare settings via `ModSettings.json` in Relay-only packs. See `Railroader_ModSettings_Relay_0.4_Investigation.md` for the design and multiplayer limitations.
