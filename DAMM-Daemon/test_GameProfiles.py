#!/usr/bin/env python3
# Tests for GameProfiles.py. No root needed: python3 test_GameProfiles.py
import os
import tempfile
import unittest
from unittest import mock

import GameProfiles
from GameProfiles import AutoProfile

LEVELS = GameProfiles.AUTO_LEVELS["ac"]


class FakeManager:
    """A laptop whose driver keeps one profile per power source."""

    def __init__(self):
        self.profile = "balanced"
        self.fans = ("0", "0")
        self.on_ac = True
        self.other = "low-power"
        self.writes = []

    def plug(self, on_ac):
        if on_ac != self.on_ac:
            self.on_ac = on_ac
            self.profile, self.other = self.other, self.profile

    def get_thermal_profile(self):
        return self.profile

    def get_thermal_profile_choices(self):
        return GameProfiles.PROFILES

    def set_thermal_profile(self, profile):
        if not self.on_ac and profile not in ("low-power", "balanced"):
            return False
        if profile in ("quiet", "low-power"):
            self.fans = ("0", "0")
        self.profile = profile
        self.writes.append(profile)
        return True

    def get_fan_speed(self):
        return self.fans

    def set_fan_speed(self, cpu, gpu):
        self.fans = (str(cpu), str(gpu))
        return True


