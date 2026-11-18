using System;
using System.Linq;
using Game;
using Game.Scripting;
using Game.Scripting.Modding;
using HarmonyLib;
using Relay;
using Relay.Native;

namespace RailroaderModSettings
{
    // Read-only settings API for pack-scoped Relay scripts.
    [HarmonyPatch(typeof(ScriptInterpreterFactory), nameof(ScriptInterpreterFactory.CreatePackScopedBuilder))]
    internal static class RelaySettingsBridge
    {
        private static readonly NativeModule Module = CreateModule();

        [HarmonyPostfix]
        private static void OnCreateBuilder(IInterpreterBuilderFluent __result)
        {
            __result.RegisterNamedModule(Module);
        }

        private static NativeModule CreateModule()
        {
            return new NativeModule("modsettings")
                .DefineFunction("packId", 0, args => Value.String(GetCurrentPackId()))
                .DefineFunction("has", 1, args =>
                {
                    string key = RequireKey(args[0]);
                    return Value.Bool(FindField(GetCurrentPackId(), key) != null);
                })
                // Map composition scripts run for every enabled pack. Limit their data
                // to the map definition that is actually active (map, layer or patch).
                .DefineFunction("mapIsApplied", 1, args =>
                {
                    string identifier = RequireMapIdentifier(args[0]);

                    bool applied = string.Equals(
                        ActiveMapDefinition.Identifier, identifier, StringComparison.Ordinal);

                    if (!applied)
                    {
                        applied = ActiveMapDefinition.MapLayerIdentifiers.Contains(
                            identifier, StringComparer.Ordinal);
                    }

                    if (!applied)
                    {
                        applied = ActiveMapDefinition.AppliedPatchIdentifiers.Contains(
                            identifier, StringComparer.Ordinal);
                    }

                    return Value.Bool(applied);
                })
                .DefineFunction("read", 1, args =>
                {
                    string key = RequireKey(args[0]);
                    string packId = GetCurrentPackId();
                    SettingsRegistration? registration = SettingsRegistry.Get(packId);
                    SettingField? field = registration?.Fields.FirstOrDefault(f =>
                        string.Equals(f.Name, key, StringComparison.Ordinal));
                    if (field == null || registration == null)
                    {
                        throw new InvalidOperationException("No setting '" + key + "' registered for " + packId + ".");
                    }

                    object? raw = registration.ReadRelayValue(field);
                    if (raw is bool boolean) return Value.Bool(boolean);
                    if (raw is int integer) return Value.Integer(integer);
                    if (raw is float single) return Value.Float(single);
                    if (raw is double number) return Value.Float((float)number);
                    if (raw is string text) return Value.String(text);
                    if (raw == null) return Value.Null();
                    throw new NotSupportedException("Relay get() does not support the type of '" + key + "'.");
                });
        }

        private static string RequireKey(Value key)
        {
            if (key.Type != Relay.ValueType.String || string.IsNullOrWhiteSpace(key.AsString()))
            {
                throw new ArgumentException("A setting key must be a non-empty string.");
            }
            return key.AsString();
        }

        private static string RequireMapIdentifier(Value identifier)
        {
            if (identifier.Type != Relay.ValueType.String
                || string.IsNullOrWhiteSpace(identifier.AsString()))
            {
                throw new ArgumentException("A map definition identifier must be a non-empty string.");
            }

            return identifier.AsString();
        }

        private static string GetCurrentPackId()
        {
            if (!Interpreter.CurrentCallContext.ContextData.TryGetValue("assetPackIdentifier", out object? value)
                || !(value is string id) || string.IsNullOrWhiteSpace(id))
            {
                throw new InvalidOperationException("modsettings requires a pack-scoped Relay script.");
            }
            return id;
        }

        private static SettingField? FindField(string packId, string key)
        {
            return SettingsRegistry.Get(packId)?.Fields.FirstOrDefault(f =>
                string.Equals(f.Name, key, StringComparison.Ordinal));
        }
    }
}
