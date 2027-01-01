"""genshin-dragon -> locally installed DragonLink SDK. No text-to-command eval."""
import importlib.util
import json
import os
from pathlib import Path
import sys

# Calibrate against the minimap for your camera sensitivity.
TURN_UNITS_PER_90 = 960


def locate_sdk(script, home):
    """Resolve explicit trusted installation or one of the two repository layouts."""
    if home:
        root = Path(home)
        if not root.is_absolute() or root.drive.startswith("\\\\"):
            raise ValueError("DRAGONLINK_HOME must be an absolute local directory")
    else:
        parent = Path(script).resolve().parent
        if parent.name == "skill" and parent.parent.name == "DragonLink":
            root = parent.parent
        elif (parent.name == "scripts" and parent.parent.name == "genshin-dragon"
              and parent.parent.parent.name == "skills"):
            root = parent.parent.parent.parent / "DragonLink"
        else:
            raise ValueError("Set DRAGONLINK_HOME to your trusted DragonLink directory")
    path = root / "python" / "dragon.py"
    if not path.is_file():
        raise ValueError("SDK unavailable. Set DRAGONLINK_HOME to your trusted DragonLink directory")
    return path


PRESS = {
    "track": "V", "map": "M", "backmenu": "ESC", "interact": "F",
    "jump": "W+SPACE", "glide": "SPACE", "skill": "E", "burst": "Q",
    "grapple": "T", "drop": "X", "quests": "J", "pack": "B", "aim": "R",
}
WALK = {"forward": "W", "back": "S", "left": "A", "right": "D", "sprint": "W+SHIFT"}


def translate(args):
    if args in (["status"], ["stop"], ["probe"], ["open"], ["watch"], ["route"], ["story-watch"], ["combat-session"]):
        return args
    mode = "preview"
    if args and args[0] in ("preview", "plan", "run"):
        mode, args = args[0], args[1:]
    if not args:
        raise ValueError("Expected a game action")
    action, rest = args[0], args[1:]
    if action in ("combat", "combo", "story") and not rest and mode in ("preview", "run"):
        return [mode, action]
    if action == "turn":
        if len(rest) != 1 or not rest[0].isascii() or not rest[0].removeprefix("-").isdecimal():
            raise ValueError("Use integer degrees -90..90")
        degrees = int(rest[0])
        if not 1 <= abs(degrees) <= 90:
            raise ValueError("Turn once by 1..90 degrees, then observe again")
        dx = round(degrees * TURN_UNITS_PER_90 / 90)
        return [mode, "move", str(dx), "0", "--ms", str(max(120, abs(dx)//2))]
    if action == "charge":
        if len(rest) != 1 or not rest[0].isascii() or not rest[0].isdecimal():
            raise ValueError("Charge requires one duration in ms")
        return [mode, "click", "left", "--ms", rest[0]]
    if action in WALK:
        if len(rest) != 1 or not rest[0].isascii() or not rest[0].isdecimal():
            raise ValueError("Walking requires one duration in ms")
        ms = int(rest[0])
        limit = 6000 if action in ("forward", "sprint") else 2500
        if not 20 <= ms <= limit:
            raise ValueError(f"{action} requires 20..{limit} ms")
        if ms > 2500:
            return [mode, "straight", str(ms)] + (["--sprint"] if action == "sprint" else [])
        return [mode, "key", WALK[action], "--ms", rest[0]]
    if action == "slot":
        if len(rest) != 1 or rest[0] not in ("1", "2", "3", "4"):
            raise ValueError("Use the currently observed slot 1..4")
        return [mode, "key", rest[0]]
    if action in PRESS and not rest:
        return [mode, "key", PRESS[action]]
    if action == "attack" and not rest:
        return [mode, "click", "left"]
    if action in ("key", "click", "move", "dialogue", "batch", "alt-click", "wheel"):
        return [mode] + args
    raise ValueError("Unsupported action or arguments")


def main(argv):
    try:
        command = translate(argv)
        path = locate_sdk(__file__, os.environ.get("DRAGONLINK_HOME"))
        spec = importlib.util.spec_from_file_location("dragon", path)
        sdk = importlib.util.module_from_spec(spec)
        spec.loader.exec_module(sdk)
    except (ValueError, OSError, ImportError) as exc:
        print(json.dumps({"ok": False, "error": str(exc), "submitted": 0}))
        return 2
    return sdk.main(command)


if __name__ == "__main__":
    sys.stdout.reconfigure(encoding="utf-8")
    sys.exit(main(sys.argv[1:]))
