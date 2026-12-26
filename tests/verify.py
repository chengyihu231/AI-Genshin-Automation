"""Portable offline validation. No network or USB. / 离线验证，不联网或访问设备。"""
import json
from pathlib import Path
import re
import subprocess
import sys

ROOT = Path(__file__).resolve().parents[1]
SKILL = ROOT / "skills" / "genshin-dragon"


def check(condition, why):
    if not condition:
        raise ValueError(why)


def catalog(lang):
    cmd = [sys.executable, "-B", "-X", "utf8", str(SKILL / "scripts/techniques.py"), "--lang", lang]
    subprocess.run(cmd + ["check"], check=True)
    rows = json.loads(subprocess.check_output(cmd + ["list"]))
    return {row["id"]: (row["status"], row["rev"]) for row in rows}


def main():
    zh, en = catalog("zh"), catalog("en")
    status = {"实测": "tested", "教学": "taught", "待验证": "unverified"}
    check(zh and zh.keys() == en.keys(), "Technique IDs differ")
    for key in zh:
        check(status[zh[key][0]] == en[key][0], "Evidence mismatch: " + key)
        check(zh[key][1] == en[key][1], "Revision mismatch: " + key)
    check((ROOT / "DragonLink/skill/controller.py").read_bytes() ==
          (SKILL / "scripts/controller.py").read_bytes(), "Controller copies differ")
    for doc in ROOT.rglob("*.md"):
        if ".git" in doc.parts:
            continue
        for ref in re.findall(r"\]\(([^)\s]+)\)", doc.read_text(encoding="utf-8")):
            ref = ref.partition("#")[0]
            if ref and not ref.startswith("https://"):
                target = (doc.parent / ref).resolve()
                check(ROOT in target.parents and target.exists(), f"Broken link {doc.name}: {ref}")
    print(f"OK: {len(zh)} bilingual techniques, controller parity, local links")


if __name__ == "__main__":
    main()
