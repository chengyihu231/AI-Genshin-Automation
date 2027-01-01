"""Small Python 3.9+ client for the local DragonLink host. Actions default to preview."""

import argparse
import json
from pathlib import Path
import subprocess
import sys


_EXE = Path(__file__).resolve().parents[1] / "DragonLink.exe"
_MODES = ("preview", "plan", "run")
_KEYS = frozenset("A B D E F J M Q R S T V W X Z 1 2 3 4 SPACE ESC SHIFT ALT".split())
_FIELDS = frozenset(("keys", "ms", "dx", "dy", "button", "gap_ms", "wheel"))
_ABSENT = object()


class DragonError(RuntimeError):
    """The host failed or did not provide a reliable receipt. Never auto-retry."""

    def __init__(self, response, returncode=1):
        self.response = response
        self.returncode = returncode
        super().__init__(json.dumps(response, ensure_ascii=False))


def _range(name, value, low, high):
    if type(value) is not int or not low <= value <= high:
        raise ValueError(f"{name} must be an integer in [{low}, {high}]")


def step(keys=(), ms=80, *, dx=0, dy=0, button="none", gap_ms=0, wheel=_ABSENT):
    """One bounded input. Mouse deltas are relative totals for this step."""
    _range("ms", ms, 20, 2500)
    _range("gap_ms", gap_ms, 0, 1500)
    _range("dx", dx, -1600, 1600)
    _range("dy", dy, -1600, 1600)
    if button not in ("none", "left", "right"):
        raise ValueError("button must be none, left or right")
    if not isinstance(keys, (list, tuple)) or len(keys) > 7:
        raise ValueError("keys must be an array of at most six keys plus SHIFT")
    names = []
    for k in keys:
        if not isinstance(k, str) or not k.isascii() or k.upper() not in _KEYS:
            raise ValueError("unsupported key")
        names.append(k.upper())
    unique = set(names)
    if len(unique) != len(names) or len(unique - {"SHIFT"}) > 6:
        raise ValueError("duplicate keys or more than six non-modifier keys")
    if unique == {"SHIFT"} or {"W", "S"} <= unique or {"A", "D"} <= unique:
        raise ValueError("unsupported key combination")
    if wheel is not _ABSENT:
        _range("wheel", wheel, -6, 6)
        if not wheel or names or button!="none" or dx or dy or ms<80:
            raise ValueError("wheel requires 1..6 signed ticks with no buttons, keys or motion and ms >= 80")
        return dict(wheel=wheel, ms=ms, gap_ms=gap_ms)
    if "ALT" in unique and (names != ["ALT"] or button != "left" or max(abs(dx),abs(dy)) <= 6 or ms < 500):
        raise ValueError("ALT only supports move then left click, at least 7 units and 500 ms")
    if not names and button == "none" and dx == dy == 0:
        raise ValueError("empty action")
    return dict(keys=names, ms=ms, dx=dx, dy=dy, button=button, gap_ms=gap_ms)


def key(chord, ms=80, *, dx=0, dy=0, button="none", gap_ms=0):
    """Build a tap or hold, e.g. key('W+SHIFT', ms=800, dx=-80)."""
    if not isinstance(chord, str):
        raise ValueError("expected a key name or a + separated chord")
    return step(chord.split("+"), ms, dx=dx, dy=dy, button=button, gap_ms=gap_ms)


def move(dx, dy, ms=80, *, gap_ms=0):
    return step(ms=ms, dx=dx, dy=dy, gap_ms=gap_ms)


def click(button="left", ms=80, *, gap_ms=0):
    return step(ms=ms, button=button, gap_ms=gap_ms)


def alt_click(dx, dy, ms=1000):
    """Hold Alt, move, await host verification, then tap left and release."""
    return step(["ALT"], ms=ms, dx=dx, dy=dy, button="left")


def wheel(ticks):
    """One vertical scroll report, positive up, negative down."""
    return step(wheel=ticks)


def dialogue(count=1):
    """Build a short batch of F taps at nominal 500 ms intervals."""
    _range("count", count, 1, 6)
    return [key("F", gap_ms=420 if i + 1 < count else 0) for i in range(count)]


