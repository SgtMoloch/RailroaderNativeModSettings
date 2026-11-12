// Safe smoke test: prints the current saved settings, does not alter the map.
import modsettings
import log

func modifyMap(map) {
    log.info("Mod Settings Relay pack: " + modsettings.packId())
    if modsettings.has("enable_branch") {
        if modsettings.get("enable_branch") {
            log.info("Mod Settings Relay branch: ON")
        } else {
            log.info("Mod Settings Relay branch: OFF")
        }
    } else {
        log.error("Mod Settings Relay cannot find enable_branch")
    }

    if modsettings.get("enable_yard") {
        log.info("Mod Settings Relay yard: ON")
    } else {
        log.info("Mod Settings Relay yard: OFF")
    }
}
