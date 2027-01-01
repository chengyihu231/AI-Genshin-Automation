# 本地战斗观察 / Local combat vision

**实验功能，先校准。** 先核对 HUD 和候选条形状，再用[本地卷积网络](Vision.md)打分。仅采集前台《原神》客户区在显示器上的可见矩形，可能包含覆盖层。像素留在内存，不保存截图、不上传、不读游戏内存。支持 16:9 客户区、四人队伍、默认 PC 键位和 HUD 布局。每次更换检测逻辑后重新校准。缩放、画质、遮挡、独占全屏或特殊队伍可能导致漏检或误判。

**Experimental. Calibrate first.** The CNN scores candidate patches after the HUD checks. Frames remain in memory. No screenshots are saved or uploaded and no game memory is read. Recalibrate after changes to the detector. Other 16:9 client sizes are accepted. Scaling, graphics, obstructions, exclusive fullscreen or unusual parties may cause misses or false positives.

## 调用方式 / Entry points

在 DragonLink 目录运行 Build.ps1 后使用。下面的预演不读屏、不连板。Build the host with Build.ps1 in this directory. This preview needs no screen or board.

```powershell
# Check the public classifier on synthetic input. No game or board needed.
.\Watch.ps1 -SelfTest
python -B skill/controller.py preview combat
python -B skill/controller.py preview combo
```

**确认是否运行。** `-SelfTest` 让公开版 `hud-combat-cnn-green7-synthetic` 对两张合成图打分，检查参数量和判定方向。公开版权重只用合成样本训练，不含私有实战版。两种预演都只显示策略。实测时先看 `samples`（采样帧）、`cnn_frames`（进入网络的帧）、`cnn_evaluations`（候选评分次数），再看 `reason` 和 `submitted`。采集到画面却没有合格候选时，网络可以一次都没运行。会话空闲只保留串口，不在后台采集或攻击。

**Check execution.** The self-test scores two synthetic crops. The public model uses synthetic training data only. Private gameplay weights are excluded. Both previews only describe the policy. Compare sampled frames, frames that reached inference, individual evaluations, the stop reason and actual submissions. An idle serial session neither observes nor attacks.

| 控制器 / Controller | Python SDK | 实际效果 / Behavior |
| --- | --- | --- |
| `combat` 或 `preview combat` | `dragon.combat()` | 仅返回本地策略。Offline policy description. |
| `watch` | `dragon.watch()` | 约 4 秒只读，显示若允许普攻会如何判断。无串口、无发键。Read-only for about four seconds. Reports hypothetical taps without opening a port. |
| `run combat` | `dragon.combat(mode="run")` | 仅明确获准、校准通过、已在普通小怪近身攻击范围时用。执行一轮，最多 8 次左键。After authorization and calibration, one burst of up to eight left taps with an ordinary enemy already in reach. |
| `combo` 或 `preview combo` | `dragon.combo()` | 离线预演。核对 `vision.policy="eq-normal-v1"` 及 `sequence="E Q left*6"`。Offline preview of the optional skill sequence. |
| `run combo` | `dragon.combo(mode="run")` | 明确授权使用技能后单独执行一轮。E、Q 各最多一次，随后最多 6 次左键。One explicitly authorized round with at most one E, one Q and six normal attacks, in order. |
| `combat-session` | `dragon.combat_session()` | 当前交互进程短时保持串口。启动、空闲、状态查询都不发按键。Keep the port open within an attached session. Starting, waiting and checking status send no HID input. |

手动校准可运行 `./Watch.ps1`，五秒内切回游戏，观察结束后再回终端看报告。脚本不切窗口。助手从不抢焦点的环境直接用 `watch`。单独调用 `watch` 和实战模式均要求游戏已在前台。先在无怪处，再在靠近一只普通小怪、镜头对准时分别观察。比对血条、槽位和敌人位置。无怪时模拟出手必须为零。换角色、换队形或显示设置后重新核对。没有看到目标或者与画面不符，停在观察模式。