def straight(ms, *, sprint=False):
    """One forward batch. Each step releases, with no additional scheduled gap."""
    _range("ms", ms, 20, 6000)
    if type(sprint) is not bool:
        raise ValueError("sprint must be a boolean")
    # Balance the holds so that 2501 or 5001 ms never leaves a sub-20 ms tail.
    count = (ms + 2499) // 2500
    hold, extra = divmod(ms, count)
    chord = "W+SHIFT" if sprint else "W"
    return [key(chord, ms=hold + int(i < extra)) for i in range(count)]


def _unique(pairs):
    obj = {}
    for k, v in pairs:
        if k in obj:
            raise ValueError("duplicate JSON field")
        obj[k] = v
    return obj


def _host(command, payload=None):
    # No shell, console window, background service or retry loop.
    data = None if payload is None else json.dumps(payload).encode("utf-8")
    try:
        p = subprocess.run(
            [str(_EXE), command], shell=False, input=data,
            stdin=subprocess.DEVNULL if data is None else None,
            capture_output=True, timeout=20,
            creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0),
        )
    except subprocess.TimeoutExpired as exc:
        raise DragonError({"ok": False, "error": "host_timeout", "state": "unknown"}) from exc
    except OSError as exc:
        raise DragonError({"ok": False, "error": "host_launch", "message": str(exc)}) from exc
    try:
        reply = json.loads(p.stdout.decode("utf-8-sig"), object_pairs_hook=_unique)
        if not isinstance(reply, dict) or type(reply.get("ok")) is not bool:
            raise ValueError("missing receipt")
        if p.returncode and reply["ok"]:
            raise ValueError("inconsistent receipt")
    except ValueError as exc:
        raise DragonError({"ok": False, "error": "invalid_receipt", "state": "unknown",
                           "host_exit": p.returncode}) from exc
    if not reply["ok"]:
        raise DragonError(reply, p.returncode or 1)
    return reply


def status():
    """Query the host's device and foreground status without sending HID input."""
    return _host("status")


def open_game():
    """Request that the host open the game, without scheduling any inputs."""
    return _host("open")


def probe():
    """Exercise the hardware using only all-released, zero-motion reports."""
    return _host("probe")


def stop():
    """Ask the independent stop command to interrupt any running batch."""
    return _host("stop")


def _valid_story(result, mode, vision):
    if vision.get("model") != "story-cnn-v1":
        return False
    if mode != "run" and ("board" in result or "port" in result):
        return False
    if mode == "preview":
        return vision["reason"] == "offline_preview" and "decisions" not in vision
    decisions = vision.get("decisions")
    return (vision["reason"] != "offline_preview"
            and type(vision.get("handoff")) is bool
            and type(decisions) is int and 0 <= decisions <= 8
            and vision.get("shadow") is (mode == "story-watch"))


def _vision(command, mode):
    # Local decisions can produce zero taps. Never assume a fixed batch size.
    return _validate_vision(_host(command), command, mode)


def _validate_vision(result, command, mode):
    count = result.get("submitted")
    completed = result.get("completed")
    vision = result.get("vision")
    if (result.get("ok") is not True or result.get("mode") != mode
            or type(count) is not int or type(completed) is not int
            or count != completed or not 0 <= count <= (8 if mode == "run" else 0)
            or result.get("released", _ABSENT) is not (True if count else None)
            or result.get("stop_unconfirmed", False) is not False
            or not isinstance(vision, dict) or not isinstance(vision.get("reason"), str)
            or not vision["reason"].strip()
            or (command.startswith("story-") and not _valid_story(result, mode, vision))
            or (not command.startswith("story-") and vision.get("model") == "story-cnn-v1")
            or (command in ('combat-run', 'combat-preview', 'combo-run', 'combo-preview', 'watch') and vision.get("model") != "hud-combat-cnn-green7-synthetic")
            or (command.startswith("combo-") and vision.get("policy") != "eq-normal-v1")
            or (command == "combo-run" and (not isinstance(vision.get("events"), list)
                or any(not isinstance(e, dict) for e in vision["events"])
                or [e.get("action") for e in vision["events"] if e.get("state") == "released"]
                != (["E", "Q"] + ["left"] * 6)[:count]))
            or (mode == "run" and (vision.get("shadow") is not False
                or type(vision.get("decisions")) is not int or vision["decisions"] != count))
            or (mode in ("watch", "route") and vision.get("shadow") is not True)
            or (mode == "route" and (
                vision.get("trail") not in ("visible", "unclear", "absent")
                or "board" in result or "port" in result))
            or (mode == "preview" and vision["reason"] != "offline_preview")):
        raise DragonError({"ok": False, "error": "incomplete_receipt", "state": "unknown",
                           "receipt": result})
    return result


