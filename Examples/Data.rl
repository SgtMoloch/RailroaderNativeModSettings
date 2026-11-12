// DEV SMOKE TEST ONLY. Copy to the framework's asset pack as Scripts/Data.rl.
// Checks the default FrameworkPreferences.ToggleWindow registration.
// No map data is changed.
import modsettings
import log

func modifyDefinitions(context) {
    log.info("Relay bridge pack: " + modsettings.packId())
    if modsettings.has("ToggleWindow") {
        log.info("Relay bridge sees framework settings")
    } else {
        log.error("Relay bridge cannot see FrameworkPreferences.ToggleWindow")
    }
}
