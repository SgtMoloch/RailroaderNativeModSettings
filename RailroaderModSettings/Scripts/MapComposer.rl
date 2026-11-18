import modsettings

// Shared Map Composer module, exported by sgtmoloch/mod-settings.
// The caller supplies pack-local file loading and effective setting reads.
// Only explicitly configured ID arrays append; other arrays replace normally.

// Preserve null-valued removals until the final map merge. Dictionary.merge()
// would consume them while composing against an initially empty dictionary.
func mapComposerOverlay(target, patch) {
    for key in patch.keys() {
        var value = patch[key]
        if value is Dictionary && target.has(key) && target[key] is Dictionary {
            mapComposerOverlay(target[key], value)
        } else {
            target.add(key, value)
        }
    }
}

func mapComposerAppendById(target, additions) {
    for item in additions {
        var index = -1
        if item is Dictionary && item.has("Id") {
            for i in 0..<target.count {
                var old = target[i]
                if old is Dictionary && old.has("Id") && old["Id"] == item["Id"] {
                    index = i
                    break
                }
            }
        }
        if index >= 0 {
            target[index] = item
        } else {
            target.add(item)
        }
    }
}

func mapComposerSpanValid(span, segments) {
    if !(span is Array) || span.count < 2 { return false }
    for endpoint in span {
        if !(endpoint is String) { return false }
        var fields = endpoint.split("|")
        if fields.count < 3 || !segments.has(fields[0]) { return false }
    }
    return true
}

// Only inspect industries supplied by this pack's composed patch. Other mods'
// industries and spans remain outside this utility's responsibility.
func mapComposerPruneSpans(data, patch) {
    if !patch.has("ops") || !(patch["ops"] is Dictionary) { return }
    var opsPatch = patch["ops"]
    if !opsPatch.has("areas") || !(opsPatch["areas"] is Dictionary) { return }
    if !data.has("ops") || !(data["ops"] is Dictionary) { return }
    if !data["ops"].has("areas") || !(data["ops"]["areas"] is Dictionary) { return }
    if !data.has("graph") || !(data["graph"] is Dictionary) { return }
    if !data["graph"].has("segments") || !(data["graph"]["segments"] is Dictionary) { return }

    var segments = data["graph"]["segments"]
    var areas = data["ops"]["areas"]
    for areaId in opsPatch["areas"].keys() {
        if !areas.has(areaId) { continue }
        var area = areas[areaId]
        var sourceArea = opsPatch["areas"][areaId]
        if !(area is Dictionary) || !(sourceArea is Dictionary) { continue }
        if !sourceArea.has("industries") || !(sourceArea["industries"] is Dictionary) { continue }
        if !area.has("industries") || !(area["industries"] is Dictionary) { continue }
        for industryId in sourceArea["industries"].keys() {
            if !area["industries"].has(industryId) { continue }
            var industry = area["industries"][industryId]
            if !(industry is Dictionary) { continue }
            if !industry.has("trackSpans") || !(industry["trackSpans"] is Dictionary) { continue }
            var spans = industry["trackSpans"]
            for spanId in spans.keys() {
                if !mapComposerSpanValid(spans[spanId], segments) {
                    spans.remove(spanId)
                }
            }
            if !industry.has("components") || !(industry["components"] is Dictionary) { continue }
            var components = industry["components"]
            var removedComponents = []
            for componentId in components.keys() {
                var component = components[componentId]
                if !(component is Dictionary) { continue }

                // Only remove a component if pruning makes its existing track
                // spans unusable. Leave already-empty or spanless definitions
                // alone so we do not hide unrelated authoring mistakes.
                var hadTrackSpans = false
                if component.has("trackSpans") && component["trackSpans"] is Array {
                    hadTrackSpans = component["trackSpans"].count > 0
                }

                // Teleport loaders additionally use inputSpans/outputSpans.
                for property in ["trackSpans", "inputSpans", "outputSpans"] {
                    if !component.has(property) || !(component[property] is Array) { continue }
                    var kept = []
                    for spanId in component[property] {
                        if spans.has(spanId) { kept.add(spanId) }
                    }
                    component[property] = kept
                }

                // Railroader warns about non-formulaic industry components
                // with no track spans. If an optional track is disabled, the
                // matching component should be absent instead of unusable.
                var isFormulaic = component.has("kind") && component["kind"] == "FormulaicIndustryComponent"
                if hadTrackSpans && !isFormulaic && component["trackSpans"].count == 0 {
                    removedComponents.add(componentId)
                }
            }
            // Do not modify the dictionary while iterating its keys.
            for componentId in removedComponents {
                components.remove(componentId)
            }
        }
    }
}

