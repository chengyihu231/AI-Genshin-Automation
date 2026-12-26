"""Offline SDK tests. Every subprocess call is mocked."""

import contextlib
import importlib.util
import io
import json
from pathlib import Path
import subprocess
import unittest
from unittest.mock import patch


SDK = Path(__file__).resolve().parents[1] / "python" / "dragon.py"
spec = importlib.util.spec_from_file_location("dragon", SDK)
dragon = importlib.util.module_from_spec(spec)
spec.loader.exec_module(dragon)


class TestSdk(unittest.TestCase):
    def setUp(self):
        mock_run = patch.object(dragon.subprocess, "run", autospec=True)
        self.host = mock_run.start()
        self.addCleanup(mock_run.stop)
        self.host.return_value = subprocess.CompletedProcess([], 0, b'{"ok":true}', b'')

    def cli(self, *args, raw=b""):
        output = io.StringIO()
        with contextlib.redirect_stdout(output), patch.object(
                dragon.sys, "stdin", io.TextIOWrapper(io.BytesIO(raw))):
            code = dragon.main(args)
        return code, json.loads(output.getvalue())

    def payload(self, command):
        argv = self.host.call_args.args[0]
        kwargs = self.host.call_args.kwargs
        self.assertEqual(argv, [str(SDK.parents[1] / "DragonLink.exe"), command])
        self.assertFalse(kwargs["shell"])
        return json.loads(kwargs["input"])["steps"]

    def test_default_preview_and_dialogue(self):
        self.assertEqual(dragon.execute(dragon.dialogue(3)), {"ok": True})
        steps = self.payload("preview")
        self.assertEqual([s["keys"] for s in steps], [["F"]] * 3)
        self.assertEqual([s["ms"] + s["gap_ms"] for s in steps], [500, 500, 80])
        self.assertEqual(self.cli("key", "F")[0], 0)
        self.assertEqual(self.payload("preview"), [dragon.key("F")])
        self.assertEqual(self.cli("dialogue", "6")[0], 0)
        self.assertEqual(len(self.payload("preview")), 6)

    def test_straight_total_and_limits(self):
        for ms in range(20, 6001):
            steps = dragon.straight(ms)
            self.assertEqual(len(steps), 1 + (ms > 2500) + (ms > 5000))
            self.assertEqual(sum(s["ms"] for s in steps), ms)
            self.assertTrue(all(20 <= s["ms"] <= 2500 and s["gap_ms"] == 0
                                and s["keys"] == ["W"] for s in steps))
        for ms in (False, 19, 6001, 22.5, "5000"):
            with self.assertRaises(ValueError):
                dragon.straight(ms)
        with self.assertRaises(ValueError):
            dragon.straight(5000, sprint="false")
        for args in (["run", "straight", "6001"], ["run", "straight", "100", "--spr"],
                     ["run", "key", "W", "--ms", "5000"]):
            self.assertNotEqual(self.cli(*args)[0], 0)
        self.host.assert_not_called()

    def test_straight_single_host_call_and_partial_receipt(self):
        self.assertEqual(self.cli("straight", "5000", "--sprint")[0], 0)
        self.host.assert_called_once()
        self.assertEqual(self.payload("preview"), [dragon.key("W+SHIFT", 2500)] * 2)
        self.host.reset_mock()
        self.host.return_value = subprocess.CompletedProcess([], 0,
            b'{"ok":true,"mode":"run","released":true,"submitted":2,"completed":2}', b'')
        self.assertEqual(self.cli("run", "straight", "6000")[1]["error"], "incomplete_receipt")
        self.host.assert_called_once()
        self.assertEqual(self.payload("run"), [dragon.key("W", 2000)] * 3)

    def test_climb_release_key(self):
        self.assertEqual(self.cli("key", "x")[0], 0)
        self.assertEqual(self.payload("preview"), [dict(keys=["X"], ms=80, dx=0, dy=0,
                                                        button="none", gap_ms=0)])

    def test_combinations_and_cli(self):
        self.assertEqual(self.cli("plan", "key", "w+Shift", "--ms", "800",
                                  "--dx", "-80", "--button", "left")[0], 0)
        self.assertEqual(self.payload("plan"), [dict(keys=["W", "SHIFT"], ms=800,
                                                     dx=-80, dy=0, button="left", gap_ms=0)])
        self.host.return_value = subprocess.CompletedProcess([], 0,
            b'{"ok":true,"mode":"run","released":true,"submitted":1,"completed":1}', b'')
        self.assertEqual(self.cli("run", "move", "-120", "30", "--ms", "200")[0], 0)
        self.assertEqual(self.payload("run"), [dragon.move(-120, 30, 200)])
        self.assertEqual(self.cli("preview", "click", "right")[0], 0)
        self.assertEqual(self.payload("preview"), [dragon.click("right")])
        self.assertEqual(self.cli("click")[0], 0)
        self.assertEqual(self.payload("preview"), [dragon.click()])

    def test_cursor_actions(self):
        self.assertEqual(self.cli("alt-click", "-400", "100")[0], 0)
        self.assertEqual(self.payload("preview"), [dragon.alt_click(-400, 100)])
        for ticks in (-6, -1, 1, 6):
            self.assertEqual(self.cli("plan", "wheel", str(ticks))[0], 0)
            self.assertEqual(self.payload("plan"), [dict(wheel=ticks, ms=80, gap_ms=0)])
        self.host.reset_mock()
        for args in (["key", "ALT"], ["alt-click", "1", "2"], ["alt-click","10","0","--ms","499"],
                     ["key","ALT+W","--ms","500","--dx","99","--button","left"], ["wheel","7"],["wheel","0"]):
            self.assertNotEqual(self.cli(*args)[0], 0)
        for steps in ([dragon.alt_click(100,100),dragon.key("F")], [{"wheel":1,"dx":1}],
                      [{"wheel":None}], [{"wheel":True}], [{"wheel":1,"button":"right"}]):
            with self.assertRaises(ValueError):
                dragon.execute(steps)
        self.host.assert_not_called()

    def test_incomplete_run_never_retried(self):
        for change in ({"completed":1},{"released":False},{"mode":"plan"},{"submitted":True},{"stop_unconfirmed":True}):
            receipt = dict(ok=True,mode="run",submitted=2,completed=2,released=True)
            receipt.update(change)
            self.host.reset_mock()
            self.host.return_value = subprocess.CompletedProcess([],0,json.dumps(receipt).encode(),b'')
            self.assertEqual(self.cli("run","dialogue","2")[1]["error"],"incomplete_receipt")
            self.host.assert_called_once()

    def test_batch_boundaries(self):
        steps = [dragon.key("Q+E+R+Z+M+J+SHIFT", ms=2500, dx=1600, dy=-1600, gap_ms=1500),
                 dragon.click(ms=2000)]
        dragon.execute(steps, mode="plan")
        self.assertEqual(self.payload("plan"), steps)
        dragon.execute([dragon.key("F", 20)] * 12)
        self.assertEqual(len(self.payload("preview")), 12)
        batch = b'\xef\xbb\xbf{"steps":[{"keys":["2"]},{"keys":["E"]},{"keys":["4"]}]}'
        self.assertEqual(self.cli("batch", "-", raw=batch)[0], 0)
        self.assertEqual(self.payload("preview"), [dragon.key(k) for k in "2E4"])

    def test_standalone(self):
        for cmd in ("status", "stop", "probe", "open"):
            self.assertEqual(self.cli(cmd), (0, {"ok": True}))
            self.assertEqual(self.host.call_args.args[0][-1], cmd)
            self.assertIsNone(self.host.call_args.kwargs["input"])

    def test_vision_modes(self):
        for args, command, mode, count in (
                (["watch"], "watch", "watch", 0),
                (["combat"], "combat-preview", "preview", 0),
                (["preview", "combat"], "combat-preview", "preview", 0),
                (["run", "combat"], "combat-run", "run", 0),
                (["run", "combat"], "combat-run", "run", 8)):
            receipt = dict(ok=True, mode=mode, submitted=count, completed=count,
                           released=True if count else None,
                           vision={"reason": "offline_preview" if mode=="preview" else "time_limit",
                                   "decisions": count, "shadow": mode=="watch"})
            self.host.return_value = subprocess.CompletedProcess([], 0, json.dumps(receipt).encode(), b"")
            self.host.reset_mock()
            self.assertEqual(self.cli(*args), (0, receipt))
            self.host.assert_called_once()
            self.assertEqual(self.host.call_args.args[0], [str(dragon._EXE), command])
            self.assertIsNone(self.host.call_args.kwargs["input"])
            self.assertEqual(self.host.call_args.kwargs["stdin"], subprocess.DEVNULL)
            if args == ["combat"]:
                self.assertEqual(dragon.combat(), receipt)
                self.assertEqual(self.host.call_args.args[0][-1], "combat-preview")

    def test_invalid_vision_mode_never_contacts_host(self):
        for args in (["run", "watch"], ["plan", "watch"], ["preview", "watch"],
                     ["watch", "run"], ["plan", "combat"], ["combat", "run"],
                     ["run", "combat", "8"], ["run", "combat", "--ms", "20"],
                     ["combat-run"], ["run", "combat-preview"]):
            self.assertEqual(self.cli(*args)[1]["error"], "invalid_request")
        for mode in ("plan", "watch", "combat-run", "", True, None):
            with self.assertRaises(ValueError):
                dragon.combat(mode=mode)
        self.host.assert_not_called()

    def test_vision_unknown_results_never_replayed(self):
        base = dict(ok=True, mode="run", submitted=1, completed=1, released=True,
                    vision={"reason": "time_limit", "shadow": False, "decisions": 1})
        for change in ({"submitted": True}, {"completed": 1.0}, {"completed": 0},
                       {"submitted": 9, "completed": 9}, {"submitted": -1, "completed": -1},
                       {"mode": "watch"}, {"released": False}, {"released": 1},
                       {"stop_unconfirmed": True}, {"vision": None}, {"vision": {}},
                       {"vision": {"reason": 123}}, {"vision": {"reason": " "}},
                       {"vision": {"reason": "time_limit", "shadow": True, "decisions": 1}},
                       {"vision": {"reason": "time_limit", "shadow": False, "decisions": 0}},
                       {"submitted": 0, "completed": 0, "released": True}):
            self.host.reset_mock()
            raw = json.dumps({**base, **change}).encode()
            self.host.return_value = subprocess.CompletedProcess([], 0, raw, b"")
            self.assertEqual(self.cli("run", "combat")[1]["error"], "incomplete_receipt")
            self.host.assert_called_once()
        for mode, action in (("preview", dragon.combat), ("watch", dragon.watch)):
            for receipt in (dict(base, mode=mode),
                            dict(ok=True, mode=mode, submitted=0, completed=0, vision=base["vision"])):
                self.host.reset_mock()
                self.host.return_value = subprocess.CompletedProcess([], 0, json.dumps(receipt).encode(), b"")
                with self.assertRaises(dragon.DragonError):
                    action()
                self.host.assert_called_once()

    def test_open_alone(self):
        self.assertEqual(dragon.open_game(), {"ok": True})
        self.host.assert_called_once()
        self.assertEqual(self.host.call_args.args[0], [str(SDK.parents[1] / "DragonLink.exe"), "open"])
        self.assertIsNone(self.host.call_args.kwargs["input"])
        self.host.reset_mock()
        for args in (["run", "open"], ["preview", "open"], ["plan", "open"],
                     ["open", "run"], ["open", "F"], ["open", "key", "W"]):
            self.assertNotEqual(self.cli(*args)[0], 0)
        self.host.assert_not_called()

    def test_invalid_never_calls_host(self):
        for args in (["dialogue", "0"], ["run", "dialogue", "7"], ["run", "stop"],
                     ["status", "run"], ["plan", "key", "Y"], ["click", "middle"],
                     ["run", "key", "W++SHIFT"], ["move", "0", "0"]):
            self.assertNotEqual(self.cli(*args)[0], 0)
        for raw in (b'{"steps":[{"keys":["F"],"ms":20,"ms":80}]}', b'[]',
                    b'{"steps":[{"keys":["E"]}],"mode":"run"}', b'{'):
            self.assertNotEqual(self.cli("run", "batch", "-", raw=raw)[0], 0)
        for item in ({"keys": "F"}, {"keys": ["F", "f"]}, {"keys": ["W", "S"]},
                     {"keys": ["D", "A"]}, {"keys": ["SHIFT"]}, {"keys": list("ABEFJMR")},
                     {"ms": 19}, {"ms": True}, {"ms": 2501}, {"gap_ms": 1501},
                     {"dx": 1601}, {"dy": -1601}, {"dx": 1.1}, {"gap_ms": -1},
                     {"button": "middle"}, {"keys": []}, {"other": "discard"}):
            with self.subTest(item=item), self.assertRaises(ValueError):
                dragon.execute([{"keys": ["F"], **item}], mode="run")
        for steps in ([], [{}], [dragon.key("F")] * 13, [dragon.key("F", ms=2001)] * 3):
            with self.assertRaises(ValueError):
                dragon.execute(steps, mode="run")
        with self.assertRaises(ValueError):
            dragon.execute([dragon.key("F")], mode="bad")
        self.host.assert_not_called()

    def test_failure_propagation(self):
        obj = {"ok": False, "error": "focus_lost", "released": True}
        self.host.return_value = subprocess.CompletedProcess([], 7, json.dumps(obj).encode(), b"")
        self.assertEqual(self.cli("run", "key", "F"), (7, obj))
        self.host.assert_called_once()
        with self.assertRaises(dragon.DragonError) as ctx:
            dragon.status()
        self.assertEqual(ctx.exception.response, obj)

    def test_no_retry_on_unknown_result(self):
        for code, data in ((0, b""), (0, b"{}"), (1, b'{"ok":true}'), (0, b'{"ok":"true"}')):
            self.host.reset_mock()
            self.host.return_value = subprocess.CompletedProcess([], code, data, b"")
            self.assertEqual(self.cli("run", "click")[1]["error"], "invalid_receipt")
            self.host.assert_called_once()
        self.host.reset_mock()
        self.host.side_effect = subprocess.TimeoutExpired("ignored", 20)
        self.assertEqual(self.cli("run", "key", "W")[1]["state"], "unknown")
        self.host.assert_called_once()
        self.host.side_effect = FileNotFoundError()
        self.assertEqual(self.cli("status")[1]["error"], "host_launch")


if __name__ == "__main__":
    unittest.main()
