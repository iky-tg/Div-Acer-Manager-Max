#!/usr/bin/env python3
# Pauses the 80% charge limit during a battery calibration, which has to charge the battery fully.
#
# The daemon does it, so that the limit comes back with the window closed, or after a reboot during the calibration.

import logging
import os
import time
from threading import Lock, Thread

log = logging.getLogger("DAMXDaemon")

MARKER = "/var/lib/damx/battery-limit-paused"  # exists while the limit is paused
CHECK_INTERVAL = 30  # seconds. Not less: each read queries the firmware


class BatteryCalibration:
    def __init__(self, calibration_path: str, limiter_path: str, marker: str = MARKER):
        self.calibration_path = calibration_path
        self.limiter_path = limiter_path
        self.marker = marker
        self.lock = Lock()

    @staticmethod
    def _read(path: str) -> int:
        with open(path) as f:
            return int(f.read())

    @staticmethod
    def _write(path: str, value: int) -> None:
        with open(path, "w") as f:
            f.write(str(value))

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
                self._restore_limit()
                return
            self._pause_limit()
            try:
                self._write(self.calibration_path, 1)
            except OSError:
                self._restore_limit()
                raise

    def set_limit(self, enabled: bool) -> None:
        """The user's choice, which wins over the limit to restore."""
        with self.lock:
            self._write(self.limiter_path, int(enabled))
            if os.path.exists(self.marker):
                os.remove(self.marker)

    def check(self) -> None:
        """Restore the limit if the calibration is over."""
        with self.lock:
            if os.path.exists(self.marker) and self._read(self.calibration_path) == 0:
                self._restore_limit()

    def run(self) -> None:
        failing = False
        while True:
            try:
                self.check()
                failing = False
            except (OSError, ValueError) as e:
                if not failing:  # not at every check
                    log.warning(f"Could not restore the battery limit: {e}")
                failing = True
            time.sleep(CHECK_INTERVAL)

    def start(self) -> None:
        Thread(target=self.run, daemon=True).start()
