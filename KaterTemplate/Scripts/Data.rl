// Template only: copy into Kater's actual map pack and use real patch files.
// Requires Modules/BranchLine.json and Modules/ExtraYard.json to exist.
import json
import modsettings

func modifyMap(map) {
    if modsettings.get("enable_branch") {
        map.merge(json.load("Modules/BranchLine.json"))
    }
    if modsettings.get("enable_yard") {
        map.merge(json.load("Modules/ExtraYard.json"))
    }
}
