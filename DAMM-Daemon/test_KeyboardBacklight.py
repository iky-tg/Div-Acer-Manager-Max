#!/usr/bin/env python3
# Tests for KeyboardBacklight.py. No root needed: python3 test_KeyboardBacklight.py
import os
import tempfile
import time
import unittest
from unittest import mock

import KeyboardBacklight
from KeyboardBacklight import in_slot


class SlotTest(unittest.TestCase):
    def test_same_day(self):
        self.assertFalse(in_slot("08:00", "20:00", 7 * 60 + 59))
        self.assertTrue(in_slot("08:00", "20:00", 8 * 60))
        self.assertFalse(in_slot("08:00", "20:00", 20 * 60))

    def test_past_midnight(self):
        self.assertTrue(in_slot("22:00", "07:00", 23 * 60))
        self.assertTrue(in_slot("22:00", "07:00", 0))
        self.assertFalse(in_slot("22:00", "07:00", 7 * 60))

    def test_empty(self):
        self.assertFalse(in_slot("08:00", "08:00", 8 * 60))


class RulesTest(unittest.TestCase):
    def setUp(self):
        folder = tempfile.mkdtemp()
        self.path = os.path.join(folder, "keyboard_brightness")
        self.timeout_path = os.path.join(folder, "backlight_timeout")
        self.config = os.path.join(folder, "state", "backlight.json")
        self.ac = True
        self.light(75)
        self.timeout(0)
        self.keyboard = self.daemon()

    def daemon(self):
        return KeyboardBacklight.KeyboardBacklight(self.path, self.timeout_path, lambda: self.ac, self.config)

    def file(self, path, value):
        if value is None:
            with open(path) as f:
                return int(f.read())
        with open(path, "w") as f:
            f.write(str(value))

    def light(self, value=None):
        return self.file(self.path, value)

    def timeout(self, value=None):
        return self.file(self.timeout_path, value)

    def set(self, **rules):
        self.keyboard.set_rules(rules)
        self.keyboard.check()

    def test_no_rule_changes_nothing(self):
        self.keyboard.check()
        self.assertEqual(self.light(), 75)
        self.assertFalse(os.path.exists(self.config))

    def test_always_off_and_back(self):
        self.set(always_off=True)
        self.assertEqual(self.light(), 0)
        self.set(always_off=False)
        self.assertEqual(self.light(), 75)

    def test_battery(self):
        self.set(off_on_battery=True)
        self.assertEqual(self.light(), 75)
        self.ac = False
        self.keyboard.check()
        self.assertEqual(self.light(), 0)
        self.ac = None  # unknown for a moment
        self.keyboard.check()
        self.assertEqual(self.light(), 0)
        self.ac = True
        self.keyboard.check()
        self.assertEqual(self.light(), 75)

    def at(self, hour, **rules):
        now = time.struct_time((2026, 1, 1, hour, 0, 0, 0, 1, 0))
        with mock.patch.object(time, "localtime", return_value=now):
            self.set(**rules)
        return self.light()

    def test_slot(self):
        self.assertEqual(self.at(12, on_in_slot=True, slot_start="22:00", slot_end="07:00"), 0)
        for hour, expected in ((21, 0), (22, 75), (3, 75), (7, 0)):
            self.assertEqual(self.at(hour), expected, hour)
        self.assertEqual(self.at(12, on_in_slot=False), 75)

    def test_slot_switches_on_a_light_that_was_off(self):
        self.light(0)
        self.assertEqual(self.at(12, on_in_slot=True, slot_start="22:00", slot_end="07:00"), 0)
        self.assertEqual(self.at(22), 100)

    def test_off_rules_win_over_the_slot(self):
        self.assertEqual(self.at(23, on_in_slot=True, slot_start="22:00", slot_end="07:00"), 75)
        self.assertEqual(self.at(23, always_off=True), 0)
        self.assertEqual(self.at(23, always_off=False), 75)
        self.ac = False
        self.assertEqual(self.at(23, off_on_battery=True), 0)

    def test_empty_slot_is_ignored(self):
        self.assertEqual(self.at(12, on_in_slot=True, slot_start="08:00", slot_end="08:00"), 75)

    def test_slot_pauses_the_timeout(self):
        self.timeout(1)
        self.set(on_in_slot=True)
        self.assertEqual(self.timeout(), 0)
        self.assertTrue(self.keyboard.timeout())  # still the user's choice

        self.keyboard = self.daemon()  # reboot, with a firmware that forgets
        self.timeout(1)
        self.keyboard.check()
        self.assertEqual(self.timeout(), 0)

        self.ac = False  # the slot is ignored on battery with this rule
        self.set(off_on_battery=True)
        self.assertEqual(self.timeout(), 1)
        self.ac = True
        self.keyboard.check()
        self.assertEqual(self.timeout(), 0)
        self.set(on_in_slot=False)
        self.assertEqual(self.timeout(), 1)

    def test_timeout_slot(self):
        self.keyboard.set_timeout(True)
        self.at(12, timeout_off_in_slot=True, timeout_slot_start="22:00", timeout_slot_end="07:00")
        for hour, expected in ((12, 1), (22, 0), (3, 0), (7, 1)):
            self.at(hour)
            self.assertEqual(self.timeout(), expected, hour)
        self.assertEqual(self.light(), 75)  # the light itself is left alone
        self.light(25)
        self.at(22)
        self.assertEqual(self.light(), 25)
        self.assertTrue(self.keyboard.timeout())
        self.at(22, timeout_off_in_slot=False)
        self.assertEqual(self.timeout(), 1)

    def test_always_off_pauses_the_timeout(self):
        self.keyboard.set_timeout(True)
        self.set(always_off=True)
        self.assertEqual(self.timeout(), 0)
        self.assertTrue(self.keyboard.timeout())
        self.set(always_off=False)
        self.assertEqual(self.timeout(), 1)

    def test_timeout_is_kept_after_a_reboot(self):
        for choice in (True, False):
            self.keyboard.set_timeout(choice)
            self.timeout(int(not choice))
            self.keyboard = self.daemon()
            self.keyboard.check()
            self.assertEqual(self.timeout(), int(choice))

    def test_settings_of_the_previous_version(self):
        self.set(on_in_slot=True)
        rules = '{"always_off": true, "on_in_slot": false}'
        with open(self.config, "w") as f:
            f.write('{"rules": %s, "restore": 50, "timeout_paused": true}' % rules)
        self.keyboard = self.daemon()
        self.assertTrue(self.keyboard.status()["always_off"])
        self.assertTrue(self.keyboard.timeout())

    def test_slot_leaves_a_timeout_that_was_off(self):
        self.set(on_in_slot=True)
        self.set(on_in_slot=False)
        self.assertEqual(self.timeout(), 0)

    def test_timeout_changed_during_the_slot_rule(self):
        self.set(on_in_slot=True)
        self.keyboard.set_timeout(True)
        self.assertEqual(self.timeout(), 0)
        self.set(on_in_slot=False)
        self.assertEqual(self.timeout(), 1)
        self.keyboard.set_timeout(False)
        self.assertEqual(self.timeout(), 0)

    def test_one_rule_left_keeps_it_off(self):
        self.ac = False
        self.set(always_off=True, off_on_battery=True)
        self.set(always_off=False)
        self.assertEqual(self.light(), 0)

    def test_fn_keys_win_until_the_next_change(self):
        self.set(always_off=True)
        self.light(25)
        self.keyboard.check()
        self.assertEqual(self.light(), 25)
        self.set(always_off=False)
        self.assertEqual(self.light(), 25)

    def test_already_off_stays_off(self):
        self.light(0)
        self.set(always_off=True)
        self.set(always_off=False)
        self.assertEqual(self.light(), 0)

    def test_the_pulse_of_the_driver_is_not_a_brightness(self):
        self.set(always_off=True)
        self.light(1)
        self.keyboard = self.daemon()
        self.keyboard.check()
        self.assertEqual(self.light(), 0)
        self.light(1)
        self.set(always_off=False)
        self.assertEqual(self.light(), 75)

    def test_after_a_reboot(self):
        self.set(always_off=True)
        self.light(100)  # switched on by the firmware at power-on
        self.keyboard = self.daemon()
        self.keyboard.check()
        self.assertEqual(self.light(), 0)

        self.keyboard = self.daemon()  # still off this time
        self.keyboard.check()
        self.set(always_off=False)
        self.assertEqual(self.light(), 75)  # the brightness chosen before, not the one of the firmware

    def test_after_suspend(self):
        self.set(always_off=True)
        self.light(50)
        with mock.patch.object(KeyboardBacklight, "suspended_time", return_value=self.keyboard.suspended + 60):
            self.keyboard.check()
            self.assertEqual(self.light(), 0)

    def test_failure_is_tried_again(self):
        self.keyboard.set_rules({"always_off": True})
        with mock.patch.object(self.keyboard, "_write", side_effect=OSError):
            self.assertRaises(OSError, self.keyboard.check)
        self.keyboard.check()
        self.assertEqual(self.light(), 0)

    def test_invalid_rules_are_refused(self):
        for rules in ({"slot_start": "25:00"}, {"slot_end": 8}, {"always_off": "yes"}):
            self.assertRaises(ValueError, self.keyboard.set_rules, rules)
        self.assertEqual(self.keyboard.status(), KeyboardBacklight.DEFAULTS)

    def test_damaged_file(self):
        self.set(always_off=True)
        for content in ("{", "[]", "{}"):
            with open(self.config, "w") as f:
                f.write(content)
            self.assertEqual(self.daemon().status(), KeyboardBacklight.DEFAULTS)


if __name__ == "__main__":
    unittest.main()
