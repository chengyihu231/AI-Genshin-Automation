import runpy
import unittest
from pathlib import Path


home = Path(__file__).resolve().parents[1]
controller = home / "skill" / "controller.py"
skill = runpy.run_path(str(controller))
translate = skill["translate"]
locate = skill["locate_sdk"]


class TestSkill(unittest.TestCase):
    def test_sdk_lookup(self):
        expected = home / "python" / "dragon.py"
        checkout = home.parent / "skills" / "genshin-dragon" / "scripts" / "controller.py"
        self.assertEqual(locate(controller, None), expected)
        self.assertEqual(locate(checkout, None), expected)
        self.assertEqual(locate(Path("custom.py"), str(home)), expected)
        for bad in (".", "folder", str(home / "not-found")):
            with self.assertRaises(ValueError):
                locate(controller, bad)

    def test_enroll_is_host_only(self):
        for cmd in (["bind"], ["run", "bind"], ["plan", "bind"]):
            with self.assertRaises(ValueError):
                translate(cmd)

    def test_explicit_run_only(self):
        self.assertEqual(translate(["track"]), ["preview","key","V"])
        self.assertEqual(translate(["run","sprint","700"]), ["run","key","W+SHIFT","--ms","700"])
        self.assertEqual(translate(["plan","attack"]), ["plan","click","left"])
        self.assertEqual(translate(["move","-80","10"]), ["preview","move","-80","10"])
        self.assertEqual(translate(["stop"]), ["stop"])
        self.assertEqual(translate(["status"]), ["status"])
        for args in (["run","stop"], ["plan","run","attack"], ["forward"], ["run","slot","5"],
                     ["run","dialog"], ["skill","E"], ["run","jump","2"], ["run","forward","--help"]):
            with self.assertRaises(ValueError):
                translate(args)

    def test_dynamic_slot(self):
        for slot in "1234":
            self.assertEqual(translate(["plan","slot",slot]), ["plan","key",slot])

    def test_watch_and_bounded_combat(self):
        self.assertEqual(translate(["combat-session"]), ["combat-session"])
        for cmd in (["run","combat-session"], ["combat-session","run"], ["combat-session","attack"]):
            with self.assertRaises(ValueError):
                translate(cmd)
        self.assertEqual(translate(["watch"]), ["watch"])
        self.assertEqual(translate(["combat"]), ["preview", "combat"])
        for mode in ("preview", "run"):
            self.assertEqual(translate([mode, "combat"]), [mode, "combat"])
        for args in (["plan", "combat"], ["run", "combat", "8"], ["combat", "run"],
                     ["combat-run"], ["watch", "run"], ["watch", "attack"],
                     ["preview", "watch"], ["plan", "watch"], ["run", "watch"]):
            with self.subTest(args=args), self.assertRaises(ValueError):
                translate(args)

    def test_route_is_observation_only(self):
        self.assertEqual(translate(["route"]), ["route"])
        self.assertEqual(translate(["track"]), ["preview", "key", "V"])
        for args in (["route", "run"], ["route", "track"], ["route", "V"],
                     ["preview", "route"], ["plan", "route"], ["run", "route"]):
            with self.subTest(args=args), self.assertRaises(ValueError):
                translate(args)

    def test_story_is_bounded_with_explicit_run_only(self):
        self.assertEqual(translate(["story"]), ["preview", "story"])
        self.assertEqual(translate(["preview", "story"]), ["preview", "story"])
        self.assertEqual(translate(["run", "story"]), ["run", "story"])
        self.assertEqual(translate(["story-watch"]), ["story-watch"])
        for args in (["run", "story-watch"], ["plan", "story-watch"], ["preview", "story-watch"],
                     ["plan", "story"], ["story", "run"], ["story-watch", "F"], ["run", "story", "9"],
                     ["story-run"], ["story-preview"], ["story", "watch"]):
            with self.subTest(args=args), self.assertRaises(ValueError):
                translate(args)

    def test_long_forward_only(self):
        self.assertEqual(translate(["forward", "2500"]), ["preview", "key", "W", "--ms", "2500"])
        self.assertEqual(translate(["forward", "2501"]), ["preview", "straight", "2501"])
        self.assertEqual(translate(["plan", "sprint", "5000"]), ["plan", "straight", "5000", "--sprint"])
        self.assertEqual(translate(["run", "forward", "6000"]), ["run", "straight", "6000"])
        for action in ("left", "right", "back", "forward", "sprint"):
            for value in ("19", "6001" if action in ("forward", "sprint") else "2501"):
                with self.assertRaises(ValueError):
                    translate(["run", action, value])

    def test_observed_controls(self):
        for name, key in (("quests","J"),("pack","B"),("aim","R"),("drop","X"),("grapple","T")):
            self.assertEqual(translate([name]), ["preview","key",key])
        self.assertEqual(translate(["turn","-90"]), ["preview","move","-960","0","--ms","480"])
        self.assertEqual(translate(["plan","turn","30"])[2], "320")
        self.assertEqual(translate(["charge","1800"]), ["preview","click","left","--ms","1800"])
        self.assertEqual(translate(["wheel","-1"]), ["preview","wheel","-1"])
        self.assertEqual(translate(["alt-click","-100","15"]), ["preview","alt-click","-100","15"])
        for args in (["turn","0"],["turn","180"],["turn","--20"],["charge"],["charge","-80"]):
            with self.assertRaises(ValueError):
                translate(args)

    def test_open_standalone(self):
        self.assertEqual(translate(["open"]), ["open"])
        for args in (["run", "open"], ["preview", "open"], ["plan", "open"],
                     ["open", "run"], ["open", "F"], ["open", "key", "W"]):
            with self.assertRaises(ValueError):
                translate(args)