For manual calibration run `./Watch.ps1`, switch back to the game within five seconds and return to the terminal after sampling. Direct watch and live commands require the game in front. First check a quiet area for zero predicted attacks. Then face one nearby regular enemy and compare HP, party slot and bar location with the screen. Recheck after changing characters, party or display settings. Stay read-only if any signal disagrees.

## 决策边界 / Decision limits

- 两种模式每轮最多 4 秒、8 次输入，目标采样间隔 25 毫秒。起手最多等 300 毫秒，连续两帧确认居中单目标、画面有变化且分数均达到 70。每次输入均做板端预检、重新采样并核对前台和光标。仅 RP2040 发键，每步核对松键。左键按 60 毫秒，松开后至少等 300 毫秒。
- Both modes allow up to 4 seconds and 8 inputs per round, targeting 25 ms sampling. Wait at most 300 ms for acquisition. Require two changing views of one centered bar scoring at least 70. Before each input, check the board plan, obtain another valid frame and verify focus and cursor position. Only the RP2040 sends inputs. Verify each release. Left taps last 60 ms with at least 300 ms after release.
- `combo` 是独立的本地规则。先确认单只普通敌人在攻击范围内。E、Q 各按 70 毫秒，松开后分别至少等 710、660 毫秒。技能后伤害数字遮挡血条时只观察，观察期限取“首次丢条后 150 毫秒”和“最近一次技能松开后 800 毫秒”中较晚者。连续两帧重新确认同一目标才可继续，不能靠预测补按。
- `combo` is a standalone local rule. Confirm one regular enemy in reach. Hold E and Q for 70 ms each, then wait at least 710 ms after E release and 660 ms after Q release. During a missing bar, observe only until the later of 150 ms after first loss or 800 ms after the latest skill release. Resume only after two fresh frames confirm the same target. Never fire from prediction.
- 参考画面 1600×900。起手纵坐标至少 175，锁定后跳跃可跟至 158。红段宽度不足 44 时，需沿用已确认轨迹，或连续两帧独立核对完整血槽宽度至少 44、灰底边界、等级字样及颜色。红段最窄 16，每帧用真实像素评分。普攻后丢条只观察 150 毫秒。预检后复核失败直接结束。每轮重新找目标。
- At 1600×900 acquire at y ≥175 and follow jumps to y=158 after lock. Red fills 16–43 units wide need an existing track or two distinct observations of a full track at least 44 units wide with a consistent gray end, edges, color and centered label. Score actual pixels on each frame. After a normal attack the loss window is 150 ms. A failed post-plan check ends the burst. Tracking starts fresh each round.
- 血量估计低于 55%、较本轮峰值下降至少 12 个百分点、血条候选持续消失或不唯一、角色变化、界面不清、画面停滞、超时、失焦或回执异常时停。按住 **F12** 或独立执行 `python -B skill/controller.py stop` 急停。不要同时操作。已发出的点击无法撤回。
- Stop on estimated HP below 55%, a drop of at least 12 percentage points from the burst peak, sustained loss or multiple bars, slot changes, unclear HUD, stalls, timeout, focus loss or bad receipts. Hold **F12** or separately issue `python -B skill/controller.py stop`. Do not share control. Sent clicks cannot be recalled.
- 模型仅为血条候选打分，无法识别怪物身份、攻击距离、招式、确切冷却、能量或玩家全部输入。两种模式均不移动、切人、治疗或闪避。仅 `run combo` 尝试技能。提交按键后要看新画面确认技能生效、命中和击杀。
- The model scores bar candidates. It cannot determine enemy identity, reach, attacks, exact cooldowns, energy or all manual interventions. Neither mode moves, switches, heals or dodges. Only `run combo` attempts skills. Verify casts, hits and defeats on a fresh screen.

## 短时常驻 / Attached session

常驻会话仅支持普攻策略。使用 `combo` 前先发送 `close` 并核对 `CLOSED`。The attached session supports normal attacks only. Send `close` and verify `CLOSED` before using the standalone combo.

