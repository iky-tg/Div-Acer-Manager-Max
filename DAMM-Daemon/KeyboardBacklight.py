#!/usr/bin/env python3
# Switches the keyboard backlight off, always or on battery, or on during a time slot only.
#
# Needs the keyboard_brightness file of linuwu_sense. The light is only changed when a rule starts or stops applying,
# so the Fn keys keep working in between. While the time slot rule applies, the 30 second timeout of the firmware is
# paused: it would switch the light off during the slot.

import json
import logging
import os
import time
from threading import Event, Lock, Thread
from typing import Dict, Optional

log = logging.getLogger("DAMXDaemon")

CONFIG = "/var/lib/damx/keyboard-backlight.json"  # not in /etc/damx, which updates delete
CHECK_INTERVAL = 5  # seconds
RESUME_GAP = 2  # seconds of suspend after which the firmware may have switched the light back on
FULL_BRIGHTNESS = 100

DEFAULTS = {
    "always_off": False,
    "off_on_battery": False,
    "on_in_slot": False,  # and off the rest of the time
    "slot_start": "20:00",
    "slot_end": "08:00",
}


def minutes(value: str) -> int:
    """Minutes since midnight of "HH:MM"."""
    parsed = time.strptime(value, "%H:%M")
    return parsed.tm_hour * 60 + parsed.tm_min


def in_slot(start: str, end: str, now: int) -> bool:
    """Whether now (minutes since midnight) is in the slot, which may run past midnight. Same start and end: never."""
    first, last = minutes(start), minutes(end)
    if first <= last:
        return first <= now < last
    return now >= first or now < last


def suspended_time() -> float:
    """Seconds spent in suspend since boot."""
    return time.clock_gettime(time.CLOCK_BOOTTIME) - time.clock_gettime(time.CLOCK_MONOTONIC)