def _check_channel(row, expected, ready):
    if not isinstance(row, dict) or row.get("ok") is not True:
        raise DragonError(row if isinstance(row, dict) else {"ok": False, "error": "invalid_receipt"})
    mode = row.get("mode")
    if mode == "combat-session" and row.get("state") == "CLOSED" and not row.get("stop_unconfirmed"):
        return "closed"
    if type(row.get("request")) is not int or row["request"] != expected or row.get("board") != "RP2040":
        raise ValueError("unexpected session receipt")
    if ready:
        token = row.get("token")
        if (mode != "combat-ready" or not isinstance(token, str) or len(token) != 32
                or any(c not in "0123456789abcdef" for c in token)):
            raise ValueError("invalid session prompt")
        return "ready"
    if row.get("connection_reused") is not True:
        raise ValueError("session was not reused")
    if mode in ("watch", "run"):
        _validate_vision(row, "combat-run" if mode == "run" else "watch", mode)
    elif not (mode == "status" and row.get("state") == "IDLE" and row.get("submitted") == 0
              and row.get("completed") == 0 and row.get("released", _ABSENT) is None):
        raise ValueError("bad session state")
    return "receipt"


def combat_session():
    """Attached JSON-lines console. No automatic replies, reconnects or retries.

    The host inherits the caller's stdin so it can observe EOF, loss of focus,
    F12 and the idle deadline even when the caller never sends another line.
    """
    expected, ready, closed = 1, True, False
    with subprocess.Popen([str(_EXE), "combat-session"], shell=False, stdout=subprocess.PIPE) as proc:
        try:
            for raw in proc.stdout:
                if closed:
                    raise ValueError("unexpected data after close")
                row = json.loads(raw.decode("utf-8-sig"), object_pairs_hook=_unique)
                kind = _check_channel(row, expected, ready)
                if kind == "receipt":
                    expected += 1
                ready, closed = kind == "receipt", kind == "closed"
                print(json.dumps(row, ensure_ascii=False, separators=(",", ":")), flush=True)
        except (ValueError, OSError, KeyboardInterrupt):
            # Ask the host to finish through its release path; never kill a hold.
            if proc.poll() is None:
                stop()
            raise
        if proc.wait() or not closed:
            raise DragonError({"ok": False, "error": "session_ended_without_confirmation"})
    return 0


def watch():
    """Observe the foreground game's HUD for up to four seconds, without a board."""
    return _vision("watch", "watch")


def route():
    """Observe the foreground trail without opening a port, pressing V or moving."""
    return _vision("route", "route")


def story_watch():
    """Inspect story decisions without a serial connection or any input."""
    return _vision("story-watch", "story-watch")


def story(*, mode="preview"):
    """Preview offline, or explicitly run one bounded story segment through the board."""
    if mode not in ("preview", "run"):
        raise ValueError("story supports preview or run only")
    return _vision("story-" + mode, mode)


def combo(*, mode="preview"):
    """Opt in to one E, Q, normal sequence, rechecking the target before each input."""
    if mode not in ("preview", "run"):
        raise ValueError("combo supports preview or run only")
    return _vision("combo-" + mode, mode)


def combat(*, mode="preview"):
    """Preview offline by default. Explicit run allows up to eight guarded attacks."""
    if mode not in ("preview", "run"):
        raise ValueError("combat supports preview or run only")
    return _vision("combat-" + mode, mode)


def execute(steps, *, mode="preview"):
    """Return the host receipt or raise DragonError. Only mode='run' requests input."""
    if mode not in _MODES:
        raise ValueError("mode must be preview, plan or run")
    if not isinstance(steps, (list, tuple)) or not 1 <= len(steps) <= 12:
        raise ValueError("expected a batch of 1 to 12 steps")
    normalized = []
    for item in steps:
        if not isinstance(item, dict) or not _FIELDS.issuperset(item):
            raise ValueError("invalid step or unknown field")
        normalized.append(step(**item))
    if len(normalized)>1 and any("ALT" in s.get("keys", ()) for s in normalized):
        raise ValueError("alt-click must be the only step")
    if sum(s["ms"] + s["gap_ms"] for s in normalized) > 6000:
        raise ValueError("batch exceeds 6000 ms including gaps")
    result = _host(mode, {"steps": normalized})
    if mode == "run":
        n = len(normalized)
        if (result.get("mode") != "run" or "vision" in result or result.get("released") is not True
                or result.get("stop_unconfirmed") or any(
                    type(result.get(k)) is not int or result[k] != n for k in ("submitted", "completed"))):
            raise DragonError({"ok": False, "error": "incomplete_receipt", "state": "unknown",
                               "receipt": result})
    return result


