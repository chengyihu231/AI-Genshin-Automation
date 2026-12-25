"""Run with CPython. These stand-ins never open a COM port or send real HID."""
from pathlib import Path
from types import SimpleNamespace
import runpy
import unittest


fw = SimpleNamespace(**runpy.run_path(str(Path(__file__).resolve().parents[1] / "firmware" / "code.py")))
SID = "ACD19525"
BOARD = "0102ABC3"
HELLO = "DR1 HELLO " + SID
READY = "DR1 READY %s %s 1.0" % (SID, BOARD)
DO = "DR1 DO " + SID + " "
PLAN = "DR1 PLAN " + SID + " "
KEEP = "DR1 KEEP " + SID + " "
CLICK = "DR1 CLICK " + SID + " "
AIM = "DR1 AIM " + SID + " "
DOWN = "DR1 DOWN " + SID + " "
UP = "DR1 UP " + SID + " "
STATE = "DR1 STATE " + SID


class Port:
    def __init__(self):
        self.buf = b""
        self.replies = []
        self.connected = True
        self.fault = False

    @property
    def in_waiting(self):
        return len(self.buf)

    def read(self, count):
        out, self.buf = self.buf[:count], self.buf[count:]
        return out

    def reset_input_buffer(self):
        self.buf = b""

    def write(self, data):
        if self.fault:
            return 0
        assert data.endswith(b"\n")
        self.replies.append(data.decode("ascii").rstrip("\n"))
        return len(data)


class HID:
    def __init__(self):
        self.reports = []
        self.fault = False

    def send_report(self, data):
        if self.fault:
            raise OSError("test")
        self.reports.append(data)