class KeyboardBacklight:
    def __init__(self, brightness_path: str, timeout_path: str, is_ac_connected, config: str = CONFIG):
        self.brightness_path = brightness_path
        self.timeout_path = timeout_path
        self.is_ac_connected = is_ac_connected
        self.config = config
        self.lock = Lock()
        self.changed = Event()
        self.on_battery = False
        self.suspended = suspended_time()
        self.applied = None  # what the rules wanted at the last check: (_wanted(), _slot_applies())
        self.rules = dict(DEFAULTS)
        # Brightness to come back to, while the light is off because of a rule. Saved, to survive a reboot.
        self.restore: Optional[int] = None
        self.timeout_paused = False  # the user has the timeout on, but the time slot rule switched it off
        self._load()

    def _load(self) -> None:
        try:
            with open(self.config) as f:
                saved = json.load(f)
            self.rules = self._checked(saved["rules"])
            self.restore = None if saved["restore"] is None else int(saved["restore"])
            self.timeout_paused = bool(saved.get("timeout_paused", False))
        except FileNotFoundError:
            pass
        except (OSError, ValueError, KeyError, TypeError) as e:
            log.warning(f"Ignoring the saved keyboard backlight settings: {e}")

    def _save(self) -> None:
        os.makedirs(os.path.dirname(self.config), exist_ok=True)
        temporary = self.config + ".new"
        with open(temporary, "w") as f:
            json.dump({"rules": self.rules, "restore": self.restore, "timeout_paused": self.timeout_paused}, f)
        os.replace(temporary, self.config)

    @staticmethod
    def _checked(values: Dict) -> Dict:
        rules = {}
        for name, default in DEFAULTS.items():
            value = values.get(name, default)
            if type(value) is not type(default):
                raise ValueError(f"Invalid value for {name}: {value!r}")
            if isinstance(value, str):
                total = minutes(value)
                value = f"{total // 60:02d}:{total % 60:02d}"
            rules[name] = value
        return rules

    def status(self) -> Dict:
        with self.lock:
            return dict(self.rules)

    def set_rules(self, values: Dict) -> Dict:
        """Change some or all rules, and return them all. The light follows at once."""
        with self.lock:
            previous = self.rules
            self.rules = self._checked({**previous, **values})
            try:
                self._save()
            except OSError:
                self.rules = previous
                raise
            rules = dict(self.rules)
        self.changed.set()
        return rules

    def _update_power_source(self) -> None:
        ac = self.is_ac_connected()
        if ac is not None:  # else keep the last known power source
            self.on_battery = not ac

    def _off_applies(self) -> bool:
        return self.rules["always_off"] or (self.rules["off_on_battery"] and self.on_battery)

    def _slot_applies(self) -> bool:
        """Whether the light follows the time slot. The two "off" rules win."""
        rules = self.rules
        return rules["on_in_slot"] and rules["slot_start"] != rules["slot_end"] and not self._off_applies()

    def _wanted(self) -> Optional[bool]:
        """Whether the rules want the light on, or None when they leave it alone."""
        if self._off_applies():
            return False
        if not self._slot_applies():
            return None
        time.tzset()  # follow a change of time zone
        now = time.localtime()
        return in_slot(self.rules["slot_start"], self.rules["slot_end"], now.tm_hour * 60 + now.tm_min)

    @staticmethod
    def _read(path: str) -> int:
        with open(path) as f:
            return int(f.read())

    @staticmethod
    def _write(path: str, value: int) -> None:
        with open(path, "w") as f:
            f.write(str(value))

    def timeout(self) -> bool:
        """Whether the user has the timeout on, even if it is paused now."""
        with self.lock:
            return self.timeout_paused or self._read(self.timeout_path) == 1

    def set_timeout(self, enabled: bool) -> None:
        """Switch the timeout on or off, or remember it for when the time slot rule no longer applies."""
        with self.lock:
            if self._slot_applies():
                self._write(self.timeout_path, 0)
                self.timeout_paused = enabled
                self._save()
            else:
                self._write(self.timeout_path, int(enabled))

    def _pause_timeout(self) -> None:
        if self._read(self.timeout_path) == 1:
            self.timeout_paused = True
            self._save()
            self._write(self.timeout_path, 0)
            log.info("Keyboard backlight timeout paused by the time slot")

    def _resume_timeout(self) -> None:
        if self.timeout_paused:
            self._write(self.timeout_path, 1)
            self.timeout_paused = False
            self._save()
            log.info("Keyboard backlight timeout back on")

    def _switch_off(self) -> None:
        brightness = self._read(self.brightness_path)
        if brightness > 0:
            # Saved first: if the daemon stops here, the light can still come back
            self.restore = brightness
            self._save()
            self._write(self.brightness_path, 0)
            log.info(f"Keyboard backlight switched off (was {brightness})")

    def _switch_on(self, wanted: Optional[bool]) -> None:
        # Without a rule that wants the light on, only undo what a rule switched off
        brightness = self.restore or (FULL_BRIGHTNESS if wanted else None)
        if brightness is None:
            return
        if self._read(self.brightness_path) == 0:
            self._write(self.brightness_path, brightness)
            log.info(f"Keyboard backlight switched on ({brightness})")
        if self.restore is not None:
            self.restore = None
            self._save()

    def check(self) -> None:
        with self.lock:
            suspended = suspended_time()
            resumed = suspended - self.suspended > RESUME_GAP
            self._update_power_source()
            wanted = self._wanted()
            state = (wanted, self._slot_applies())
            if state != self.applied or (resumed and wanted is not None):
                if self._slot_applies():
                    self._pause_timeout()
                else:
                    self._resume_timeout()
                if wanted is False:
                    self._switch_off()
                else:
                    self._switch_on(wanted)
            # Only once it worked, so that a failure is tried again
            self.applied = state
            self.suspended = suspended

    def run(self) -> None:
        failing = False
        while True:
            self.changed.clear()
            try:
                self.check()
                failing = False
            except (OSError, ValueError) as e:
                if not failing:  # not at every check
                    log.warning(f"Could not set the keyboard backlight: {e}")
                failing = True
            self.changed.wait(CHECK_INTERVAL)

    def start(self) -> None:
        Thread(target=self.run, daemon=True).start()
