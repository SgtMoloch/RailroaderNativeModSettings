using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Model.Database;
using Railroader.Modding;

namespace RailroaderModSettings
{
    /// <summary>
    /// Experimental development-only DLL reload for native mod entry points.
    /// Operates on Railroader's own ModAssemblyManager; does not replace the mod loader.
    /// </summary>
    internal static class DeveloperHotReload
    {
        private const string MetadataKey = "Railroader.HotReload";
        private const string OwnModIdentifier = "sgtmoloch/mod-settings";
        private static readonly FieldInfo? ManagerField =
            AccessTools.Field(typeof(AssetPackManager), "_modAssemblyManager");
        private static readonly FieldInfo? PacksField =
            AccessTools.Field(typeof(AssetPackManager), "_packs");
        private static bool _reloading;
        private static readonly Dictionary<string, string> LastResult =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        private sealed class Entry
        {
            public int Index = -1;
            public object Record = null!;
            public IModEntryPoint Instance = null!;
            public string AssemblyPath = "";
        }

        internal static void Reset()
        {
            LastResult.Clear();
            _reloading = false;
        }

        internal static string? GetLastResult(string identifier)
        {
            return LastResult.TryGetValue(identifier, out string result) ? result : null;
        }

        internal static bool IsEligible(string identifier)
        {
            if (_reloading || string.Equals(identifier, OwnModIdentifier, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            try
            {
                return TryGetEntries(identifier, out _, out _, out List<Entry> entries, out _) &&
                    entries.Count > 0 &&
                    HasOptIn(entries[0].Instance.GetType().Assembly);
            }
            catch (Exception ex)
            {
                Loader.LogError("Hot reload availability check failed for " + identifier + ": " + ex);
                return false;
            }
        }

        internal static bool TryReload(string identifier, out string message)
        {
            message = "";
            if (_reloading)
            {
                message = "A DLL reload is already running.";
                return false;
            }

            _reloading = true;
            try
            {
                bool success = ReloadCore(identifier, out message);
                LastResult[identifier] = success ? "Last reload succeeded." : "Last reload failed.";
                if (success)
                {
                    Loader.LogInfo("Hot reload: " + identifier + ": " + message);
                }
                else
                {
                    Loader.LogError("Hot reload: " + identifier + ": " + message);
                }
                return success;
            }
            catch (Exception ex)
            {
                message = "Unexpected error: " + ex;
                LastResult[identifier] = "Last reload failed.";
                Loader.LogError("Hot reload: " + identifier + ": " + message);
                return false;
            }
            finally
            {
                _reloading = false;
            }
        }

        private static bool ReloadCore(string identifier, out string message)
        {
            if (string.Equals(identifier, OwnModIdentifier, StringComparison.OrdinalIgnoreCase))
            {
                message = "Mod Settings cannot reload itself while it owns the reload UI.";
                return false;
            }

            if (!TryGetEntries(identifier, out object manager, out IList loaded,
                out List<Entry> oldEntries, out message))
            {
                return false;
            }

            Assembly oldAssembly = oldEntries[0].Instance.GetType().Assembly;
            if (!HasOptIn(oldAssembly))
            {
                message = "This mod has not opted in with Railroader.HotReload assembly metadata.";
                return false;
            }

            string assemblyPath = oldEntries[0].AssemblyPath;
            string assemblyName = oldAssembly.GetName().Name;
            if (!File.Exists(assemblyPath))
            {
                message = "DLL not found: " + assemblyPath;
                return false;
            }

            // Stage and validate *before* stopping the working version.
            Assembly replacement;
            List<IModEntryPoint> nextInstances = new List<IModEntryPoint>();
            List<Type> nextTypes = new List<Type>();
            List<object> nextRecords = new List<object>();
            FieldInfo recordEntryField;
            IDictionary assemblyCache;
            IModContext context;
            bool worldLoaded;
            try
            {
                string diskName = AssemblyName.GetAssemblyName(assemblyPath).Name;
                if (!string.Equals(assemblyName, diskName, StringComparison.Ordinal))
                {
                    throw new InvalidOperationException("The rebuilt DLL has a different assembly name.");
                }

                byte[] bytes = File.ReadAllBytes(assemblyPath);
                replacement = Assembly.Load(bytes);
                if (ReferenceEquals(replacement, oldAssembly))
                {
                    throw new InvalidOperationException("The runtime returned the old assembly instead of loading new code.");
                }
                if (!HasOptIn(replacement))
                {
                    throw new InvalidOperationException("The rebuilt DLL no longer has the hot-reload opt-in.");
                }

                Type[] newEntryTypes = replacement.GetExportedTypes()
                    .Where(t => !t.IsAbstract && !t.IsInterface &&
                        typeof(IModEntryPoint).IsAssignableFrom(t)).ToArray();
                string[] oldNames = oldEntries.Select(e => e.Instance.GetType().FullName).OrderBy(s => s).ToArray();
                string[] newNames = newEntryTypes.Select(t => t.FullName).OrderBy(s => s).ToArray();
                if (!oldNames.SequenceEqual(newNames))
                {
                    throw new InvalidOperationException("The mod's entry point types changed. Restart Railroader for this build.");
                }

                Type loadedRecordType = oldEntries[0].Record.GetType();
                FieldInfo packField = RequiredField(loadedRecordType, "PackIdentifier");
                FieldInfo pathField = RequiredField(loadedRecordType, "AssemblyPath");
                recordEntryField = RequiredField(loadedRecordType, "EntryPoint");
                foreach (Entry old in oldEntries)
                {
                    Type type = replacement.GetType(old.Instance.GetType().FullName, throwOnError: true);
                    if (type.GetConstructor(Type.EmptyTypes) == null)
                    {
                        throw new MissingMethodException(type.FullName, ".ctor()");
                    }
                    object record = Activator.CreateInstance(loadedRecordType, nonPublic: true);
                    packField.SetValue(record, identifier);
                    pathField.SetValue(record, assemblyPath);
                    nextTypes.Add(type);
                    nextRecords.Add(record);
                }

                FieldInfo cacheField = RequiredField(manager.GetType(), "_assembliesByName");
                assemblyCache = (IDictionary)cacheField.GetValue(manager);
                if (!assemblyCache.Contains(assemblyName) ||
                    !(assemblyCache[assemblyName] is ValueTuple<string, Assembly> cached) ||
                    !ReferenceEquals(cached.Item2, oldAssembly) || loaded.IsReadOnly)
                {
                    throw new InvalidOperationException("Railroader's loaded mod state changed; refusing to replace it.");
                }
                worldLoaded = (bool)RequiredField(manager.GetType(), "_worldLoaded").GetValue(manager);
                context = CreateContext(manager, identifier);
            }
            catch (Exception ex)
            {
                message = "New DLL could not be staged; the running mod was not changed. " +
                    Unwrap(ex).Message;
                return false;
            }

            // These callbacks must clean up Harmony patches, event handlers, windows, etc.
            // Like UMM, Mono cannot unload the old assembly from the AppDomain.
            try
            {
                for (int i = oldEntries.Count - 1; i >= 0; i--)
                {
                    if (worldLoaded && oldEntries[i].Instance is IWorldLifecycle lifecycle)
                    {
                        lifecycle.OnWorldUnload();
                    }
                }
                for (int i = oldEntries.Count - 1; i >= 0; i--)
                {
                    oldEntries[i].Instance.OnModUnload();
                }
            }
            catch (Exception ex)
            {
                message = "The old mod threw while unloading. New code was NOT activated. " +
                    "Restart Railroader; the old mod may be partially unloaded. " + Unwrap(ex).Message;
                return false;
            }

            int attempted = 0;
            int worldAttempted = 0;
            try
            {
                for (int i = 0; i < nextTypes.Count; i++)
                {
                    // Constructors run only after the old mod has been unloaded.
                    IModEntryPoint instance = (IModEntryPoint)Activator.CreateInstance(nextTypes[i]);
                    nextInstances.Add(instance);
                    recordEntryField.SetValue(nextRecords[i], instance);
                    attempted++;
                    instance.OnModLoad(context);
                }
                if (worldLoaded)
                {
                    for (int i = 0; i < nextInstances.Count; i++)
                    {
                        if (nextInstances[i] is IWorldLifecycle lifecycle)
                        {
                            worldAttempted = i + 1;
                            lifecycle.OnWorldLoad();
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                // Best-effort recovery: run cleanup on the partially initialized build,
                // then construct fresh instances from the previous in-memory assembly.
                bool cleanedUp = true;
                for (int i = worldAttempted - 1; i >= 0; i--)
                {
                    if (nextInstances[i] is IWorldLifecycle lifecycle)
                    {
                        cleanedUp &= SafeCall(lifecycle.OnWorldUnload);
                    }
                }
                for (int i = attempted - 1; i >= 0; i--)
                {
                    cleanedUp &= SafeCall(nextInstances[i].OnModUnload);
                }
                if (!cleanedUp)
                {
                    message = "The new version failed to initialize and also failed to clean up. " +
                        "Restart Railroader instead of attempting another reload. " + Unwrap(ex).Message;
                    return false;
                }

                string rollback = RestorePrevious(identifier, oldEntries, loaded, context, worldLoaded);
                message = "New mod failed during initialization: " + Unwrap(ex).Message +
                    ". " + rollback;
                return false;
            }

            // Commit only when the new entry points initialized successfully.
            for (int i = 0; i < oldEntries.Count; i++)
            {
                loaded[oldEntries[i].Index] = nextRecords[i];
            }
            assemblyCache[assemblyName] = new ValueTuple<string, Assembly>(assemblyPath, replacement);
            message = "Loaded updated DLL from " + Path.GetFileName(assemblyPath) +
                " (" + nextInstances.Count + " entry point(s)). Old assembly remains in memory until restart.";
            return true;
        }

        private static string RestorePrevious(string identifier, List<Entry> oldEntries,
            IList loaded, IModContext context, bool worldLoaded)
        {
            var restored = new List<IModEntryPoint>();
            try
            {
                foreach (Entry entry in oldEntries)
                {
                    IModEntryPoint instance = (IModEntryPoint)Activator.CreateInstance(entry.Instance.GetType());
                    restored.Add(instance);
                    instance.OnModLoad(context);
                }
                if (worldLoaded)
                {
                    foreach (IModEntryPoint instance in restored)
                    {
                        if (instance is IWorldLifecycle lifecycle)
                        {
                            lifecycle.OnWorldLoad();
                        }
                    }
                }
                FieldInfo instanceField = RequiredField(oldEntries[0].Record.GetType(), "EntryPoint");
                for (int i = 0; i < oldEntries.Count; i++)
                {
                    instanceField.SetValue(oldEntries[i].Record, restored[i]);
                    loaded[oldEntries[i].Index] = oldEntries[i].Record;
                }
                return "Previous code was restored; check the log for leftover side effects.";
            }
            catch (Exception ex)
            {
                foreach (IModEntryPoint instance in restored)
                {
                    SafeCall(instance.OnModUnload);
                }
                Loader.LogError("Hot reload rollback failed for " + identifier + ": " + ex);
                return "Restoring previous code also failed. Restart Railroader.";
            }
        }

        private static bool TryGetEntries(string identifier, out object manager, out IList loaded,
            out List<Entry> entries, out string error)
        {
            manager = null!;
            loaded = null!;
            entries = new List<Entry>();
            error = "";
            AssetPackManager? packManager = AssetPackManager.Shared;
            if (packManager == null)
            {
                error = "No active asset pack manager.";
                return false;
            }
            object? activeManager = ManagerField?.GetValue(packManager);
            if (activeManager == null)
            {
                error = "Railroader's DLL mod manager is not initialized.";
                return false;
            }
            manager = activeManager;
            IList? activeEntries = RequiredField(manager.GetType(), "_loaded").GetValue(manager) as IList;
            if (activeEntries == null)
            {
                error = "Couldn't inspect Railroader's loaded DLL mods.";
                return false;
            }
            loaded = activeEntries;

            for (int i = 0; i < loaded.Count; i++)
            {
                object record = loaded[i];
                Type type = record.GetType();
                if (!string.Equals((string)RequiredField(type, "PackIdentifier").GetValue(record),
                    identifier, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                entries.Add(new Entry
                {
                    Index = i,
                    Record = record,
                    AssemblyPath = (string)RequiredField(type, "AssemblyPath").GetValue(record),
                    Instance = (IModEntryPoint)RequiredField(type, "EntryPoint").GetValue(record)
                });
            }
            if (entries.Count == 0)
            {
                error = "This mod is not currently loaded as a native DLL.";
                return false;
            }
            Entry firstEntry = entries[0];
            if (entries.Any(e => e.AssemblyPath != firstEntry.AssemblyPath ||
                !ReferenceEquals(e.Instance.GetType().Assembly, firstEntry.Instance.GetType().Assembly)))
            {
                error = "This prototype only supports mods with a single entry-point DLL.";
                return false;
            }
            // Never replace a shared assembly used by another pack.
            Assembly original = entries[0].Instance.GetType().Assembly;
            foreach (object record in loaded)
            {
                if (string.Equals((string)RequiredField(record.GetType(), "PackIdentifier").GetValue(record),
                    identifier, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                IModEntryPoint entry = (IModEntryPoint)RequiredField(record.GetType(), "EntryPoint").GetValue(record);
                if (ReferenceEquals(entry.GetType().Assembly, original))
                {
                    error = "Another mod pack shares this DLL; reload is not safe.";
                    return false;
                }
            }
            return true;
        }

        private static IModContext CreateContext(object manager, string identifier)
        {
            IDictionary? packs = PacksField?.GetValue(AssetPackManager.Shared) as IDictionary;
            AssetPackManager.PackEntry? pack = packs?[identifier] as AssetPackManager.PackEntry;
            if (pack?.Store == null)
            {
                throw new InvalidOperationException("Could not find the mod's current pack directory.");
            }

            object resolver = RequiredField(manager.GetType(), "_resolveLoadedVersion").GetValue(manager);
            Type contextType = typeof(AssetPackManager).Assembly.GetType(
                "Game.Scripting.Modding.Managed.ModContext", throwOnError: true);
            ConstructorInfo? constructor = contextType.GetConstructor(
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                null, new[] { typeof(string), typeof(string), resolver.GetType() }, null);
            if (constructor == null)
            {
                throw new MissingMethodException("Railroader's ModContext constructor changed.");
            }
            return (IModContext)constructor.Invoke(new object[]
            {
                identifier, pack.Store.BasePath, resolver
            });
        }

        private static FieldInfo RequiredField(Type type, string name)
        {
            return AccessTools.Field(type, name) ??
                throw new MissingFieldException(type.FullName, name);
        }

        private static bool HasOptIn(Assembly assembly)
        {
            return assembly.GetCustomAttributes(typeof(AssemblyMetadataAttribute), false)
                .OfType<AssemblyMetadataAttribute>()
                .Any(a => a.Key == MetadataKey &&
                    string.Equals(a.Value, "true", StringComparison.OrdinalIgnoreCase));
        }

        private static Exception Unwrap(Exception ex)
        {
            return ex is TargetInvocationException invocation && invocation.InnerException != null
                ? invocation.InnerException : ex;
        }

        private static bool SafeCall(Action action)
        {
            try
            {
                action();
                return true;
            }
            catch (Exception ex)
            {
                Loader.LogError("Hot reload cleanup error: " + ex);
                return false;
            }
        }
    }
}
