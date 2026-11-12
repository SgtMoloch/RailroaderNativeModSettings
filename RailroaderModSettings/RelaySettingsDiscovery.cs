using System;
using System.IO;
using Model.Database;

namespace RailroaderModSettings
{
    internal static class RelaySettingsDiscovery
    {
        internal static void RegisterEnabledPacks()
        {
            AssetPackManager? manager = AssetPackManager.Shared;
            if (manager == null)
            {
                Loader.LogError("Cannot discover Relay settings: asset packs are not initialized.");
                return;
            }

            foreach (AssetPackManager.PackEntry pack in manager.OrderedPacks)
            {
                string path = Path.Combine(pack.Store.BasePath, "ModSettings.json");
                if (!File.Exists(path)) continue;
                try
                {
                    var schema = new RelaySettingsSchema(File.ReadAllText(path));
                    if (SettingsRegistry.RegisterRelay(pack.Info.Identifier,
                        pack.Info.Name ?? pack.Info.Identifier, schema))
                    {
                        Loader.LogInfo("Registered Relay settings for " + pack.Info.Identifier + ".");
                    }
                }
                catch (Exception ex)
                {
                    Loader.LogError("Could not load " + path + ": " + ex);
                }
            }
        }
    }
}
