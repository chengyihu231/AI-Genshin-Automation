# 本地剧情流程 · Story

`story-cnn-v1` 在电脑上运行，用 4,979 个参数区分其他画面、对白布局和回复布局。Windows 简体中文 OCR 读取台词与回复，规则负责筛除高风险场景。识别结果只在内存中用于比较，回执不含台词或截图。RP2040 负责按下和松开 F，固件没有变动。

## 调用

| 本机技能或主机脚本 | Python SDK | 行为 |
|---|---|---|
| `preview story` | `dragon.story()` | 预演，不读屏、不连接串口 |
| `story-watch` | `dragon.story_watch()` | 前台只读校准，输出模拟次数，不连板 |
| `run story` | `dragon.story(mode="run")` | 获准接手后，使用绑定的 RP2040 逐次确认普通剧情 |

仅适用于 Windows 简体中文识别可用、前台游戏、默认 16:9 键鼠界面。首次使用先分别观察一段普通对白和一处普通回复，确认 `last_kind`、`last_score`、`scene_reason` 与画面相符。选项必须有可辨认的首项高亮，识别行数一致，且所有选项都是可辨认的日常措辞。未知回复、疑似推理、消费、重要分支、画面异常或自由移动都交回会话。

在 DragonLink 目录中执行 `python -B skill/controller.py preview story` 可核对离线设置。实测和完整离线 OCR 测试需要 Windows 简体中文 OCR 组件，测试还需要微软雅黑字体。遇到 `STORY_OCR_ZH_UNAVAILABLE` 时先检查 Windows 语言组件。此时不要退回固定次数的 F 连按。

两次读屏结果一致且得分至少 80，才向板子请求预检。预检后第三次检查仍一致才发 F，按住 65 毫秒。等待松键回执后再检查画面。一次最多 8 秒、8 次，松开后至少间隔 600 毫秒。同一轮已处理过的台词与选项组合不会重复按。控制权变化、失焦、F12 或 stop 沿用主机急停。结束后没有后台任务。

`vision.handoff=true` 表示交回助手核对最新画面，不在本地猜题。仅在助手会话活跃时能接续。`false` 也要先复看新画面，不能循环重放。`dialogues` 和 `replies` 为本轮对白和回复次数。只读模式下它们仅为模拟数。板端回执不代表剧情已经推进。

## 验证范围

[训练脚本](vision/train_story.py) 只用 20,000 个合成布局训练，另以 4,500 个合成布局检查。合成版式分数不能证明真实游戏语义。另用离线生成的中文界面测试视觉判断、OCR 和规则，以及模拟串口测试停键交接。真实客户端需另行校准。特效、遮挡、主题颜色、极短文字和简繁体差异都可能导致误判。当前策略保守，未识别时由助手判断。

## English guide

The local 4,979-parameter CNN classifies the layout as dialogue, reply or other. Windows Simplified Chinese OCR reads the text. The program compares text in memory and excludes text and screenshots from receipts. The RP2040 sends individual F taps through the existing firmware.

Use the default 16:9 keyboard and mouse HUD, Simplified Chinese text and a focused client. Full offline tests also use Microsoft YaHei. If you see `STORY_OCR_ZH_UNAVAILABLE`, check the Windows Simplified Chinese OCR component and keep input disabled.

1. In the DragonLink directory, use `python -B skill/controller.py preview story` for an offline preview. This reads no screen and opens no port.
2. With permission to observe, use `story-watch` on ordinary speech and a reply menu separately. Compare `last_kind`, `last_score` and `scene_reason` with the screen. All counts are hypothetical. The host never opens a port in this mode.
3. Use `run story` only after authorization and calibration. The host requires two matching observations scoring at least 80 and a matching third check after the board plan. A reply also requires a visibly selected first row, matching row counts and familiar conversational wording in every option.
4. An accepted tap lasts 65 ms. The host checks the release and the next frame and waits at least 600 ms after release before another tap. A segment permits at most eight taps in eight seconds. Identical combinations of speech and replies are consumed once per segment. Hold F12 or issue an independent `stop` to interrupt. Focus loss stops the segment.
5. Check `vision.dialogues` and `vision.replies` against the [receipt rules](API.en.md). A handoff requires a fresh review. Puzzles, purchases, consequential decisions, free movement and unknown text return control to the caller. Even after a time limit, review the screen before considering another segment. A release receipt alone cannot confirm story progress.

The [training script](vision/train_story.py) uses 20,000 synthetic layouts and checks a separate 4,500. Synthetic fixtures and simulated receipts cannot establish accuracy on the live client. Short text can produce `weak_layout` and no tap. Overlays, visual effects, different colors or a different script also require manual review.
