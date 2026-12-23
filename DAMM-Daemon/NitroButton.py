"""The NitroSense / PredatorSense button that opens DAMX.

setup.sh captures the button into CONFIG, and nitro-key-detection.sh waits for
it. Switching it off only adds a line there, which that script reads at each
press: the captured button is kept, and the service does not have to restart
(a DAMX window opened with the button runs inside that service).
"""

import os

CONFIG = "/etc/damx/nitro_key.conf"
DISABLED = "NITRO_DISABLED=1"


def status(config=CONFIG):
    """{"configured": ..., "enabled": ...}"""
    try:
        with open(config) as f:
            lines = f.read().split()
    except OSError:
        return {"configured": False, "enabled": False}
    configured = any(line.startswith(("NITRO_KEY=", "NITRO_HID_REPORT=")) for line in lines)
    return {"configured": configured, "enabled": configured and DISABLED not in lines}


def set_enabled(enabled, config=CONFIG):
    """Switch the button on or off, and return the new status."""
    if not status(config)["configured"]:
        raise ValueError("The button is not set up. Open Manage DAMX to set it up.")
    with open(config) as f:
        lines = [line for line in f.read().splitlines() if line != DISABLED]
    if not enabled:
        lines.append(DISABLED)
    temporary = config + ".new"
    with open(temporary, "w") as f:
        f.write("\n".join(lines) + "\n")
    os.chmod(temporary, 0o644)
    os.replace(temporary, config)
    return status(config)
