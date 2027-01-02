#!/usr/bin/env python3
# Tests for BatteryCalibration.py. No root needed: python3 test_BatteryCalibration.py
import os
import tempfile
import time
import unittest
from unittest import mock

from BatteryCalibration import BatteryCalibration


class LimitTest(unittest.TestCase):
    def setUp(self):
        folder = tempfile.mkdtemp()
        self.calibration = os.path.join(folder, "calibration")
        self.limiter = os.path.join(folder, "limiter")
        self.marker = os.path.join(folder, "state", "paused")
        self.progress = os.path.join(folder, "state", "progress")
        self.last = os.path.join(folder, "state", "last")
        self.level = os.path.join(folder, "capacity")
        self.battery = self.new_daemon()
        self.write(self.level, 60)
        self.write(self.calibration, 0)
        self.write(self.limiter, 1)

    def new_daemon(self):
        return BatteryCalibration(self.calibration, self.limiter, self.marker, self.progress, self.last, self.level)

    def go_through(self, *levels):
        for level in levels:
            self.write(self.level, level)
            self.battery.check()

    @staticmethod
    def write(path, value):
        with open(path, "w") as f:
            f.write(f"{value}\n")

    def state(self):
        values = []
        for path in (self.calibration, self.limiter):
            with open(path) as f:
                values.append(int(f.read()))
        return tuple(values)

    def test_paused_then_restored_at_the_end(self):
        self.battery.set_calibration(True)
        self.battery.check()
        self.assertEqual(self.state(), (1, 0))
        self.write(self.calibration, 0)  # the driver, at the end
        self.battery.check()
        self.assertEqual(self.state(), (0, 1))

    def test_restored_by_stop(self):
        self.battery.set_calibration(True)
        self.battery.set_calibration(False)
        self.assertEqual(self.state(), (0, 1))

    def test_left_off(self):
        self.write(self.limiter, 0)
        self.battery.set_calibration(True)
        self.battery.set_calibration(False)
        self.battery.check()
        self.assertEqual(self.state(), (0, 0))

    def test_restored_after_a_reboot(self):
        self.battery.set_calibration(True)
        self.write(self.calibration, 0)
        self.new_daemon().check()
        self.assertEqual(self.state(), (0, 1))

    def test_user_choice_wins(self):
        self.battery.set_calibration(True)
        self.battery.set_limit(False)
        self.write(self.calibration, 0)
        self.battery.check()
        self.assertEqual(self.state(), (0, 0))

    def test_started_twice(self):
        self.battery.set_calibration(True)
        self.battery.set_calibration(True)
        self.battery.set_calibration(False)
        self.assertEqual(self.state(), (0, 1))

    def test_restored_if_the_start_fails(self):
        write = BatteryCalibration._write

        def refuse(path, value):
            if path == self.calibration:
                raise OSError("refused")
            write(path, value)

        with mock.patch.object(BatteryCalibration, "_write", side_effect=refuse):
            with self.assertRaises(OSError):
                self.battery.set_calibration(True)
        self.assertEqual(self.state(), (0, 1))

    def test_day_of_a_complete_calibration(self):
        self.assertEqual(self.battery.last_calibration(), "")
        self.battery.set_calibration(True)
        self.go_through(100, 50, 3, 40)
        self.battery = self.new_daemon()  # DAMX updated in the meantime
        self.go_through(100)
        self.assertEqual(self.battery.last_calibration(), "")
        self.write(self.calibration, 0)
        self.battery.check()
        self.assertEqual(self.battery.last_calibration(), time.strftime("%Y-%m-%d"))

    def test_day_kept_when_stopped(self):
        self.battery.set_calibration(True)
        self.write(self.last, "2027-01-02")
        self.go_through(100, 3, 100)
        self.battery.set_calibration(False)
        self.battery.check()
        self.assertEqual(self.battery.last_calibration(), "2027-01-02")

    def test_no_day_after_a_reboot_in_the_middle(self):
        for levels in ((100,), (100, 3, 40)):
            self.battery.set_calibration(True)
            self.go_through(*levels)
            self.write(self.calibration, 0)
            self.battery.check()
            self.go_through(100)
            self.assertEqual(self.battery.last_calibration(), "")

    def test_day_without_a_charge_limit(self):
        self.write(self.limiter, 0)
        self.battery.set_calibration(True)
        self.go_through(100, 3, 100)
        self.write(self.calibration, 0)
        self.battery.check()
        self.assertEqual(self.battery.last_calibration(), time.strftime("%Y-%m-%d"))


if __name__ == "__main__":
    unittest.main()
