using System;
using System.Threading.Tasks;
using HarmonyLib;
using Game.Save;
using Game.State;
using Network;
using UI.Common;
using UI.Menu;

namespace RailroaderModSettings
{
    // Save and reload through the game's normal single-player map loading path.
    internal static class MapReloadController
    {
        internal static bool IsInSession =>
            StateManager.Shared != null && StateManager.Shared.IsSessionReady;

        internal static bool CanReload =>
            IsInSession && StateManager.IsHost &&
            Multiplayer.Mode == ConnectionMode.Singleplayer &&
            Multiplayer.HostingState == HostingState.Closed &&
            StateManager.Shared.SaveManager != null &&
            StateManager.Shared.SaveManager.CanSave;

        internal static void Request(SettingsRegistration registration)
        {
            if (!registration.IsMapMod || !CanReload)
            {
                return;
            }

            ModalAlertController.PresentForSession(
                "Map Changes",
                "This will save the current railroad to its primary save, then reload the map " +
                "using all updated map settings.\n\n" +
                "Track changes may send affected cars to Lost & Found.",
                new (bool, string)[] { (false, "Cancel"), (true, "Save & Reload") },
                confirmed =>
                {
                    if (confirmed)
                    {
                        _ = SaveAndReloadAsync();
                    }
                });
        }

        private static async Task SaveAndReloadAsync()
        {
            // Let the confirmation modal dismiss before the world unload event fires.
            await Task.Yield();
            if (!CanReload) return;

            try
            {
                StateManager state = StateManager.Shared;
                SaveManager save = state.SaveManager;
                if (!save.Save())
                {
                    // Railroader presents its own save-failure message.
                    Loader.LogError("Map reload cancelled: railroad save failed.");
                    return;
                }

                // Save() writes the primary slot, which might differ from a named save
                // used to launch this session. It can also rename the railroad archive.
                string railroadPath = save.RailroadPath;
                string? primarySlug = SaveStore.Open(railroadPath).FindPrimarySaveSlug();
                if (string.IsNullOrEmpty(primarySlug))
                {
                    throw new InvalidOperationException("Cannot find the newly saved primary slot.");
                }

                GlobalGameManager.LoadSaveRefusal refusal = state.TryLoadSave(railroadPath, primarySlug);
                if (refusal != GlobalGameManager.LoadSaveRefusal.None)
                {
                    throw new InvalidOperationException("The game refused to reload the save: " + refusal + ".");
                }
                Loader.LogInfo("Reloading map after settings changes.");
            }
            catch (Exception ex)
            {
                Loader.LogError("Could not reload map: " + ex);
                ModalAlertController.PresentOkay("Map Reload Failed", ex.Message);
            }
        }
    }

    // Railroader 0.6.2 can destroy the previous map's player-properties component
    // after the replacement has already registered the same "players" object ID.
    // The stale component's OnDestroy otherwise unregisters the new object,
    // preventing saved camera (and other player) properties from being restored.
    [HarmonyPatch(typeof(PlayerPropertiesManager), nameof(PlayerPropertiesManager.OnDestroy))]
    internal static class PlayerPropertiesDestroyRegistrationGuardPatch
    {
        [HarmonyPrefix]
        private static bool BeforeDestroy(PlayerPropertiesManager __instance)
        {
            // Keep vanilla teardown for the active component. A superseded
            // instance must not unregister the current component's properties.
            PlayerPropertiesManager current = PlayerPropertiesManager.Shared;
            return current == null || ReferenceEquals(current, __instance);
        }
    }
}