// A "when" list uses AND semantics. Conditions support equals or oneOf;
// without either comparison the setting must be a bool.
// Dependencies and conflicts are resolved by Mod Settings before readSetting.
func mapComposerSelected(feature, readSetting) {
    if !feature.has("when") { return true }
    var conditions = feature["when"]
    if !(conditions is Array) { throw "MapComposer: feature.when must be an array" }
    for condition in conditions {
        if !(condition is Dictionary) || !condition.has("setting") || !(condition["setting"] is String) {
            throw "MapComposer: each condition needs a setting key"
        }
        var current = readSetting(condition["setting"])
        if condition.has("equals") && condition.has("oneOf") {
            throw "MapComposer: condition cannot combine equals and oneOf"
        }
        if condition.has("oneOf") {
            var values = condition["oneOf"]
            if !(values is Array) || values.count == 0 {
                throw "MapComposer: condition.oneOf must be a non-empty array"
            }
            var matches = false
            for value in values {
                if !(value is String) { throw "MapComposer: condition.oneOf values must be strings" }
                if current == value { matches = true }
            }
            if !matches { return false }
        } else if condition.has("equals") {
            if current != condition["equals"] { return false }
        } else {
            if !(current is Bool) { throw "MapComposer: non-boolean setting needs equals or oneOf" }
            if !current { return false }
        }
    }
    return true
}

// compose(map, manifest, loadFile, readSetting)
// loadFile(path): callback in the owning mod, e.g. (path) => json.load(path)
// readSetting(key): callback in the owning mod, e.g. (key) => modsettings.read(key)
// JSON paths are never resolved against the Mod Settings pack.
export func compose(map, manifest, loadFile, readSetting) {
    if !(manifest is Dictionary) || !manifest.has("schemaVersion") || manifest["schemaVersion"] != 1 {
        throw "MapComposer: invalid MapComposition.json schemaVersion"
    }
    // 0.6.3 executes every enabled Data.rl on every map, even when its native
    // patch was not selected. Only compose against the intended Map definition.
    // Old schema-v1 manifests without mapDefinition retain 0.4.0 behavior.
    if manifest.has("mapDefinition") {
        var definition = manifest["mapDefinition"]
        if !(definition is String) || definition == "" {
            throw "MapComposer: mapDefinition must be a non-empty map identifier"
        }
        if !modsettings.mapIsApplied(definition) { return }
    }

    if !manifest.has("base") || !(manifest["base"] is String) {
        throw "MapComposer: missing base JSON file path"
    }
    if !manifest.has("features") || !(manifest["features"] is Array) {
        throw "MapComposer: features must be an array"
    }
    var appendSections = []
    if manifest.has("appendSections") { appendSections = manifest["appendSections"] }
    if !(appendSections is Array) { throw "MapComposer: appendSections must be an array" }
    for section in appendSections {
        if !(section is Array) || section.count != 2 || !(section[0] is String) || !(section[1] is String) {
            throw "MapComposer: appendSections entries must be [section, property]"
        }
    }

    var files = [manifest["base"]]
    for feature in manifest["features"] {
        if !(feature is Dictionary) || !feature.has("file") || !(feature["file"] is String) {
            throw "MapComposer: feature missing file"
        }
        if mapComposerSelected(feature, readSetting) { files.add(feature["file"]) }
    }

    var pruneSpans = true
    if manifest.has("pruneSpans") {
        if !(manifest["pruneSpans"] is Bool) { throw "MapComposer: pruneSpans must be a bool" }
        pruneSpans = manifest["pruneSpans"]
    }
    var combined = {}
    var additions = []
    for file in files {
        var part = loadFile(file).deepCopy()
        if !(part is Dictionary) { throw "MapComposer: expected JSON object in \(file)" }
        for section in appendSections {
            var top = section[0]
            var prop = section[1]
            if part.has(top) && part[top] is Dictionary && part[top].has(prop) {
                var entries = part[top].remove(prop)
                if !(entries is Array) { throw "MapComposer: expected array in \(file): \(top)#\(prop)" }
                additions.add([top, prop, entries])
            }
        }
        mapComposerOverlay(combined, part)
    }

    // One map transaction: normal JSON merge-patch semantics, plus opted-in
    // ID arrays and conservative cleanup of this pack's industry references.
    map.modify((data) => {
        data.merge(combined)
        for addition in additions {
            var top = addition[0]
            var prop = addition[1]
            if !data.has(top) { data.add(top, {}) }
            if !(data[top] is Dictionary) { throw "MapComposer: expected object: \(top)" }
            if !data[top].has(prop) { data[top].add(prop, []) }
            if !(data[top][prop] is Array) { throw "MapComposer: expected array: \(top)#\(prop)" }
            mapComposerAppendById(data[top][prop], addition[2])
        }
        if pruneSpans { mapComposerPruneSpans(data, combined) }
    })
}
