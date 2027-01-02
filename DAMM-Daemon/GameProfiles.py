#!/usr/bin/env python3
# Switches to the thermal profile chosen for a game while it runs, then back to the previous one.
#
# The daemon does it, so that it also works with the window closed, and that the previous profile comes back after a
# crash of the game or a reboot. A game is a process that loaded the frame rate layer (FpsLayer/), under the same name.
#
# linuwu_sense keeps one profile per power source and swaps them when the charger is plugged in or out. So the profile
# to come back to is also kept per source: if a game is closed on battery, the one for AC is put back at the next plug in.

import json
import logging
import os
import pwd
import stat
import time
from threading import Lock, Thread
from typing import Dict, List, Optional, Tuple

log = logging.getLogger("DAMXDaemon")

CONFIG = "/var/lib/damx/game-profiles.json"  # not in /etc/damx, which updates delete
LAYER = b"/battery-fps-limiter-"  # in the path of both libraries, 64 and 32-bit
AUTO = "auto"
PROFILES = ["low-power", "quiet", "balanced", "balanced-performance", "performance"]  # from the weakest
AUTO_LEVELS = {
    "ac": ["quiet", "balanced", "balanced-performance", "performance"],
    "battery": ["low-power", "balanced"],  # the driver refuses the others
}
FANS_RESET = ("low-power", "quiet")  # the driver puts the fans back to automatic with these

START_DELAY = 8  # seconds. After ProfileRestore, which may put back the profile of a game at boot
CHECK_INTERVAL = 3  # seconds
MISSING_CHECKS = 2  # some games restart themselves
SOURCE_DELAY = 12  # seconds for the driver, ProfileSync and the GUI to follow a change of power source
MAX_SIZE = 3000  # of the games and their profiles in JSON: the GUI reads replies of 4096 bytes at most


class AutoProfile:
    """Finds the weakest profile that holds the frame rate limit. Keeps a stronger one only if it really helps."""

    TARGET = 60  # FPS, for a game without limit
    SETTLE = 20  # seconds ignored after a change of profile
    WINDOW = 60  # seconds per measurement
    SLOW_WINDOWS = 2  # before trying a stronger profile. One may be a loading screen
    GOOD_WINDOWS = 5  # before trying a weaker profile
    RETRY = 30 * 60  # seconds before trying again a profile that did not suit

    def __init__(self, levels: List[str], start: Optional[str], now: float):
        self.levels = levels
        self.level = levels.index(start if start in levels else "balanced" if "balanced" in levels else levels[0])
        self.blocked: Dict[int, float] = {}
        self.trial: Optional[Tuple[int, float]] = None  # the previous level, and its frame rate
        self.stable: Optional[str] = None  # the last profile worth starting with next time
        self._move(self.level, now)

    @property
    def profile(self) -> str:
        return self.levels[self.level]

    def _move(self, level: int, now: float) -> None:
        self.level = level
        self.slow = self.good = 0
        self._restart(now + self.SETTLE)

    def _restart(self, when: float) -> None:
        self.window_start = when
        self.samples: List[Tuple[int, int]] = []

    def _can_try(self, level: int, now: float) -> bool:
        return 0 <= level < len(self.levels) and now >= self.blocked.get(level, 0)

    def _try(self, level: int, average: float, now: float) -> None:
        if self._can_try(level, now):
            self.trial = (self.level, average)
            self._move(level, now)

    def add(self, now: float, sample: Optional[Tuple[int, int]]) -> None:
        """One measurement: (frame rate, limit), None if the game shows nothing for now."""
        if now < self.window_start:
            return
        if sample is None:
            self._restart(now)
            return
        self.samples.append(sample)
        if now - self.window_start < self.WINDOW:
            return
        average = sum(fps for fps, _ in self.samples) / len(self.samples)
        target = sum(limit for _, limit in self.samples) / len(self.samples)
        self._restart(now)
        self._decide(now, average, average >= target - max(2, target * 0.05))
        log.debug(f"Auto profile: {average:.0f} FPS for {target:.0f}, now {self.profile}")

    def _decide(self, now: float, average: float, enough: bool) -> None:
        if self.trial:
            (previous, before), self.trial = self.trial, None
            stronger = self.level > previous
            useful = average >= before * 1.05 if stronger else enough and average >= before * 0.95
            if not useful:
                self.blocked[self.level] = now + self.RETRY
                self._move(previous, now)
                return
            if stronger:
                self.blocked[previous] = now + self.RETRY

        if enough or not self._can_try(self.level + 1, now):
            self.stable = self.profile
        if enough:
            self.slow, self.good = 0, self.good + 1
            if self.good >= self.GOOD_WINDOWS:
                self._try(self.level - 1, average, now)
        else:
            self.slow, self.good = self.slow + 1, 0
            if self.slow >= self.SLOW_WINDOWS:
                self._try(self.level + 1, average, now)