class GameProfilesTest(unittest.TestCase):
    def setUp(self):
        self.folder = tempfile.mkdtemp()
        self.manager = FakeManager()
        self.now = 1000.0
        self.games = {}
        self.fps = None
        p = mock.patch.object(GameProfiles, "frame_rate", lambda home, game: self.fps)
        p.start()
        self.addCleanup(p.stop)
        self.restart()

    def restart(self):
        self.service = GameProfiles.GameProfiles(
            self.manager, lambda: self.manager.on_ac, os.path.join(self.folder, "damx", "games.json"))
        self.service._running = lambda: {g: "/home" for g in self.games if g in self.service.games}

    def wait(self, seconds=6):
        for _ in range(int(seconds // 3)):
            self.now += 3
            self.service.check(self.now)

    def start(self, game, choice=None):
        if choice:
            self.service.set(game, choice)
        self.games[game] = 1
        self.wait()

    def close(self, game):
        del self.games[game]
        self.wait()

    def test_switches_and_comes_back(self):
        self.start("Race", "performance")
        self.assertEqual(self.manager.profile, "performance")
        self.close("Race")
        self.assertEqual(self.manager.profile, "balanced")
        self.assertEqual(self.manager.writes, ["performance", "balanced"])

    def test_other_games_change_nothing(self):
        self.service.set("Race", "performance")
        self.start("Chess")
        self.assertEqual(self.manager.writes, [])

    def test_game_that_restarts_itself(self):
        self.start("Race", "performance")
        del self.games["Race"]
        self.wait(3)
        self.games["Race"] = 1
        self.wait()
        self.assertEqual(self.manager.writes, ["performance"])

    def test_profile_changed_by_hand_is_kept(self):
        self.start("Race", "performance")
        self.manager.profile = "quiet"
        self.wait(30)
        self.close("Race")
        self.assertEqual(self.manager.profile, "quiet")
        self.start("Race")
        self.assertEqual(self.manager.profile, "performance")
        self.close("Race")
        self.assertEqual(self.manager.profile, "quiet")

    def test_choice_changed_during_the_game(self):
        self.start("Race", "performance")
        self.service.set("Race", "quiet")
        self.wait()
        self.assertEqual(self.manager.profile, "quiet")
        self.service.set("Race", None)
        self.wait()
        self.assertEqual(self.manager.profile, "balanced")

    def test_choice_equal_to_the_current_profile(self):
        self.start("Race", "performance")
        self.service.set("Race", "balanced")
        self.wait(30)
        self.close("Race")
        self.assertEqual(self.manager.profile, "balanced")

    def test_two_games(self):
        self.start("Race", "balanced-performance")
        self.start("Space", "performance")
        self.assertEqual(self.manager.profile, "performance")
        self.close("Space")
        self.assertEqual(self.manager.profile, "balanced-performance")
        self.close("Race")
        self.assertEqual(self.manager.profile, "balanced")

    def test_daemon_restarted_during_the_game(self):
        self.start("Race", "performance")
        self.restart()
        self.wait()
        self.assertEqual(self.manager.profile, "performance")
        self.close("Race")
        self.assertEqual(self.manager.profile, "balanced")

    def test_reboot_during_the_game(self):
        self.start("Race", "performance")
        self.games.clear()
        self.restart()
        self.wait()
        self.assertEqual(self.manager.profile, "balanced")

    def test_unplugged_and_plugged_in_during_the_game(self):
        self.start("Race", "performance")
        self.manager.plug(False)
        self.wait(30)
        self.assertEqual(self.manager.profile, "low-power")
        self.manager.plug(True)
        self.wait(30)
        self.assertEqual(self.manager.profile, "performance")
        self.close("Race")
        self.assertEqual(self.manager.profile, "balanced")

    def test_replaced_while_unplugged(self):
        # The GUI selects Balanced when unplugged, and the driver may bring it back on AC
        self.start("Race", "performance")
        self.manager.plug(False)
        self.manager.other = "balanced"
        self.wait(30)
        self.manager.plug(True)
        self.wait(30)
        self.assertEqual(self.manager.profile, "performance")

    def test_closed_on_battery(self):
        self.start("Race", "performance")
        self.manager.plug(False)
        self.wait(30)
        self.close("Race")
        self.assertEqual(self.manager.profile, "low-power")
        self.manager.plug(True)
        self.wait(30)
        self.assertEqual(self.manager.profile, "balanced")

    def test_strong_profile_on_battery(self):
        self.manager.plug(False)
        self.start("Race", "performance")
        self.assertEqual(self.manager.writes, [])

    def test_fans_come_back(self):
        self.manager.fans = ("100", "100")
        self.start("Chess", "quiet")
        self.assertEqual(self.manager.fans, ("0", "0"))
        self.close("Chess")
        self.assertEqual(self.manager.fans, ("100", "100"))

    def test_waits_while_handlers_disagree(self):
        self.manager.profile = "custom"
        self.start("Race", "performance")
        self.assertEqual(self.manager.writes, [])
        self.manager.profile = "balanced"
        self.wait()
        self.close("Race")
        self.assertEqual(self.manager.profile, "balanced")

    def test_refused_profile_is_not_retried(self):
        self.manager.set_thermal_profile = mock.Mock(return_value=False)
        self.start("Race", "performance")
        self.wait(30)
        self.manager.set_thermal_profile.assert_called_once()

    def test_invalid_choices(self):
        for game, choice in (("Race", "warp"), ("", "auto"), (None, "auto"), ("a\nb", "auto"), ("Race", 3)):
            with self.assertRaises(ValueError):
                self.service.set(game, choice)
        with self.assertRaises(ValueError):
            for i in range(1000):
                self.service.set(f"Game {i}", "auto")

    def test_damaged_file(self):
        self.service.set("Race", "auto")
        with open(self.service.config, "w") as f:
            f.write('{"games": []}')
        self.restart()
        self.assertEqual(self.service.get(), {})

    def test_auto_is_remembered(self):
        self.fps = (40, 60)
        real_set = self.manager.set_thermal_profile

        def faster(profile):
            self.fps = (60 if profile in ("balanced-performance", "performance") else 40, 60)
            return real_set(profile)
        self.manager.set_thermal_profile = faster
        self.start("Race", "auto")
        self.assertEqual(self.manager.profile, "balanced")
        self.wait(600)
        self.assertEqual(self.manager.profile, "balanced-performance")
        self.close("Race")
        self.assertEqual(self.manager.profile, "balanced")
        self.restart()
        self.start("Race")
        self.assertEqual(self.manager.profile, "balanced-performance")


class AutoProfileTest(unittest.TestCase):
    def play(self, rates, limit=60, minutes=60, start=None):
        """Plays with these frame rates per profile. Returns the last profile and every one used."""
        auto = AutoProfile(LEVELS, start, 0)
        used = [auto.profile]
        for now in range(0, minutes * 60, 3):
            auto.add(now, (min(limit, rates[auto.level]), limit))
            if auto.profile != used[-1]:
                used.append(auto.profile)
        return auto.profile, used

    def test_light_game_goes_quiet(self):
        self.assertEqual(self.play([90, 100, 110, 120]), ("quiet", ["balanced", "quiet"]))

    def test_heavy_game_goes_up_as_needed(self):
        self.assertEqual(self.play([30, 40, 60, 70], minutes=25), ("balanced-performance", ["balanced", "balanced-performance"]))
        self.assertEqual(self.play([30, 40, 50, 60], minutes=25)[0], "performance")

    def test_useless_power_is_given_back(self):
        # For example a game that the processor or vertical sync holds back
        self.assertEqual(self.play([45, 45, 45, 46], minutes=25), ("balanced", ["balanced", "balanced-performance", "balanced"]))

    def test_too_weak_profile_is_left(self):
        profile, used = self.play([40, 60, 70, 80], minutes=25)
        self.assertEqual((profile, used), ("balanced", ["balanced", "quiet", "balanced"]))

    def test_few_changes_in_three_hours(self):
        for rates in ([40, 60, 70, 80], [30, 40, 60, 70], [45, 45, 45, 46], [20, 30, 40, 50]):
            self.assertLessEqual(len(self.play(rates, minutes=180)[1]), 16, rates)

    def test_loading_screens_and_pauses(self):
        auto = AutoProfile(LEVELS, "balanced", 0)
        for now in range(0, 3600, 3):
            sample = None if now % 300 < 60 else (20 if now % 600 < 120 else 60, 60)
            auto.add(now, sample)
            self.assertIn(auto.profile, ("balanced", "quiet"))


class ReadingTest(unittest.TestCase):
    def setUp(self):
        self.home = tempfile.mkdtemp()
        self.games = os.path.join(self.home, ".local/share/battery-fps-limiter/games")
        os.makedirs(self.games)
        os.makedirs(os.path.join(self.home, ".config"))

    def state(self, text, conf=""):
        for path, value in ((os.path.join(self.games, "Race"), text),
                            (os.path.join(self.home, ".config/battery-fps-limiter.conf"), conf)):
            with open(path, "w") as f:
                f.write(value)
        return GameProfiles.frame_rate(self.home, "Race")

    def test_frame_rate(self):
        self.assertEqual(self.state("47 50\n"), (47, 50))
        self.assertEqual(self.state("47 -1\n"), (47, 60))
        self.assertEqual(self.state("47\n", "global=50\n"), (47, 50))
        self.assertEqual(self.state("47\n", "global=50\ngame:Race=90\n"), (47, 90))
        self.assertEqual(self.state("47\n", "global=0\n"), (47, 60))
        for text in ("", "x\n", "0\n"):
            self.assertIsNone(self.state(text))

    def test_old_or_strange_files(self):
        self.state("47\n")
        path = os.path.join(self.games, "Race")
        os.utime(path, (1, 1))
        self.assertIsNone(GameProfiles.frame_rate(self.home, "Race"))
        os.remove(path)
        os.symlink("/etc/hostname", path)
        self.assertIsNone(GameProfiles.frame_rate(self.home, "Race"))
        os.remove(path)
        os.mkfifo(path)
        self.assertIsNone(GameProfiles.frame_rate(self.home, "Race"))

    def test_running(self):
        proc = tempfile.mkdtemp()

        def process(pid, command, exe, layer=True):
            path = os.path.join(proc, str(pid))
            os.mkdir(path)
            with open(os.path.join(path, "cmdline"), "wb") as f:
                f.write(b"\0".join(a.encode() for a in command) + b"\0")
            os.symlink(exe, os.path.join(path, "exe"))
            with open(os.path.join(path, "maps"), "w") as f:
                f.write("7f00 r-xp 0 08:01 1 /usr/lib/libc.so.6\n")
                if layer:
                    f.write("7f01 r-xp 0 08:01 2 /home/a/.local/share/battery-fps-limiter/battery-fps-limiter-64.so\n")
        process(10, ["python3", "proton", "run", "/games/Launcher.exe"], "/usr/bin/python3", layer=False)
        process(11, ["Z:\\games\\Flight Sim.EXE", "-x"], "/proton/wine64-preloader")
        process(12, ["./X-Plane-x86_64"], "/games/X-Plane-x86_64")
        process(13, ["/games/Other"], "/games/Other")
        service = GameProfiles.GameProfiles(None, None, os.path.join(self.home, "none"), proc)
        service.games = dict.fromkeys(("Launcher", "Flight Sim", "X-Plane-x86_64"), "auto")
        self.assertEqual(set(service._running()), {"Flight Sim", "X-Plane-x86_64"})


if __name__ == "__main__":
    unittest.main()
