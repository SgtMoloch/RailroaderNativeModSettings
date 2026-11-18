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
                    case "choice": type = typeof(string); break;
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
                if (kind == "choice")
                {
                    if (!(entry["options"] is JArray options) || options.Count == 0)
                    {
                        throw new FormatException("Choice '" + key + "' requires a non-empty options array.");
                    }
                    var choices = new List<SettingChoice>();
                    var seen = new HashSet<string>(StringComparer.Ordinal);
                    foreach (JToken option in options)
                    {
                        string? value;
                        string? caption;
                        if (option.Type == JTokenType.String)
                        {
                            value = option.Value<string>();
                            caption = value;
                        }
                        else if (option is JObject named &&
                                 named["value"]?.Type == JTokenType.String &&
                                 named["label"]?.Type == JTokenType.String)
                        {
                            value = named.Value<string>("value");
                            caption = named.Value<string>("label");
                        }
                        else
                        {
                            throw new FormatException("Choice '" + key + "': each option must be a string or {value, label}.");
                        }
                        if (string.IsNullOrWhiteSpace(value) || string.IsNullOrWhiteSpace(caption) || !seen.Add(value))
                        {
                            throw new FormatException("Choice '" + key + "': option values must be unique and nonempty.");
                        }
                        choices.Add(new SettingChoice(value, caption));
                    }
                    field.Choices = choices;
                }
                else if (entry["options"] != null)
                {
                    throw new FormatException("Options are only supported for choice settings: " + key);
                }

                field.DependsOnConditions = ReadConditions(entry["dependsOn"], key, "dependsOn");
                field.ConflictsWithConditions = ReadConditions(entry["conflictsWith"], key, "conflictsWith");
                if (field.DependsOnConditions.Count > 0 || field.ConflictsWithConditions.Count > 0)
                {
                    // Conditional choices need a safe fallback. Saved selections are preserved.
                    if (kind != "bool" && kind != "choice")
                    {
                        throw new FormatException("Setting '" + key + "': conditions require bool or choice type.");
                    }
                    if (kind == "choice")
                    {
                        if (entry["disabledValue"]?.Type != JTokenType.String)
                        {
                            throw new FormatException("Choice '" + key + "' with conditions requires disabledValue.");
                        }
                        field.DisabledChoiceValue = entry.Value<string>("disabledValue");
                        if (!field.Choices!.Any(c => c.Value == field.DisabledChoiceValue))
                        {
                            throw new FormatException("Choice '" + key + "': disabledValue must match an option.");
                        }
                    }
                }
                else if (entry["disabledValue"] != null)
                {
                    throw new FormatException("disabledValue is only used by conditional choice settings: " + key);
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

            // Check local references now. Cross-mod references resolve at runtime.
            var byKey = fields.ToDictionary(f => f.Name, StringComparer.Ordinal);
            foreach (SettingField field in fields)
            {
                foreach (SettingCondition condition in field.DependsOnConditions.Concat(field.ConflictsWithConditions))
                {
                    ValidateLocalCondition(field, condition, byKey);
                }
            }
            foreach (SettingField field in fields)
            {
                Visit(field, byKey, new HashSet<string>(StringComparer.Ordinal),
                    new HashSet<string>(StringComparer.Ordinal));
            }

            Fields = fields.OrderBy(f => f.Metadata.Order).ToArray();
            Defaults = defaults;
        }

        private static IReadOnlyList<SettingCondition> ReadConditions(JToken? token, string key, string name)
        {
            if (token == null)
            {
                return Array.Empty<SettingCondition>();
            }
            if (token is JArray entries)
            {
                if (entries.Count == 0)
                {
                    throw new FormatException("Setting '" + key + "': " + name + " cannot be an empty array.");
                }
                return entries.Select(entry => ReadCondition(entry, key, name)).ToArray();
            }
            // The original single-condition form remains supported.
            return new[] { ReadCondition(token, key, name) };
        }

        private static SettingCondition ReadCondition(JToken token, string key, string name)
        {
            if (name == "dependsOn" && token.Type == JTokenType.String)
            {
                string? local = token.Value<string>();
                if (string.IsNullOrWhiteSpace(local))
                {
                    throw new FormatException("Setting '" + key + "': empty dependsOn key.");
                }
                return new SettingCondition(null, local, null, false, false);
            }
            if (!(token is JObject entry) || entry.Properties().Any(prop =>
                prop.Name != "mod" && prop.Name != "setting" &&
                prop.Name != "equals" && prop.Name != "notEquals"))
            {
                throw new FormatException("Setting '" + key + "': " + name +
                    " must contain mod, setting, and optionally equals or notEquals.");
            }
            JToken? mod = entry["mod"];
            JToken? setting = entry["setting"];
            JToken? equals = entry["equals"];
            JToken? notEquals = entry["notEquals"];
            if ((equals != null && notEquals != null) ||
                !HasValidConditionTarget(mod, setting) ||
                !HasValidComparison(setting, equals ?? notEquals))
            {
                throw new FormatException("Setting '" + key + "': invalid " + name + " condition.");
            }
            JToken? comparison = equals ?? notEquals;
            return new SettingCondition(mod?.Value<string>(), setting?.Value<string>(),
                ReadExpectedValue(comparison), comparison != null, notEquals != null);
        }

        private static bool HasValidConditionTarget(JToken? mod, JToken? setting)
        {
            if (mod == null && setting == null)
            {
                return false;
            }
            if (mod != null && (mod.Type != JTokenType.String ||
                !IsValidModIdentifier(mod.Value<string>() ?? "")))
            {
                return false;
            }
            if (setting != null && (setting.Type != JTokenType.String ||
                string.IsNullOrWhiteSpace(setting.Value<string>()) ||
                (mod == null && !IsValidKey(setting.Value<string>() ?? ""))))
            {
                return false;
            }
            return true;
        }

        private static bool HasValidComparison(JToken? setting, JToken? comparison)
        {
            if (comparison == null)
            {
                return true;
            }
            return setting != null && (comparison.Type == JTokenType.Boolean ||
                comparison.Type == JTokenType.String || comparison.Type == JTokenType.Integer ||
                comparison.Type == JTokenType.Float);
        }

        private static object? ReadExpectedValue(JToken? comparison)
        {
            if (comparison == null)
            {
                return null;
            }
            switch (comparison.Type)
            {
                case JTokenType.Boolean: return comparison.Value<bool>();
                case JTokenType.String: return comparison.Value<string>();
                case JTokenType.Integer: return comparison.Value<long>();
                case JTokenType.Float: return comparison.Value<double>();
                default: throw new ArgumentException("Unsupported comparison value.", nameof(comparison));
            }
        }

        private static void ValidateLocalCondition(SettingField child, SettingCondition condition,
            IReadOnlyDictionary<string, SettingField> fields)
        {
            if (condition.Mod != null || condition.Setting == null)
            {
                return;
            }
            if (!fields.TryGetValue(condition.Setting, out SettingField? parent))
            {
                throw new FormatException("Setting '" + child.Name + "' references unknown local setting '" + condition.Setting + "'.");
            }
            if (!condition.HasExpected && parent.ValueType != typeof(bool))
            {
                throw new FormatException("Setting '" + child.Name + "' needs equals or notEquals for non-boolean setting '" + parent.Name + "'.");
            }
            if (condition.HasExpected && !IsComparable(parent, condition.Expected))
            {
                throw new FormatException("Setting '" + child.Name + "' has an invalid comparison value for '" + parent.Name + "'.");
            }
        }

        internal static bool IsComparable(SettingField field, object? expected)
        {
            if (field.ValueType == typeof(bool)) return expected is bool;
            if (field.Choices != null) return expected is string text &&
                field.Choices.Any(choice => choice.Value == text);
            if (field.ValueType == typeof(string)) return expected is string;
            if (field.ValueType.IsEnum) return expected is string enumText &&
                Enum.GetNames(field.ValueType).Any(name =>
                    string.Equals(name, enumText, StringComparison.OrdinalIgnoreCase));
            if (field.ValueType == typeof(int) || field.ValueType == typeof(float) ||
                field.ValueType == typeof(double)) return expected is long || expected is double;
            return false;
        }

        private static void Visit(SettingField field,
            IReadOnlyDictionary<string, SettingField> fields, HashSet<string> visiting,
            HashSet<string> complete)
        {
            if (complete.Contains(field.Name))
            {
                return;
            }
            if (!visiting.Add(field.Name))
            {
                throw new FormatException("Circular condition involving '" + field.Name + "'.");
            }
            foreach (SettingCondition condition in field.DependsOnConditions.Concat(field.ConflictsWithConditions))
            {
                if (condition.Setting != null && condition.Mod == null)
                {
                    Visit(fields[condition.Setting], fields, visiting, complete);
                }
            }
            visiting.Remove(field.Name);
            complete.Add(field.Name);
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
