using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace RailroaderModSettings
{
    // Settings declared by a Relay asset pack; uses the same SettingField UI contract as C# mods.
    internal sealed class RelaySettingsSchema
    {
        internal bool IsMapMod { get; }
        internal IReadOnlyList<SettingField> Fields { get; }
        internal IReadOnlyDictionary<string, object?> Defaults { get; }

        internal RelaySettingsSchema(string json)
        {
            JObject root = JObject.Parse(json);
            if (root.Value<int?>("schemaVersion") != 1)
            {
                throw new FormatException("ModSettings.json requires schemaVersion: 1.");
            }
            JToken? mapMod = root["mapMod"];
            if (mapMod != null && mapMod.Type != JTokenType.Boolean)
            {
                throw new FormatException("ModSettings.json mapMod must be true or false.");
            }
            IsMapMod = mapMod?.Value<bool>() ?? false;
            if (!(root["settings"] is JArray entries))
            {
                throw new FormatException("ModSettings.json requires a settings array.");
            }

            var fields = new List<SettingField>();
            var defaults = new Dictionary<string, object?>(StringComparer.Ordinal);
            foreach (JToken token in entries)
            {
                if (!(token is JObject entry))
                {
                    throw new FormatException("Every setting must be a JSON object.");
                }
                string key = entry.Value<string>("key") ?? "";
                string label = entry.Value<string>("label") ?? "";
                string kind = (entry.Value<string>("type") ?? "").ToLowerInvariant();
                if (!IsValidKey(key) || string.IsNullOrWhiteSpace(label))
                {
                    throw new FormatException("Each setting requires a non-empty label and a simple key (letters, digits, _, -). Key: " + key);
                }
                if (defaults.ContainsKey(key))
                {
                    throw new FormatException("Duplicate setting key: " + key);
                }

                Type type;
                ModSettingAttribute metadata;
                switch (kind)
                {
                    case "bool": type = typeof(bool); break;
                    case "int": type = typeof(int); break;
                    case "float": type = typeof(float); break;
                    case "string": type = typeof(string); break;
                    case "color": type = typeof(string); break;
                    default: throw new FormatException("Unsupported setting type '" + kind + "' for " + key);
                }
                metadata = kind == "color" ? new ModColorAttribute(label) : new ModSettingAttribute(label);
                metadata.Section = entry.Value<string>("section") ?? "";
                metadata.Tooltip = entry.Value<string>("tooltip") ?? "";
                metadata.HostOnly = entry.Value<bool?>("hostOnly") ?? false;
                metadata.RequiresReload = entry.Value<bool?>("requiresReload") ?? false;
                metadata.Order = entry.Value<int?>("order") ?? 0;
                metadata.Min = ReadNumber(entry, "min");
                metadata.Max = ReadNumber(entry, "max");
                metadata.Step = ReadNumber(entry, "step");
                metadata.Precision = entry.Value<int?>("precision") ?? -1;

                if (metadata.Precision < -1 || metadata.Precision > 8 ||
                    (!double.IsNaN(metadata.Min) && !double.IsNaN(metadata.Max) && metadata.Min > metadata.Max) ||
                    (!double.IsNaN(metadata.Step) && metadata.Step <= 0))
                {
                    throw new FormatException("Invalid range, step or precision for " + key);
                }
                if (kind != "int" && kind != "float" &&
                    (!double.IsNaN(metadata.Min) || !double.IsNaN(metadata.Max) || !double.IsNaN(metadata.Step)))
                {
                    throw new FormatException("Numeric range metadata requires int or float: " + key);
                }
                if (kind == "int" &&
                    ((!double.IsNaN(metadata.Min) && metadata.Min != Math.Truncate(metadata.Min)) ||
                     (!double.IsNaN(metadata.Max) && metadata.Max != Math.Truncate(metadata.Max)) ||
                     (!double.IsNaN(metadata.Step) && metadata.Step != Math.Truncate(metadata.Step))))
                {
                    throw new FormatException("Integer range metadata must be whole numbers: " + key);
                }

                var field = new SettingField(key, type, metadata);
                JToken? dependency = entry["dependsOn"];
                if (dependency != null)
                {
                    if (kind != "bool")
                    {
                        throw new FormatException("Setting '" + key + "': dependsOn requires a boolean setting.");
                    }
                    if (dependency.Type == JTokenType.String)
                    {
                        // Existing form: a boolean setting in this manifest.
                        field.DependsOn = dependency.Value<string>();
                    }
                    else if (dependency is JObject requirements)
                    {
                        // A mod identifier, a local setting, or both must be enabled.
                        if (requirements.Properties().Any(prop => prop.Name != "mod" && prop.Name != "setting"))
                        {
                            throw new FormatException("Setting '" + key + "': dependsOn supports only 'mod' and 'setting'.");
                        }
                        JToken? mod = requirements["mod"];
                        JToken? setting = requirements["setting"];
                        if ((mod == null && setting == null) ||
                            (mod != null && mod.Type != JTokenType.String) ||
                            (setting != null && setting.Type != JTokenType.String))
                        {
                            throw new FormatException("Setting '" + key + "': dependsOn requires a string 'mod' and/or 'setting'.");
                        }
                        field.DependsOnMod = mod?.Value<string>();
                        field.DependsOn = setting?.Value<string>();
                    }
                    else
                    {
                        throw new FormatException("Setting '" + key + "': dependsOn must be a setting key or an object.");
                    }
                    if (field.DependsOn != null && string.IsNullOrWhiteSpace(field.DependsOn))
                    {
                        throw new FormatException("Setting '" + key + "': dependsOn setting cannot be empty.");
                    }
                    if (field.DependsOnMod != null && !IsValidModIdentifier(field.DependsOnMod))
                    {
                        throw new FormatException("Setting '" + key + "': dependsOn mod must use author/mod-name format.");
                    }
                }
                JToken? declaredDefault = entry["default"];
                if (declaredDefault == null || !HasExpectedTokenType(declaredDefault, type))
                {
                    throw new FormatException("Setting '" + key + "' has a missing or incorrectly typed default.");
                }
                object? raw = declaredDefault.ToObject(type);
                if (!SettingsRegistration.TryConvert(field, raw, out object? validated, out string? error))
                {
                    throw new FormatException("Invalid default for '" + key + "': " + error);
                }
                defaults.Add(key, validated);
                fields.Add(field);
            }

            // Local dependencies refer to boolean settings in this same manifest.
            var byKey = fields.ToDictionary(f => f.Name, StringComparer.Ordinal);
            foreach (SettingField field in fields)
            {
                var visited = new HashSet<string>(StringComparer.Ordinal);
                SettingField current = field;
                while (current.DependsOn != null)
                {
                    if (!visited.Add(current.Name))
                    {
                        throw new FormatException("Circular dependsOn dependency involving '" + field.Name + "'.");
                    }
                    if (!byKey.TryGetValue(current.DependsOn, out SettingField? parent) ||
                        parent.ValueType != typeof(bool))
                    {
                        throw new FormatException("Setting '" + current.Name + "' depends on missing or non-boolean setting '" + current.DependsOn + "'.");
                    }
                    current = parent;
                }
            }

            Fields = fields.OrderBy(f => f.Metadata.Order).ToArray();
            Defaults = defaults;
        }

        internal static bool HasExpectedTokenType(JToken token, Type type)
        {
            if (type == typeof(bool)) return token.Type == JTokenType.Boolean;
            if (type == typeof(string)) return token.Type == JTokenType.String;
            if (type == typeof(int)) return token.Type == JTokenType.Integer;
            return token.Type == JTokenType.Integer || token.Type == JTokenType.Float;
        }

        private static double ReadNumber(JObject entry, string name)
        {
            JToken? token = entry[name];
            if (token == null) return double.NaN;
            if (token.Type != JTokenType.Integer && token.Type != JTokenType.Float)
            {
                throw new FormatException("Expected a numeric '" + name + "'.");
            }
            double value = token.Value<double>();
            if (double.IsNaN(value) || double.IsInfinity(value))
            {
                throw new FormatException("Non-finite '" + name + "' is not supported.");
            }
            return value;
        }

        private static bool IsValidModIdentifier(string identifier)
        {
            int slash = identifier.IndexOf('/');
            return slash > 0 && slash < identifier.Length - 1 &&
                slash == identifier.LastIndexOf('/') &&
                !identifier.Any(char.IsWhiteSpace);
        }

        private static bool IsValidKey(string key)
        {
            if (key.Length == 0 || key.Length > 80 ||
                !((key[0] >= 'a' && key[0] <= 'z') || (key[0] >= 'A' && key[0] <= 'Z') || key[0] == '_'))
            {
                return false;
            }
            return key.Skip(1).All(c => (c >= 'a' && c <= 'z') ||
                (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '_' || c == '-');
        }
    }
}