class _Parser(argparse.ArgumentParser):
    def error(self, message):
        raise ValueError(message)


def _cli(argv):
    mode = "preview"
    if argv and argv[0] in _MODES:
        mode, argv = argv[0], argv[1:]
    elif argv == ["status"]:
        return status()
    elif argv == ["open"]:
        return open_game()
    elif argv == ["probe"]:
        return probe()
    elif argv == ["stop"]:
        return stop()
    elif argv == ["watch"]:
        return watch()
    elif argv == ["route"]:
        return route()
    elif argv == ["story-watch"]:
        return story_watch()
    parser = _Parser(
        prog="dragon.py [preview|plan|run]", allow_abbrev=False,
        description="Default preview. Standalone commands: status, open, probe, stop, watch, route, story-watch.",
    )
    commands = parser.add_subparsers(dest="action", required=True)
    press = commands.add_parser("key", allow_abbrev=False)
    press.add_argument("chord", help="e.g. F or W+SHIFT")
    press.add_argument("--dx", type=int, default=0)
    press.add_argument("--dy", type=int, default=0)
    press.add_argument("--button", choices=["none", "left", "right"], default="none")
    mouse = commands.add_parser("move", allow_abbrev=False)
    mouse.add_argument("dx", type=int)
    mouse.add_argument("dy", type=int)
    alt = commands.add_parser("alt-click", allow_abbrev=False)
    alt.add_argument("dx", type=int)
    alt.add_argument("dy", type=int)
    alt.add_argument("--ms", type=int, default=1000)
    commands.add_parser("wheel", allow_abbrev=False).add_argument("ticks", type=int)
    tap = commands.add_parser("click", allow_abbrev=False)
    tap.add_argument("button", choices=["left", "right"], nargs="?", default="left")
    for sub in (press, mouse, tap):
        sub.add_argument("--ms", type=int, default=80)
    commands.add_parser("dialogue").add_argument("count", type=int, nargs="?", default=1)
    travel = commands.add_parser("straight", allow_abbrev=False)
    travel.add_argument("ms", type=int)
    travel.add_argument("--sprint", action="store_true")
    commands.add_parser("batch").add_argument("file", help="UTF-8 JSON file, or - for stdin")
    commands.add_parser("combat", help="Offline preview or explicit run only")
    commands.add_parser("combo", help="One local E Q and normal attack cycle")
    commands.add_parser("story", help="Offline preview or explicit run only")
    args = vars(parser.parse_args(argv))
    action = args.pop("action")
    if action == "combo":
        return combo(mode=mode)
    if action == "combat":
        return combat(mode=mode)
    if action == "story":
        return story(mode=mode)
    if action == "batch":
        source = args["file"]
        raw = sys.stdin.buffer.read() if source == "-" else Path(source).read_bytes()
        obj = json.loads(raw.decode("utf-8-sig"), object_pairs_hook=_unique)
        if not isinstance(obj, dict) or set(obj) != {"steps"}:
            raise ValueError("batch expects a JSON object with only a steps array")
        steps = obj["steps"]
    elif action == "dialogue":
        steps = dialogue(**args)
    elif action == "straight":
        steps = straight(**args)
    else:
        steps = [{"key": key, "move": move, "click": click, "alt-click": alt_click,
                  "wheel": wheel}[action](**args)]
    return execute(steps, mode=mode)


def main(argv=None):
    try:
        args = sys.argv[1:] if argv is None else list(argv)
        if args == ["combat-session"]:
            return combat_session()
        reply = _cli(args)
        code = 0
    except DragonError as exc:
        reply, code = exc.response, exc.returncode
    except (OSError, ValueError) as exc:
        reply, code = {"ok": False, "error": "invalid_request", "message": str(exc)}, 2
    print(json.dumps(reply, ensure_ascii=False))
    return code


if __name__ == "__main__":
    sys.stdout.reconfigure(encoding="utf-8")
    sys.exit(main())
