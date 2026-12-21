# 本地学习 · Local learning

使用 Python 3.9+ 标准库。中英文库彼此独立，默认中文，英文在操作前加 `--lang en`。只读检索和学习不访问设备。公开版以同一组 id 对齐双语技巧，首次发行从 rev 1 起。个人修订仅写入所选语言的本地 JSON 文件。

The catalog uses Python 3.9+ and the standard library. The two languages share technique IDs at release. Each catalog has its own revision history starting at 1. Chinese is the default. Use `--lang en` before the subcommand for English. Updating a record only changes the selected local file. No device or network access is involved.

```powershell
python -X utf8 scripts/techniques.py check
python -X utf8 scripts/techniques.py find 七七
python -X utf8 scripts/techniques.py show qiqi-heal
python -X utf8 scripts/techniques.py --lang en list
python -X utf8 scripts/techniques.py --lang en find healing
python -X utf8 scripts/techniques.py --lang en show qiqi-heal --edit
python -X utf8 scripts/techniques.py --lang en history qiqi-heal
```

先查重，修改时沿用最新 id 和原步骤。查看 show 的 rev，再用 `show ID --edit` 的九字段对象准备一个 UTF-8 JSON 文件。新条目使用新 id 和 base 0。不要放脚本、账号、聊天原文、凭据或个人标识。

Look up related entries first. Inspect the current rev with show. Save the nine editable fields from `show ID --edit` as a UTF-8 JSON object. Retain the ID and valid prior steps for revisions. New records use a new ID and base 0. Exclude executable instructions, accounts, conversations, credentials and personal identifiers.

| 字段 / Field | 内容 / Content |
| --- | --- |
| id | 小写英文短名 / lowercase slug |
| topic, title | 主题、唯一标题 / topic and unique title |
| when | 前提及画面 / conditions and visible scene |
| steps | 非空字符串列表 / nonempty array of natural-language steps |
| verify, stop | 可观察的结果和停止条件 / visible success and stop conditions |
| status | 中文 `实测`、`教学`、`待验证` / English `tested`, `taught`, `unverified` |
| evidence | 观察依据和有效范围 / evidence and limits |

例中 base 1 仅适用于当前版本确实为 1 时。先核对预览再写入。若已变化，重读后合并。新猜测单独写，不能用未验证方法覆盖旧技巧。The example assumes revision 1. Inspect the preview before applying. Re-read after a conflict. Keep hypotheses separate from existing verified guidance.

```powershell
python -X utf8 scripts/techniques.py --lang en learn lesson.json --base 1
python -X utf8 scripts/techniques.py --lang en learn lesson.json --base 1 --apply
python -X utf8 scripts/techniques.py --lang en check
python -X utf8 scripts/techniques.py --lang en show qiqi-heal
```

撤销时取 history 中的旧 skill 对象，按当前版本预览并重新提交。不要覆盖整库。To undo an edit, extract the earlier skill object from history, review it against the current record and submit it as a new revision.