def read_small(path: str) -> str:
    """Reads a file of the user, who may have put anything there: this runs as root."""
    fd = os.open(path, os.O_RDONLY | os.O_NOFOLLOW | os.O_NONBLOCK | os.O_CLOEXEC)
    with open(fd, encoding="utf-8", errors="replace") as f:
        if not stat.S_ISREG(os.fstat(fd).st_mode):
            raise OSError(f"{path} is not a file")
        return f.read(65536)


def frame_rate(home: str, game: str) -> Optional[Tuple[int, int]]:
    """(frame rate, limit) of a running game, as reported by the layer every 2 seconds."""
    path = os.path.join(home, ".local/share/battery-fps-limiter/games", game)
    try:
        if time.time() - os.lstat(path).st_mtime > 5:
            return None
        values = [int(v) for v in read_small(path).split()]
    except (OSError, ValueError):
        return None
    if not values or values[0] <= 0:
        return None
    limit = values[1] if len(values) > 1 else _fixed_limit(home, game)  # the second one is the automatic limit
    return values[0], limit if limit > 0 else AutoProfile.TARGET


def _fixed_limit(home: str, game: str) -> int:
    limits = {}
    try:
        for line in read_small(os.path.join(home, ".config/battery-fps-limiter.conf")).splitlines():
            key, _, value = line.rpartition("=")
            if value.isascii() and value.isdigit():
                limits[key] = int(value[:4])
    except OSError:
        pass
    return limits.get(f"game:{game}", limits.get("global", 0))


def game_name(process: str) -> str:
    """The name the layer gives to this process: see find_name() in FpsLayer/layer.c."""
    with open(os.path.join(process, "cmdline"), "rb") as f:
        arguments = f.read(4095).split(b"\0")
    name = next((a[:-4] for a in arguments if len(a) > 4 and a[-4:].lower() == b".exe"), None)
    if name is None:
        name = os.readlink(os.fsencode(os.path.join(process, "exe")))
    name = name.replace(b"\\", b"/").rpartition(b"/")[2][:127] or b"unknown"
    name = bytes(ord("_") if c < 32 or c == ord("=") else c for c in name)
    if name.startswith(b"."):
        name = b"_" + name[1:]
    return name.decode("utf-8", "replace")


