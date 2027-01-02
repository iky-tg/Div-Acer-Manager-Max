#!/usr/bin/env python3
# Pauses the 80% charge limit during a battery calibration, which has to charge the battery fully, and remembers the day
# of the last calibration that went to its end.
#
# The daemon does it, so that the limit comes back with the window closed, or after a reboot during the calibration.

import glob
import logging
import os
import time
from threading import Lock, Thread
from typing import Optional

log = logging.getLogger("DAMXDaemon")

MARKER = "/var/lib/damx/battery-limit-paused"  # exists while the limit is paused
PROGRESS = "/var/lib/damx/calibration-progress"  # exists during a calibration: "started", then "drained"
LAST = "/var/lib/damx/last-calibration"  # a day such as 2027-01-02
BATTERY_LEVELS = "/sys/class/power_supply/BAT*/capacity"

# The driver also reads 0 after a reboot in the middle of a calibration. It only went to its end if the battery was seen
# empty, then full.
DRAINED_LEVEL = 15
CHARGED_LEVEL = 95
CHECK_INTERVAL = 30  # seconds. Not less: each read queries the firmware


class BatteryCalibration:
    def __init__(self, calibration_path: str, limiter_path: str, marker: str = MARKER,
                 progress: str = PROGRESS, last: str = LAST, battery_levels: str = BATTERY_LEVELS):
        self.calibration_path = calibration_path
        self.limiter_path = limiter_path
        self.marker = marker
        self.progress = progress
        self.last = last
        self.battery_levels = battery_levels
        self.lock = Lock()

    @staticmethod
    def _read(path: str) -> int:
        with open(path) as f:
            return int(f.read())

    @staticmethod
    def _write(path: str, value: int) -> None:
        with open(path, "w") as f:
            f.write(str(value))

    def _battery_level(self) -> Optional[int]:
        for path in sorted(glob.glob(self.battery_levels)):
            return self._read(path)
        return None

    def _set_progress(self, step: str) -> None:
        os.makedirs(os.path.dirname(self.progress), exist_ok=True)
        with open(self.progress, "w") as f:
            f.write(step)

    def _forget_progress(self) -> None:
        if os.path.exists(self.progress):
            os.remove(self.progress)

    def _follow(self, running: bool) -> None:
        with open(self.progress) as f:
            drained = f.read().strip() == "drained"
        level = self._battery_level()
        if running:
            if not drained and level is not None and level <= DRAINED_LEVEL:
                self._set_progress("drained")
            return
        if drained and level is not None and level >= CHARGED_LEVEL:
            with open(self.last, "w") as f:
                f.write(time.strftime("%Y-%m-%d\n"))
            log.info("Battery calibration complete")
        else:
            log.info(f"Battery calibration interrupted (battery at {level}%)")
        self._forget_progress()

    def last_calibration(self) -> str:
        """The day of the last complete calibration, or "" if none was seen."""
        try:
            with open(self.last) as f:
                return f.read().strip()
        except OSError:
            return ""

    def _pause_limit(self) -> None:
        if self._read(self.limiter_path) != 1:
            return
        # Marked first: if the daemon stops here, the limit still comes back
        os.makedirs(os.path.dirname(self.marker), exist_ok=True)
        with open(self.marker, "w"):
            pass
        self._write(self.limiter_path, 0)
        log.info("Battery limit paused for the calibration")

    def _restore_limit(self) -> None:
        if not os.path.exists(self.marker):
            return
        self._write(self.limiter_path, 1)
        os.remove(self.marker)
        log.info("Battery limit restored after the calibration")

    def set_calibration(self, enabled: bool) -> None:
        with self.lock:
            if not enabled:
                self._write(self.calibration_path, 0)
                self._forget_progress()
                self._restore_limit()
                return
            self._pause_limit()
            try:
                self._write(self.calibration_path, 1)
            except OSError:
                self._restore_limit()
                raise
            self._set_progress("started")

    def set_limit(self, enabled: bool) -> None:
        """The user's choice, which wins over the limit to restore."""
        with self.lock:
            self._write(self.limiter_path, int(enabled))
            if os.path.exists(self.marker):
                os.remove(self.marker)

    def check(self) -> None:
        """Follow the calibration, and restore the limit if it is over."""
        with self.lock:
            followed = os.path.exists(self.progress)
            if not followed and not os.path.exists(self.marker):
                return
            running = self._read(self.calibration_path) != 0
            if not running:
                self._restore_limit()
            if followed:
                self._follow(running)

    def run(self) -> None:
        failing = False
        while True:
            try:
                self.check()
                failing = False
            except (OSError, ValueError) as e:
                if not failing:  # not at every check
                    log.warning(f"Could not follow the battery calibration: {e}")
                failing = True
            time.sleep(CHECK_INTERVAL)

    def start(self) -> None:
        Thread(target=self.run, daemon=True).start()