`python -B skill/controller.py combat-session` 在同一进程的标准输入输出上逐行交互。每个 `combat-ready` 返回一次性 token。发送 `status <token>` 仅复核板子，`watch <token>` 只观察，`run combat <token>` 执行一次已授权战斗。不要预排下一条。收到回执后检查最新游戏画面，再决定是否使用新 token。发送 `close` 结束，确认 CLOSED 后再调用其他模式。30 秒空闲、120 秒总时限或 10 次请求后不再接受新请求。失焦、F12、独立 stop、断线或旧 token 终止会话。没有启动项或网络监听。

The console takes one line per fresh ready token. Use `status <token>`, `watch <token>` or explicitly `run combat <token>` after visual review. Recheck each receipt and scene. Never queue commands. Send `close` and verify CLOSED before other modes. No new requests after 30 s idle, 120 s total or 10 requests. Loss of focus, F12, stop, disconnect or a stale token ends the session. No network listener or startup service.

首次连接耗时见 `cold_setup_ms`，复用后每次重新握手、核对待机耗时见 `board_setup_ms`。每次独立计数。字段 `edge_frames`、`reacquired`、`bar_width`、`tracked_short_bar` 分别表示边沿跟踪帧数、重新确认次数、红条宽和短条跟踪状态。

Compare initial `cold_setup_ms` to per-request `board_setup_ms` for a fresh handshake and idle check. Counts are per request. Edge frames, reacquisitions, red fill width and short-bar tracking help diagnose losses.

## 如何看报告 / Reading the receipt

血条被遮住或中心候选评分短暂下降时只观察，重新确认后才可能出手。`post_tap_jumps` 记录按键松开后首帧检测到的大幅跳跃。仅允许一次短间隔内的高分连续目标，之后仍须复核。它不统计命中。

Missing or briefly uncertain centered bars pause attacks. `post_tap_jumps` counts larger displacements accepted on the first sample after release for a high-confidence track. Each still requires confirmation before another tap. This field does not count hits.

先看 `ok`。实际攻击要求 `mode=run`、`vision.shadow=false`、`submitted=completed=vision.decisions`、无未确认停止。大于零时 `released=true`，零次时为 null。零次可能是主动保护，不能自动重复。校准模式中 `decisions` 为模拟次数，提交数始终为零。首次不满足条件后本轮不重新武装，只读模式仍继续统计画面。

Check success and matching live counts. Positive counts require release confirmation. Zero actions leave release null. Never replay a blocked or uncertain result. In watch mode decisions are hypothetical and submissions are always zero. After the first veto watch keeps collecting frames without rearming.

| 字段 / Field | 含义 / Meaning |
| --- | --- |
| `vision.last` | 末帧估算血量百分比、出战槽位、技能按键框、敌方候选条数（2 表示至少两个）、目标在 1600×900 参考坐标中的位置。Last estimated HP, slot, action keycaps, bar count capped at two and reference coordinates. |
| `e_bright_pct`, `q_color_pct` | 图标亮部与色彩比例，仅供校准。Icon brightness and saturation proxies only. |
| `vision.reason`, `states`, `events` | 停止原因、状态统计与关键事件。Stop reason, counts and key events. |
| `vision.policy`, `vision.events[].action` | 连招核对 `eq-normal-v1`，只读出 `state="released"` 的动作，顺序必须是 `E Q left×6` 从头开始的连续部分，允许零次。For combo, released actions must match a prefix of the sequence, including an empty prefix. |
| `vision.changed_frames` | 统计识别出界面的帧间中央场景变化，包括无怪时。若游戏在动但这里持续为零，或切人后槽位不符，停止实战并重查采集。Counts changes between valid scene samples even without a target. Stay read-only if a moving scene appears frozen or the party slot disagrees. |
| `board_setup_ms`, `frame_p95_ms`, `first_decision_ms` | 顶层串口准备时间、视觉报告内采集加识别的第 95 百分位、从采样开始到首次决策的时间（-1 为未触发）。Connection setup, frame acquisition plus analysis p95, first decision after sampling began (-1 if none). |
| `events[].plan_to_down_ms`, `cycle_ms` | 从预检到按下回执、从决策到松开回执，均不代表游戏已命中。Plan to DOWN and decision to release. Neither measures a hit in the game. |
