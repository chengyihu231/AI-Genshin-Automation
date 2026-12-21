"""Local, versioned Genshin notes. No game, device or network I/O."""
import argparse
import json
import os
import re
import sys
import tempfile
from datetime import date
from pathlib import Path


ROOT = Path(__file__).resolve().parents[1] / "references"
FILES = {"zh": ROOT / "techniques.json", "en": ROOT / "techniques.en.json"}
FIELDS = ("id", "topic", "title", "when", "steps", "verify", "stop", "status", "evidence")
STATUS = {"zh": ("实测", "教学", "待验证"), "en": ("tested", "taught", "unverified")}


def unique_keys(pairs):
    result = {}
    for key, value in pairs:
        if key in result:
            raise ValueError(f"Duplicate JSON field / 重复字段 {key}")
        result[key] = value
    return result


def decode(raw):
    return json.loads(raw.decode("utf-8-sig"), object_pairs_hook=unique_keys)


def validate(item, lang="zh"):
    if not isinstance(item, dict) or set(item) != set(FIELDS):
        raise ValueError("Required fields / 必需字段 " + ", ".join(FIELDS))
    for field in FIELDS:
        values = item[field] if field == "steps" else [item[field]]
        if not isinstance(values, list) or not values or any(
            not isinstance(v, str) or not v.strip() for v in values
        ):
            raise ValueError(f"{field} requires nonempty text (a list for steps) / 字段不能为空，steps 为文本列表")
    if not re.fullmatch(r"[a-z][a-z0-9]*(?:-[a-z0-9]+)*", item["id"]):
        raise ValueError("Use a lowercase slug / id 请用小写英文短名，允许数字和单连字符")
    if item["status"] not in STATUS[lang]:
        raise ValueError("Allowed status / 状态仅支持 " + ", ".join(STATUS[lang]))


def index(data, lang="zh"):
    if (not isinstance(data, dict) or set(data) != {"schema", "records"}
            or data["schema"] != 1 or not isinstance(data["records"], list)):
        raise ValueError("Unsupported schema / 技巧库结构或版本不受支持")
    by_id = {}
    for record in data["records"]:
        if not isinstance(record, dict) or set(record) != {"date", "rev", "skill"}:
            raise ValueError("Invalid revision / 修订记录格式不对")
        date.fromisoformat(record["date"])
        item = record["skill"]
        validate(item, lang)
        history = by_id.setdefault(item["id"], [])
        if type(record["rev"]) is not int or record["rev"] != len(history) + 1:
            raise ValueError(f"{item['id']} must start at revision 1 without gaps / 版本号必须从 1 连续递增")
        history.append(record)
    titles = set()
    for history in by_id.values():
        title = history[-1]["skill"]["title"].strip().casefold()
        if title in titles:
            raise ValueError("Title already exists / 已有同名技巧，请找到原 id 修订")
        titles.add(title)
    return by_id


def save(data, original, lang):
    # Serialize writers and reject stale previews without touching the old file.
    db = FILES[lang]
    lock = db.with_suffix(".lock")
    with lock.open("x", encoding="utf-8") as handle:
        handle.write(str(os.getpid()))
    tmp = None
    try:
        if db.read_bytes() != original:
            raise ValueError("Catalog changed, reload first / 学习期间资料已变更，请重新读取后再合并")
        with tempfile.NamedTemporaryFile(dir=db.parent, delete=False, mode="w",
                                         encoding="utf-8", newline="\n") as f:
            tmp = Path(f.name)
            json.dump(data, f, ensure_ascii=False, indent=2)
            f.write("\n")
            f.flush()
            os.fsync(f.fileno())
        index(decode(tmp.read_bytes()), lang)
        os.replace(tmp, db)
    finally:
        if tmp is not None:
            tmp.unlink(missing_ok=True)
        lock.unlink(missing_ok=True)


def learn(args, data, catalog, original):
    item = decode(sys.stdin.buffer.read() if args.file == "-" else Path(args.file).read_bytes())
    validate(item, args.lang)
    history = catalog.get(item["id"], [])
    previous = history[-1]["skill"] if history else None
    if item == previous:
        return {"result": "unchanged", "id": item["id"], "rev": len(history)}
    if args.base != len(history):
        raise ValueError(f"Review current revision / 重新核对当前版本 --base {len(history)}")
    unverified = STATUS[args.lang][-1]
    if previous and previous["status"] != unverified and item["status"] == unverified:
        raise ValueError("Keep unverified ideas separate / 未经验证的推测不可替代原技巧")
    record = {"date": date.today().isoformat(), "rev": len(history) + 1, "skill": item}
    data["records"].append(record)
    index(data, args.lang)
    if args.apply:
        save(data, original, args.lang)
    return {"result": "saved" if args.apply else "preview", "before": previous, "after": record}


def run():
    cli = argparse.ArgumentParser(description=__doc__)
    cli.add_argument("--lang", choices=tuple(FILES), default="zh", help="Catalog / 技巧库 (zh or en)")
    commands = cli.add_subparsers(dest="op", required=True)
    commands.add_parser("check")
    commands.add_parser("list")
    commands.add_parser("find").add_argument("text")
    show = commands.add_parser("show")
    show.add_argument("id")
    show.add_argument("--edit", action="store_true", help="Editable fields only / 仅输出可编辑字段")
    commands.add_parser("history").add_argument("id")
    put = commands.add_parser("learn")
    put.add_argument("file", help="One UTF-8 JSON object or - for stdin / 一条技巧，- 代表标准输入")
    put.add_argument("--base", type=int, default=0, help="Expected revision / 修订时填写已读取的版本")
    put.add_argument("--apply", action="store_true", help="Save locally / 写入本地技巧库，默认只预览")
    args = cli.parse_args()
    original = FILES[args.lang].read_bytes()
    data = decode(original)
    catalog = index(data, args.lang)
    if args.op == "check":
        return {"schema": data["schema"], "skills": len(catalog), "records": len(data["records"])}
    if args.op == "learn":
        return learn(args, data, catalog, original)
    if args.op in ("show", "history"):
        if args.id not in catalog:
            raise ValueError("Unknown technique / 没有这条技巧，请用 list 或 find 查询")
        history = catalog[args.id]
        if args.op == "history":
            return history
        return history[-1]["skill"] if args.edit else history[-1]
    rows = []
    for history in catalog.values():
        record = history[-1]
        item = record["skill"]
        if args.op == "find" and args.text.casefold() not in json.dumps(
                list(item.values()), ensure_ascii=False).casefold():
            continue
        rows.append({k: item[k] for k in ("id", "topic", "title", "status")} | {"rev": record["rev"]})
    return rows


if __name__ == "__main__":
    sys.stdout.reconfigure(encoding="utf-8")
    sys.stderr.reconfigure(encoding="utf-8")
    try:
        print(json.dumps(run(), ensure_ascii=False, indent=2))
    except (OSError, ValueError, TypeError) as exc:
        print(f"Error / 未完成操作: {exc}", file=sys.stderr)
        sys.exit(1)
