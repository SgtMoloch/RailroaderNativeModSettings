using System;
using System.Threading.Tasks;
using HarmonyLib;
using Cameras;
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
        // The native assembly remains loaded while Railroader unloads and reloads its mods.
        private static CameraSelector.CameraIdentifier? _cameraToRestore;
        private static StrategyCameraState? _strategyToRestore;
        private static DateTime _restoreExpiresUtc;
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
                PreserveCameraState();
                if (!save.Save())
                {
                    // Railroader presents its own save-failure message.
                    Loader.LogError("Map reload cancelled: railroad save failed.");
                    return;
                }

                // Keep the intended view available for the new camera's initialization.
                // After startup would be too late: the player sees a visible snap.
                CameraSelector.CameraIdentifier? camera = CameraSelector.shared?.CurrentCameraIdentifier;
                _cameraToRestore = camera == CameraSelector.CameraIdentifier.Dispatcher
                    ? CameraSelector.CameraIdentifier.Strategy : camera;
                _strategyToRestore = _cameraToRestore == CameraSelector.CameraIdentifier.Strategy
                    ? (PlayerPropertiesManager.Shared?.LocalStrategyCamera
                       ?? CameraSelector.shared?.strategyCamera?.CaptureState()) : null;
                _restoreExpiresUtc = DateTime.UtcNow.AddMinutes(5);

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
                    _cameraToRestore = null;
                    _strategyToRestore = null;
                    throw new InvalidOperationException("The game refused to reload the save: " + refusal + ".");
                }
                Loader.LogInfo("Reloading map after settings changes.");
            }
            catch (Exception ex)
            {
                _cameraToRestore = null;
                _strategyToRestore = null;
                Loader.LogError("Could not reload map: " + ex);
                ModalAlertController.PresentOkay("Map Reload Failed", ex.Message);
            }
        }

        // Called immediately before the game's normal camera restoration, while
        // CameraSelector.InitializeCameras is still setting up the new session.
        internal static void PrepareCameraForInitialization()
        {
            if (!_cameraToRestore.HasValue) return;
            if (DateTime.UtcNow > _restoreExpiresUtc)
            {
                _cameraToRestore = null;
                _strategyToRestore = null;
                return;
            }

            PlayerPropertiesManager properties = PlayerPropertiesManager.Shared;
            if (properties == null) return;

            try
            {
                CameraSelector.CameraIdentifier selected = _cameraToRestore.Value;
                properties.SetSelectedCamera(selected);
                if (_strategyToRestore.HasValue)
                {
                    properties.SetStrategyCamera(_strategyToRestore.Value);
                }
                // CameraSelector.InitializeCameras now calls PlayerCameraPersistence
                // .TryRestore(), which will apply the pose and queue the selected
                // camera through Railroader's ordinary initial-jump sequence.
                Loader.LogInfo("Prepared saved camera for map reload: " + selected + ".");
            }
            catch (Exception ex)
            {
                Loader.LogError("Could not prepare camera for map reload: " + ex);
            }
            finally
            {
                _cameraToRestore = null;
                _strategyToRestore = null;
            }
        }

        private static void PreserveCameraState()
        {
            CameraSelector camera = CameraSelector.shared;
            PlayerPropertiesManager properties = PlayerPropertiesManager.Shared;
            if (camera == null || properties == null) return;

            try
            {
                // Persist the active view before the save snapshot is captured.
                CameraSelector.CameraIdentifier selected = camera.CurrentCameraIdentifier;
                if (selected == CameraSelector.CameraIdentifier.Dispatcher)
                {
                    selected = CameraSelector.CameraIdentifier.Strategy;
                }
                properties.SetSelectedCamera(selected);
                if (camera.strategyCamera != null)
                {
                    properties.SetStrategyCamera(camera.strategyCamera.CaptureState());
                }
            }
            catch (Exception ex)
            {
                Loader.LogError("Could not capture camera state before map reload: " + ex);
            }
        }
    }

    [HarmonyPatch(typeof(CameraSelector), nameof(CameraSelector.InitializeCameras))]
    internal static class MapReloadCameraInitializationPatch
    {
        [HarmonyPrefix]
        private static void BeforeInitializeCameras()
        {
            MapReloadController.PrepareCameraForInitialization();
        }
    }
}
