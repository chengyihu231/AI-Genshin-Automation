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
    def test_combo_sequence_and_model(self):
        for n in range(9):
            events = [dict(state="released", action=k) for k in (["E","Q"]+["left"]*6)[:n]]
            vision = dict(model="hud-combat-cnn-green7-synthetic", policy="eq-normal-v1",
                          reason="time_limit", decisions=n, shadow=False, events=events)
            row = dict(ok=True, mode="run", submitted=n, completed=n,
                       released=True if n else None, vision=vision)
            with patch.object(dragon, "_host", return_value=row) as host:
                self.assertEqual(dragon.combo(mode="run"), row)
                host.assert_called_once_with("combo-run")
                for bad in (dict(model="hud-combat-cnn-v2"), dict(policy="normal"),
                            dict(events=None), dict(events=[None]), dict(events=events+[dict(state="released",action="Q")])):
                    host.return_value = dict(row, vision=dict(vision, **bad))
                    with self.assertRaises(dragon.DragonError):
                        dragon.combo(mode="run")
        with self.assertRaises(ValueError):
            dragon.combo(mode="plan")

    def test_warm_channel_requires_ordered_receipts(self):
        base = dict(ok=True, board="RP2040", request=1)
        prompt = dict(base, mode="combat-ready", token="f"*32)
        live = dict(base, mode="run", connection_reused=True, submitted=2, completed=2,
                    released=True, vision=dict(model="hud-combat-cnn-green7-synthetic", reason="time_limit",
                                               decisions=2, shadow=False))
        self.assertEqual(dragon._check_channel(prompt, 1, True), "ready")
        self.assertEqual(dragon._check_channel(live, 1, False), "receipt")
        self.assertEqual(dragon._check_channel(dict(base, mode="combat-session", state="CLOSED"),
                                               2, False), "closed")
        for row, number, ready in ((prompt, 2, True), (prompt, 1, False), (live, 1, True),
                                   (dict(prompt, token=""), 1, True), (live, 2, False),
                                   (dict(live, released=None), 1, False),
                                   (dict(live, completed=1), 1, False),
                                   (dict(live, connection_reused=False), 1, False)):
            with self.assertRaises((ValueError, dragon.DragonError)):
                dragon._check_channel(row, number, ready)

    def test_cli_combat_session_no_client_replay(self):
        ready = dict(ok=True, mode="combat-ready", board="RP2040", request=1, token="1"*32)
        closed = dict(ok=True, mode="combat-session", state="CLOSED")
        with patch.object(dragon.subprocess, "Popen") as popen:
            child = popen.return_value.__enter__.return_value
            child.stdout = [json.dumps(row).encode() for row in (ready,closed)]
            child.wait.return_value = 0
            stream = io.StringIO()
            with contextlib.redirect_stdout(stream):
                self.assertEqual(dragon.main(["combat-session"]), 0)
            self.assertEqual([json.loads(line) for line in stream.getvalue().splitlines()], [ready,closed])
            popen.assert_called_once()
            child.stdin.write.assert_not_called()
            self.host.assert_not_called()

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
                           vision={"model": "hud-combat-cnn-green7-synthetic",
                                   "reason": "offline_preview" if mode=="preview" else "time_limit",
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

    def test_story_preview_watch_and_run(self):
        for args, command, mode, count in (
                (["story"], "story-preview", "preview", 0),
                (["preview", "story"], "story-preview", "preview", 0),
                (["story-watch"], "story-watch", "story-watch", 0),
                (["run", "story"], "story-run", "run", 0),
                (["run", "story"], "story-run", "run", 8)):
            vision = dict(model="story-cnn-v1", reason="offline_preview")
            if mode != "preview":
                vision.update(reason="handoff" if not count else "tap_limit", handoff=not count,
                              shadow=mode=="story-watch", decisions=3 if mode=="story-watch" else count)
            receipt = dict(ok=True, mode=mode, submitted=count, completed=count,
                           released=True if count else None, vision=vision)
            self.host.return_value = subprocess.CompletedProcess([], 0, json.dumps(receipt).encode(), b"")
            self.host.reset_mock()
            self.assertEqual(self.cli(*args), (0, receipt))
            self.host.assert_called_once()
            self.assertEqual(self.host.call_args.args[0], [str(dragon._EXE), command])
            self.assertIsNone(self.host.call_args.kwargs["input"])
            self.assertEqual(self.host.call_args.kwargs["stdin"], subprocess.DEVNULL)
            if args == ["story"]:
                self.assertEqual(dragon.story(), receipt)
                self.assertEqual(self.host.call_args.args[0][-1], "story-preview")

    def test_story_rejects_mismatches_and_never_retries(self):
        run = dict(model="story-cnn-v1", reason="handoff", handoff=True, shadow=False, decisions=1)
        watch = dict(run, shadow=True)
        base = dict(ok=True, mode="run", submitted=1, completed=1, released=True, vision=run)
        observe = dict(base, mode="story-watch", submitted=0, completed=0, released=None, vision=watch)
        preview = dict(observe, mode="preview",
                       vision=dict(model="story-cnn-v1", reason="offline_preview"))
        cases = [
            (["run", "combat"], base), (["run", "dialogue", "1"], base),
            (["run", "story"], dict(base, vision=dict(run, model="hud-combat-cnn-green7-synthetic"))),
            (["story-watch"], dict(observe, submitted=1, completed=1, released=True)),
            (["run", "story"], dict(base, released=False)),
            (["run", "story"], dict(base, submitted=0, completed=0, released=None)),
            (["run", "story"], dict(base, submitted=9, completed=9, vision=dict(run, decisions=9))),
            (["story"], dict(preview, board="unexpected")), (["story"], dict(preview, port="unexpected")),
            (["story"], dict(preview, vision=dict(preview["vision"], model="hud-combat-cnn-green7-synthetic"))),
            (["story-watch"], dict(observe, board="unexpected")),
            (["story-watch"], dict(observe, port="unexpected")),
            (["story-watch"], dict(observe, vision=run)), (["run", "story"], dict(base, vision=watch))
        ]
        for args, receipt in ((["run", "story"], base), (["story-watch"], observe)):
            for change in (dict(decisions=-1),dict(decisions=False),dict(decisions=9),dict(decisions=None),
                           dict(handoff=0),dict(handoff=None),dict(reason=" "),dict(reason="offline_preview"),
                           dict(model=None),dict(shadow=None)):
                cases.append((args, dict(receipt, vision={**receipt["vision"], **change})))
        for args, receipt in cases:
            with self.subTest(args=args, receipt=receipt):
                self.host.reset_mock()
                self.host.return_value = subprocess.CompletedProcess([], 0, json.dumps(receipt).encode(), b"")
                self.assertEqual(self.cli(*args)[1]["error"], "incomplete_receipt")
                self.host.assert_called_once()

    def test_invalid_story_mode_never_contacts_host(self):
        for args in (["run", "story-watch"], ["plan", "story-watch"], ["preview", "story-watch"],
                     ["plan", "story"], ["story-watch", "run"], ["story", "run"], ["run", "story", "2"],
                     ["story-run"], ["story-preview"], ["story", "watch"]):
            self.assertEqual(self.cli(*args)[1]["error"], "invalid_request")
        for mode in ("plan", "watch", "story-run", "story-watch", True, None):
            with self.assertRaises(ValueError):
                dragon.story(mode=mode)
        self.host.assert_not_called()

    def test_route_read_only(self):
        for trail in ("visible", "unclear", "absent"):
            receipt = dict(ok=True, mode="route", submitted=0, completed=0, released=None,
                           vision=dict(shadow=True, trail=trail, reason="observed"))
            self.host.return_value = subprocess.CompletedProcess([], 0, json.dumps(receipt).encode(), b"")
            self.host.reset_mock()
            self.assertEqual(self.cli("route"), (0, receipt))
            self.host.assert_called_once()
            self.assertEqual(self.host.call_args.args[0], [str(dragon._EXE), "route"])
            self.assertIsNone(self.host.call_args.kwargs["input"])
            self.assertEqual(self.host.call_args.kwargs["stdin"], subprocess.DEVNULL)

    def test_route_rejects_invalid_receipts_without_retry(self):
        view = dict(shadow=True, trail="visible", reason="observed")
        base = dict(ok=True, mode="route", submitted=0, completed=0, released=None, vision=view)
        for patch in (dict(mode="watch"), dict(submitted=False), dict(submitted=1, completed=1),
                      dict(completed=1), dict(released=True), dict(stop_unconfirmed=True),
                      dict(board="unexpected"), dict(port="unexpected"),
                      dict(vision=dict(view, trail="track")), dict(vision=dict(view, trail=None)),
                      dict(vision=dict(view, reason=" ")), dict(vision=dict(view, shadow=False)),
                      dict(vision=dict(shadow=True, reason="observed"))):
            with self.subTest(patch=patch):
                self.host.reset_mock()
                raw = json.dumps({**base, **patch}).encode()
                self.host.return_value = subprocess.CompletedProcess([], 0, raw, b"")
                with self.assertRaises(dragon.DragonError):
                    dragon.route()
                self.host.assert_called_once()

    def test_invalid_vision_mode_never_contacts_host(self):
        for args in (["run", "watch"], ["plan", "watch"], ["preview", "watch"],
                     ["run", "route"], ["plan", "route"], ["preview", "route"],
                     ["route", "run"], ["route", "track"], ["route", "V"],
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
                    vision={"model": "hud-combat-cnn-green7-synthetic", "reason": "time_limit", "shadow": False, "decisions": 1})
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