class GameProfiles:
    def __init__(self, manager, is_ac_connected, config: str = CONFIG, proc: str = "/proc"):
        self.manager = manager
        self.is_ac_connected = is_ac_connected
        self.config = config
        self.proc = proc
        self.lock = Lock()
        self.games: Dict[str, str] = {}
        self.learned: Dict[str, str] = {}  # where the auto mode starts: "ac:NAME" or "battery:NAME" -> profile
        # Changes to undo, by power source:
        # {"game", "choice", "before", "applied", "fans" to put back or None, "manual": the user took over}
        self.changes: Dict[str, Dict] = {}
        self.source: Optional[str] = None
        self.source_changed = False
        self.wait_until = 0.0
        self.missing = 0
        self.auto: Optional[AutoProfile] = None
        self._load()

    def _load(self) -> None:
        try:
            with open(self.config) as f:
                saved = json.load(f)
            self.games = {str(game): self._checked(choice) for game, choice in saved["games"].items()}
            self.learned = dict(saved["learned"])
            self.changes = {source: {key: change[key] for key in
                                     ("game", "choice", "before", "applied", "fans", "manual")}
                            for source, change in saved["changes"].items()}
        except FileNotFoundError:
            pass
        except (OSError, ValueError, KeyError, TypeError, AttributeError) as e:
            log.warning(f"Ignoring the saved game profiles: {e}")

    def _save(self) -> None:
        os.makedirs(os.path.dirname(self.config), exist_ok=True)
        temporary = self.config + ".new"
        with open(temporary, "w") as f:
            json.dump({"games": self.games, "learned": self.learned, "changes": self.changes}, f)
        os.replace(temporary, self.config)

    @staticmethod
    def _checked(choice) -> str:
        if choice != AUTO and choice not in PROFILES:
            raise ValueError(f"Invalid profile: {choice!r}")
        return choice

    def get(self) -> Dict[str, str]:
        with self.lock:
            return dict(self.games)

    def set(self, game, choice) -> Dict[str, str]:
        """Choose the profile of a game, None to leave the profile alone. A running game follows."""
        if not isinstance(game, str) or not game or not game.isprintable():
            raise ValueError("Invalid game")
        with self.lock:
            games = {name: value for name, value in self.games.items() if name != game}
            if choice is not None:
                games[game] = self._checked(choice)
            if len(json.dumps(games)) > MAX_SIZE:
                raise ValueError("Too many games")
            self.games = games
            if choice != AUTO:
                for source in AUTO_LEVELS:
                    self.learned.pop(f"{source}:{game}", None)
            self._save()
            return dict(self.games)

    def _running(self) -> Dict[str, str]:
        """The running games that have a profile, and the home folder of who plays them."""
        running = {}
        for pid in os.listdir(self.proc):
            if not pid.isdigit():
                continue
            process = os.path.join(self.proc, pid)
            try:
                name = game_name(process)
                if name not in self.games or name in running:
                    continue
                with open(os.path.join(process, "maps"), "rb") as f:
                    if any(LAYER in line for line in f):  # else a launcher or a script with the game as argument
                        running[name] = pwd.getpwuid(os.stat(process).st_uid).pw_dir
            except (OSError, KeyError):
                continue  # ended meanwhile, or a kernel thread
        return running

    def _choose(self, running: Dict[str, str]) -> Optional[str]:
        """Of several games, the one that asks for the most."""
        return max(running, key=lambda g: (PROFILES.index(self.games[g]) if self.games[g] != AUTO else -1, g),
                   default=None)

    def _wanted(self, game: str, choice: str, home: str, now: float) -> Optional[str]:
        available = self.manager.get_thermal_profile_choices()
        allowed = PROFILES if self.source == "ac" else AUTO_LEVELS["battery"]
        if choice != AUTO:
            self.auto = None
            return choice if choice in allowed and choice in available else None

        key = f"{self.source}:{game}"
        if self.auto is None:
            levels = [p for p in AUTO_LEVELS[self.source] if p in available]
            if not levels:
                return None
            self.auto = AutoProfile(levels, self.learned.get(key), now)
        self.auto.add(now, frame_rate(home, game))
        if self.auto.stable and self.auto.stable != self.learned.get(key):
            self.learned[key] = self.auto.stable
            self._save()
        return self.auto.profile

    def _undo(self, current: str) -> None:
        self.auto = None
        change = self.changes.pop(self.source, None)
        if change is None:
            return
        # Not if the user chose another profile meanwhile
        if not change["manual"] and current == change["applied"]:
            if change["before"] != current and self.manager.set_thermal_profile(change["before"]):
                log.info(f"Game closed: thermal profile back to {change['before']}")
            if change["fans"] and tuple(self.manager.get_fan_speed()) == ("0", "0"):
                self.manager.set_fan_speed(*change["fans"])
        self._save()

    def _apply(self, game: str, change: Dict, profile: str, current: str) -> None:
        if profile in FANS_RESET and change["fans"] is None:
            fans = [int(speed) for speed in self.manager.get_fan_speed() if speed.isdigit()]
            change["fans"] = fans if len(fans) == 2 and any(fans) else None
        # Saved first: if the daemon stops here, the previous profile still comes back
        change["applied"] = profile
        self._save()
        if profile == current:
            return
        if self.manager.set_thermal_profile(profile):
            log.info(f"{game} is running: thermal profile is now {profile} (was {current})")
        else:
            change["manual"] = True  # do not insist
            self._save()

    def check(self, now: float) -> None:
        with self.lock:
            if not self.games and not self.changes:
                self.source = None
                return
            on_ac = self.is_ac_connected()
            if on_ac is None:
                return
            source = "ac" if on_ac else "battery"
            if source != self.source:
                if self.source is not None:
                    self.wait_until = now + SOURCE_DELAY
                    self.source_changed = True
                self.source = source
                self.auto = None
            if now < self.wait_until:
                return
            current = self.manager.get_thermal_profile()
            if current not in PROFILES:  # "custom": ProfileSync is about to fix it
                return

            running = self._running() if self.games else {}
            game = self._choose(running)
            change = self.changes.get(source)
            if game is None and change and change["game"] in self.games:
                self.missing += 1
                if self.missing < MISSING_CHECKS:
                    return
            self.missing = 0
            if game is None:
                self._undo(current)
                self.source_changed = False
                return

            choice = self.games[game]
            if change is None:
                change = {"game": game, "choice": choice, "before": current, "applied": current, "fans": None,
                          "manual": False}
                self.auto = None
            else:
                # After a change of power source, another profile is not the user's choice
                if current != change["applied"] and not change["manual"] and not self.source_changed:
                    log.info(f"Thermal profile changed by the user while {change['game']} is running: keeping it")
                    change["manual"] = True
                    self._save()
                if (change["game"], change["choice"]) != (game, choice):
                    if change["manual"]:
                        change.update(before=current, applied=current, fans=None, manual=False)
                    change.update(game=game, choice=choice)
                    self.auto = None
            self.source_changed = False
            if change["manual"]:
                return

            wanted = self._wanted(game, choice, running[game], now)
            if wanted is None:
                self._undo(current)
                return
            if wanted != current or wanted != change["applied"] or source not in self.changes:
                self.changes[source] = change
                self._apply(game, change, wanted, current)

    def run(self) -> None:
        time.sleep(START_DELAY)
        failing = False
        while True:
            try:
                self.check(time.monotonic())
                failing = False
            except Exception as e:  # never stop: a profile may be waiting to be put back
                if not failing:
                    log.warning(f"Could not follow the games: {e}")
                failing = True
            time.sleep(CHECK_INTERVAL)

    def start(self) -> None:
        Thread(target=self.run, daemon=True).start()