class TestLink(unittest.TestCase):
    def setUp(self):
        self.t = 0
        self.port = Port()
        self.k, self.m = HID(), HID()
        self.link = fw.Link(self.port, self.k, self.m, bytes.fromhex(BOARD),
                            lambda: self.t & fw.TICK_MASK)

    def feed(self, data):
        self.port.buf += data
        while self.port.buf:
            self.link.service()

    def say(self, prompt, *expected):
        self.feed(prompt.encode("ascii") + b"\n")
        self.heard(*expected)

    def heard(self, *expected):
        self.assertEqual(self.port.replies, list(expected))
        self.port.replies.clear()

    def advance(self, ms):
        for _ in range(ms):
            self.t += 1
            self.link.service()

    def connect(self):
        self.say(HELLO, READY)
        self.say(STATE, STATE + " IDLE")

    def test_probe_only_sends_neutral_reports(self):
        self.connect()
        self.say("DR1 PROBE " + SID + " F", "DR1 ERR FORMAT")
        self.say("DR1 PROBE " + SID, DOWN + "1")
        self.advance(200)
        self.say(KEEP + "1")
        self.advance(200)
        self.say(KEEP + "1")
        self.advance(150)
        self.heard(UP + "1 DONE")
        self.assertEqual(self.k.reports, [bytes(8), bytes(8)])
        self.assertEqual(self.m.reports, [bytes(4), bytes(4)])

    def test_cold_boot_preview_and_idle_stop_have_no_reports(self):
        self.advance(500)
        self.say(DO + "1 80 F 0 0 0", "DR1 ERR SESSION")
        self.connect()
        self.say(PLAN + "1 80 F 0 0 0", PLAN + "1 0000090000000000 0 0 0 80")
        self.say(PLAN + "2 600 W+SHIFT 1 -1600 7", PLAN + "2 02001A0000000000 1 -1600 7 600")
        self.say(PLAN + "3 20 - 2 0 0", PLAN + "3 0000000000000000 2 0 0 20")
        self.say("DR1 STOP", "DR1 STOPPED")
        self.say(STATE, "DR1 ERR SESSION")
        self.assertEqual(self.k.reports + self.m.reports, [])

    def test_fragmented_frames_and_overflow(self):
        self.feed(b"DR1 HEL")
        self.heard()
        self.feed(("LO " + SID + "\r\n").encode())
        self.heard(READY)
        self.feed((DO + "1 60 F 0 0 0").encode() + b" " * 160 + b"\n")
        self.heard("DR1 ERR FRAME")
        self.feed(b"\xff\xfe\n")
        self.heard("DR1 ERR FRAME")
        self.say(STATE, STATE + " IDLE")
        self.assertFalse(self.k.reports)

    def test_validation(self):
        self.say("DR1 HELLO badsid!!", "DR1 ERR SID")
        self.connect()
        for invalid in (
            "19 W 0 0 0", "2501 W 0 0 0", "20 F 3 0 0", "20 - 0 0 0",
            "20 - 0 -1601 0", "20 - 1 0 1601", "20 W+S 0 0 0", "20 A+D 0 0 0",
            "20 W+W 0 0 0", "20 W+ 0 0 0", "20 CTRL 0 0 0", "20 SHIFT 1 0 0", "80 Y 0 0 0",
            "20 A+B+E+F+J+M+Q 0 0 0", "80 W 0 0 0 extra", "20 F 0 0 1.0",
            "1_0 W 0 0 0", "20 F 0 - 0", "20 F 0 0 +0", "20 F 0 0 0;print()",
        ):
            for prefix in (DO, PLAN):
                self.feed((prefix + "1 " + invalid + "\n").encode())
                self.assertRegex(self.port.replies.pop(), r"^DR1 ERR [A-Z]+$")
        self.assertFalse(self.k.reports + self.m.reports)
        self.say(PLAN + "1 80 SHIFT+A+B+E+F+J+M 0 0 0", PLAN + "1 0200040508090D10 0 0 0 80")

    def test_t_plan_press_and_release(self):
        self.connect()
        self.say(PLAN + "1 80 T 0 0 0", PLAN + "1 0000170000000000 0 0 0 80")
        self.assertFalse(self.k.reports + self.m.reports)
        self.say(DO + "1 80 T 0 0 0", DOWN + "1")
        self.advance(80)
        self.heard(UP + "1 DONE")
        self.assertEqual(self.k.reports, [bytes.fromhex("0000170000000000"), bytes(8)])
        self.assertFalse(self.m.reports)

    def test_x_plan_press_and_release(self):
        self.connect()
        self.say(PLAN + "1 80 X 0 0 0", PLAN + "1 00001B0000000000 0 0 0 80")
        self.assertFalse(self.k.reports + self.m.reports)
        self.say(DO + "1 80 X 0 0 0", DOWN + "1")
        self.advance(80)
        self.heard(UP + "1 DONE")
        self.assertEqual(self.k.reports, [bytes.fromhex("00001B0000000000"), bytes(8)])
        self.assertFalse(self.m.reports)

    def test_special_tokens_are_not_keys_or_chords(self):
        self.connect()
        for invalid in (
                "499 ALT 1 7 0", "2501 ALT 1 0 7", "500 ALT 1 0 0", "500 ALT 1 -6 6",
                "500 ALT 0 7 0", "500 ALT 2 0 7", "500 ALT+W 1 7 0", "500 SHIFT+ALT 1 7 0",
                "79 WHEEL 0 0 -1", "2501 WHEEL 0 0 1", "80 WHEEL 1 0 1", "80 WHEEL 0 1 1",
                "80 WHEEL 0 0 0", "80 WHEEL 0 0 7", "80 WHEEL 0 0 -7", "80 WHEEL+W 0 0 1"):
            for prefix in (DO, PLAN):
                with self.subTest(action=invalid, mode=prefix):
                    self.feed((prefix + "1 " + invalid + "\n").encode())
                    self.assertRegex(self.port.replies.pop(), r"^DR1 ERR [A-Z]+$")
        self.assertFalse(self.k.reports + self.m.reports)

    def test_wheel_is_distinct_from_motion_and_sent_once(self):
        self.connect()
        self.say(PLAN + "1 80 - 0 0 -6", PLAN + "1 0000000000000000 0 0 -6 80")
        expected = []
        for seq, ticks in enumerate((-6, -1, 1, 6), 1):
            step = "%d 80 WHEEL 0 0 %d" % (seq, ticks)
            self.say(PLAN + step, PLAN + "%d 0000000000000000 0 0 %d 80 WHEEL" % (seq, ticks))
            self.assertEqual(self.m.reports, expected)
            self.say(DO + step, DOWN + str(seq))
            expected.append(bytes((0, 0, 0, ticks & 255)))
            self.advance(80)
            self.heard(UP + str(seq) + " DONE")
            self.say(DO + step, "DR1 ERR SEQ")
            self.assertEqual(self.m.reports, expected)
        self.assertFalse(self.k.reports)

    def test_alt_move_settle_click_release_order(self):
        self.connect()
        events = []
        self.k.send_report = lambda report: events.append(("k", self.t, report))
        self.m.send_report = lambda report: events.append(("m", self.t, report))
        self.t = start = fw.TICK_MASK - 160
        step = "1 500 ALT 1 -1600 730"
        self.say(PLAN + step, PLAN + "1 0400000000000000 1 -1600 730 500")
        self.assertFalse(events)
        self.say(DO + step, DOWN + "1")
        self.advance(119)
        self.assertEqual(events, [("k", start, bytes.fromhex("0400000000000000"))])
        self.advance(81)
        self.say(KEEP + "1")
        self.advance(72)
        self.heard()
        motion = events[1:]
        self.assertEqual(motion[0][1], start + 120)
        self.assertEqual(motion[-1][1], start + 213)
        self.assertTrue(all(kind == "m" and not report[0] and not report[3]
                            for kind, _, report in motion))
        for i, total in [(1, -1600), (2, 730)]:
            self.assertEqual(sum(r[i] if r[i] < 128 else r[i]-256 for _, _, r in motion), total)
        self.advance(1)
        self.heard(AIM + "1")
        self.advance(127)
        self.say(CLICK + "1")
        self.assertEqual(events[-1], ("m", start + 400, bytes((1, 0, 0, 0))))
        self.advance(59)
        self.heard()
        self.say(CLICK + "1", "DR1 ERR CLICK")
        self.advance(1)
        self.heard(UP + "1 DONE")
        self.assertEqual(events[-2:], [("m", start + 460, bytes(4)), ("k", start + 460, bytes(8))])
        self.say(CLICK + "1", "DR1 ERR CLICK")
        self.assertEqual(len(events), len(motion) + 4)

    def test_alt_requires_fresh_matching_click(self):
        self.connect()
        self.say(CLICK + "1", "DR1 ERR CLICK")
        self.say(DO + "1 500 ALT 1 0 7", DOWN + "1")
        self.say(CLICK + "1", "DR1 ERR CLICK")
        self.advance(200)
        self.say(KEEP + "1")
        self.feed((CLICK + "1").encode())
        self.advance(100)
        self.heard()
        self.feed(b"\n")
        self.heard("DR1 ERR CLICK", AIM + "1")
        self.say("DR1 CLICK DEADBEEF 1", "DR1 ERR SESSION")
        self.say(CLICK + "2", "DR1 ERR CLICK")
        self.say(CLICK + "1 extra", "DR1 ERR FORMAT")
        self.advance(101)
        self.heard(UP + "1 TIMEOUT")
        self.say(CLICK + "1", "DR1 ERR SESSION")
        self.assertFalse(any(r[0] for r in self.m.reports))
        self.assertEqual(self.k.reports[-1], bytes(8))

    def test_alt_aborts_if_motion_incomplete_or_lease_expires(self):
        self.connect()
        self.say(DO + "1 500 ALT 1 0 -7", DOWN + "1")
        self.t += 220  # Starved bus, no motion frames delivered.
        self.link.service()
        self.heard(UP + "1 TIMEOUT")
        self.assertFalse(self.m.reports)
        self.connect()
        self.say(DO + "1 500 ALT 1 0 -7", DOWN + "1")
        self.advance(299)
        self.heard(AIM + "1")
        self.t += 1
        self.say(CLICK + "1", UP + "1 TIMEOUT", "DR1 ERR SESSION")
        self.assertFalse(any(r[0] for r in self.m.reports))
        self.assertEqual(self.k.reports[-1], bytes(8))

    def test_alt_pending_stop_and_disconnect_do_not_click(self):
        for disconnect in (False, True):
            self.connect()
            self.say(DO + "1 500 ALT 1 7 0", DOWN + "1")
            self.advance(280)
            self.heard(AIM + "1")
            self.port.connected = not disconnect
            self.feed((CLICK + "1\nDR1 STOP\n").encode())
            self.port.connected = True
            self.heard(*([] if disconnect else ["DR1 STOPPED"]))
            self.assertFalse(any(r[0] for r in self.m.reports))
            self.assertEqual(self.k.reports[-1], bytes(8))
            self.say(CLICK + "1", "DR1 ERR SESSION")

    def test_alt_max_budget_waits_for_aim_floor_and_releases_on_stop(self):
        self.connect()
        self.say(DO + "1 2500 ALT 1 7 0", DOWN + "1")
        for _ in range(10):
            self.advance(200)
            self.say(KEEP + "1")
        self.advance(179)
        self.heard()
        self.advance(1)
        self.heard(AIM + "1")
        self.say(CLICK + "1")
        self.say("DR1 STOP", "DR1 STOPPED")
        self.assertEqual(self.m.reports[-2:], [bytes((1, 0, 0, 0)), bytes(4)])
        self.assertEqual(self.k.reports[-1], bytes(8))
        self.advance(500)
        self.heard()

    def test_key_hold_and_no_duplicate_or_concurrent_input(self):
        self.connect()
        self.say(PLAN + "1 80 F 0 0 0", PLAN + "1 0000090000000000 0 0 0 80")
        self.say(DO + "1 80 F 0 0 0", DOWN + "1")
        self.say(STATE, STATE + " BUSY")
        self.say("DR1 HELLO ABCD1234", "DR1 ERR BUSY")
        self.say("VKM-DOC-2040", "ERROR BUSY")
        self.say(DO + "2 50 E 0 0 0", "DR1 ERR BUSY")
        self.advance(79)
        self.heard()
        self.assertEqual(self.k.reports, [bytes.fromhex("0000090000000000")])
        self.advance(1)
        self.heard(UP + "1 DONE")
        self.assertEqual(self.k.reports[-1], bytes(8))
        self.say(KEEP + "1")
        self.say(HELLO, READY)
        for seq in ("1", "3"):
            self.say(DO + seq + " 50 E 0 0 0", "DR1 ERR SEQ")
        self.say(DO + "2 50 E 0 0 0", DOWN + "2")
        self.advance(50)
        self.heard(UP + "2 DONE")

    def test_signed_mouse_motion_with_held_key_and_button(self):
        self.connect()
        self.t = fw.TICK_MASK - 22
        self.say(DO + "1 2500 W+SHIFT+SPACE 1 -1600 829", DOWN + "1")
        for _ in range(31):
            self.advance(80)
            self.say(KEEP + "1")
        self.assertEqual(self.k.reports, [bytes.fromhex("02001A2C00000000")])
        self.advance(20)
        self.heard(UP + "1 DONE")
        self.assertEqual(self.k.reports[-1], bytes(8))
        self.assertEqual(self.m.reports[-1], bytes(4))
        self.assertTrue(all(m[0] == 1 and m[3] == 0 for m in self.m.reports[:-1]))
        for i, total in [(1, -1600), (2, 829)]:
            self.assertNotIn(128, [r[i] for r in self.m.reports])
            self.assertEqual(sum(m[i] if m[i] < 128 else m[i] - 256 for m in self.m.reports), total)

    def test_minimum_time_maximum_motion(self):
        self.connect()
        self.say(DO + "1 20 - 0 1600 1", DOWN + "1")
        self.advance(20)
        self.heard(UP + "1 DONE")
        self.assertEqual(sum(m[1] for m in self.m.reports), 1600)
        self.assertEqual(sum(m[2] for m in self.m.reports), 1)
        self.assertFalse(self.k.reports)

    def test_watchdog_and_unrelated_heartbeat(self):
        self.connect()
        self.say(DO + "1 900 W 2 0 0", DOWN + "1")
        self.advance(200)
        self.say(KEEP + "2")
        self.advance(99)
        self.heard()
        self.advance(1)
        self.heard(UP + "1 TIMEOUT")
        self.assertEqual(self.k.reports[-1], bytes(8))
        self.assertEqual(self.m.reports, [bytes([2, 0, 0, 0]), bytes(4)])
        self.say(DO + "2 40 E 0 0 0", "DR1 ERR SESSION")

    def test_stop_cancels_and_discards_session(self):
        self.connect()
        self.say(DO + "1 120 A 1 -500 0", DOWN + "1")
        self.advance(33)
        self.say("DR1 STOP", "DR1 STOPPED")
        n = len(self.m.reports)
        self.advance(1000)
        self.heard()
        self.assertEqual(len(self.m.reports), n)
        self.assertEqual(self.k.reports[-1], bytes(8))
        self.assertEqual(self.m.reports[-1], bytes(4))
        self.say(DO + "2 40 E 0 0 0", "DR1 ERR SESSION")

    def test_dtr_detach_discards_partial_and_pending_input(self):
        self.connect()
        self.say(DO + "1 810 W 1 0 0", DOWN + "1")
        self.feed(b"DR1 HEL")
        self.port.connected = False
        self.feed((HELLO + "\n" + DO + "1 150 F 0 0 0\n").encode())
        self.advance(5)
        self.heard()
        self.assertEqual(self.k.reports, [bytes.fromhex("00001A0000000000"), bytes(8)])
        self.assertEqual(self.m.reports[-1], bytes(4))
        self.port.connected = True
        self.say(STATE, "DR1 ERR SESSION")
        self.connect()

    def test_release_failure_never_acknowledged_and_retried(self):
        self.connect()
        self.say(DO + "1 60 F 1 0 0", DOWN + "1")
        self.k.fault = True
        self.advance(60)
        self.heard("DR1 ERR RELEASE")
        self.assertEqual(self.m.reports[-1], bytes(4))
        self.say("DR1 STOP", "DR1 ERR RELEASE")
        self.k.fault = False
        self.advance(1)
        self.assertEqual(self.k.reports[-1], bytes(8))
        self.say("DR1 STOP", "DR1 STOPPED")

    def test_fault_in_down_or_ack_still_releases(self):
        self.connect()
        self.m.fault = True
        self.say(DO + "1 60 F 1 0 0", "DR1 ERR RELEASE")
        self.assertEqual(self.k.reports[-1], bytes(8))
        self.m.fault = False
        self.connect()
        self.port.fault = True
        self.say(DO + "1 80 F 0 0 0")
        self.assertEqual(self.k.reports[-1], bytes(8))
        self.assertFalse(self.link.active)

    def test_document_compatibility_order_and_timeout(self):
        self.say("VKM-CHECK", "VKM-READY")
        self.say("VKM-DOC-2040", "VKM-ARMED")
        self.say("DOC-1", "ERROR ORDER")
        self.say("VKM-DOC-2040", "VKM-ARMED")
        self.advance(5000)
        self.say("DOC-0", "ERROR ORDER")
        self.assertFalse(self.k.reports)
        self.say("VKM-DOC-2040", "VKM-ARMED")
        for i in range(6):
            self.say("DOC-%d" % i)
            self.advance(50)
            self.heard("DONE-%d" % i)
        self.assertEqual([k[2] for k in self.k.reports], [31, 0, 39, 0, 33, 0, 39, 0])
        self.assertEqual(self.m.reports, [bytes([0,16,0,0]), bytes([0,240,0,0])])
        self.say("DOC-0", "ERROR ORDER")


if __name__ == "__main__":
    unittest.main()
