"""Offline example / 离线示例. Build DragonLink first. No device or game access."""
import json
from pathlib import Path
import sys

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "DragonLink" / "python"))
import dragon


def main():
    # Independent previews. These are not a sequence to play into the game.
    # 分别预演，不把这些动作拼成实机脚本。
    examples = {
        "interact": [dragon.key("F", ms=80)],
        "grapple": [dragon.key("T", ms=80)],
        "dialogue": dragon.dialogue(3),
        "move": [dragon.key("W+SHIFT", ms=600)],
        "straight": dragon.straight(5000, sprint=True),
        "select": [dragon.wheel(-1)],
        "aim": [dragon.move(40, -12, ms=150)],
        "click": [dragon.click("left")],
    }
    for name, steps in examples.items():
        receipt = dragon.execute(steps, mode="preview")
        if not (receipt.get("ok") is True and receipt.get("mode") == "preview"
                and receipt.get("submitted") == 0 and len(receipt["steps"]) == len(steps)):
            raise RuntimeError(f"Unexpected preview: {name}")
        if name == "interact" and receipt["steps"][0]["keyboard_hex"] != "0000090000000000":
            raise RuntimeError("Unexpected F report")
        if name == "grapple" and receipt["steps"][0]["keyboard_hex"] != "0000170000000000":
            raise RuntimeError("Unexpected T report")
        print(json.dumps({"example": name, "steps": receipt["steps"], "submitted": 0}))

    # Read the policy without dispatching a fixed input sequence. 仅读取策略，零提交。
    combo = dragon.combo()
    if combo["submitted"] != 0 or combo["vision"]["policy"] != "eq-normal-v1":
        raise RuntimeError("Unexpected combo policy")
    print(json.dumps({"example": "combo", "model": combo["vision"]["model"],
                      "sequence": combo["vision"]["sequence"], "submitted": 0}))


if __name__ == "__main__":
    main()
