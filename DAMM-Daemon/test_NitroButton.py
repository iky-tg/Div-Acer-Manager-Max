import os
import tempfile
import unittest

import NitroButton


class NitroButtonTest(unittest.TestCase):
    def setUp(self):
        self.dir = tempfile.TemporaryDirectory()
        self.addCleanup(self.dir.cleanup)
        self.config = os.path.join(self.dir.name, "nitro_key.conf")

    def write(self, text):
        with open(self.config, "w") as f:
            f.write(text)

    def test_not_configured(self):
        self.assertEqual(NitroButton.status(self.config), {"configured": False, "enabled": False})
        with self.assertRaises(ValueError):
            NitroButton.set_enabled(True, self.config)
        self.assertFalse(os.path.exists(self.config))

    def test_off_and_on_keep_the_button(self):
        for button in ("NITRO_HID_REPORT=0481ff\n", "NITRO_KEY=425\n"):
            self.write(button)
            self.assertTrue(NitroButton.status(self.config)["enabled"])
            for _ in range(2):
                self.assertEqual(NitroButton.set_enabled(False, self.config),
                                 {"configured": True, "enabled": False})
            with open(self.config) as f:
                self.assertEqual(f.read(), button + "NITRO_DISABLED=1\n")
            self.assertTrue(NitroButton.set_enabled(True, self.config)["enabled"])
            with open(self.config) as f:
                self.assertEqual(f.read(), button)


if __name__ == "__main__":
    unittest.main()
