# 本地战斗观察 / Local combat vision

**实验功能，先校准。** 按颜色、形状、位置和相邻帧变化判断。仅采集前台《原神》客户区在显示器上的可见矩形，可能包含覆盖层。像素留在内存，不保存截图、不上传、不读游戏内存。支持 16:9 客户区、四人队伍、默认 PC 键位和 HUD 布局。1600×900 窗口模式已完成无怪实测。缩放、画质、遮挡、独占全屏或特殊队伍可能导致漏检或误判。

**Experimental. Calibrate first.** The reader checks colors, shapes, positions and motion in the visible foreground game client rectangle on the display. Overlays may appear. Frames remain in memory. No screenshots are saved or uploaded and no game memory is read. A quiet scene was tested with a 1600×900 window, four party members and the default PC HUD. Other 16:9 client sizes are accepted. Scaling, graphics, obstructions, exclusive fullscreen or unusual parties may cause misses or false positives.

## 三种入口 / Entry points

在 DragonLink 目录运行 Build.ps1 后使用。下面的预演不读屏、不连板。Build the host with Build.ps1 in this directory. This preview needs no screen or board.

```powershell
python -B skill/controller.py preview combat
```

| 控制器 / Controller | Python SDK | 实际效果 / Behavior |
| --- | --- | --- |
| `combat` 或 `preview combat` | `dragon.combat()` | 仅返回本地策略。Offline policy description. |
| `watch` | `dragon.watch()` | 约 4 秒只读，显示若允许普攻会如何判断。无串口、无发键。Read-only for about four seconds. Reports hypothetical taps without opening a port. |
| `run combat` | `dragon.combat(mode="run")` | 仅明确获准、校准通过、已在普通小怪近身攻击范围时用。执行一轮，最多 8 次左键。After authorization and calibration, one burst of up to eight left taps with an ordinary enemy already in reach. |

手动校准可运行 `./Watch.ps1`，五秒内切回游戏，观察结束后再回终端看报告。脚本不切窗口。助手从不抢焦点的环境直接用 `watch`。单独调用 `watch` 和实战模式均要求游戏已在前台。先在无怪处，再在靠近一只普通小怪、镜头对准时分别观察。比对血条、槽位和敌人位置。无怪时模拟出手必须为零。换角色、换队形或显示设置后重新核对。没有看到目标或者与画面不符，停在观察模式。

For manual calibration run `./Watch.ps1`, switch back to the game within five seconds and return to the terminal after sampling. Direct watch and live commands require the game in front. First check a quiet area for zero predicted attacks. Then face one nearby regular enemy and compare HP, party slot and bar location with the screen. Recheck after changing characters, party or display settings. Stay read-only if any signal disagrees.

**无怪校准**　先看有效画面数 `hud_frames>0`，核对血量和出战槽位。场景明显在动时 `changed_frames` 也应增加。无怪时要求 `bar_frames=0`、`decisions=0` 且 `submitted=0`。首次否决后本轮不再尝试出手，即使之后误检了血条，模拟次数也可能为零。参见[两轮只读观察和实战尝试](../docs/field-notes/2026-12-26.md)。

**Quiet-scene calibration** requires valid HUD frames, the correct HP and slot, and changes when the scene visibly moves. Check `hud_frames>0`, `bar_frames=0`, `decisions=0` and `submitted=0`. A veto prevents further decisions for that call, so a late false detection could still produce zero decisions. See the [observation and live attempt results](../docs/field-notes/2026-12-26.md).

## 决策边界 / Decision limits

- 每轮只打开一次串口。连接后约 4 秒，目标间隔 50 毫秒。至少两次观察到居中的同一候选条且场景有变化，才做板端预检。预检后再次采样，检查焦点和光标位置。仅 RP2040 发出 60 毫秒左键，收到松键回执后至少间隔 420 毫秒。下一次重新看画面，无重发、无后台常驻。
- A live burst reuses one serial connection. It targets a 50 ms sampling interval for about four seconds after setup. Require two changing views of one centered bar, a board plan, another frame, focus and a centered game cursor. Only the RP2040 sends 60 ms left taps. Wait for release plus at least 420 ms before the next tap. No replay or resident service.
- 血量估计低于 55%、较本轮峰值下降至少 12 个百分点、血条候选消失或不唯一、角色变化、界面不清、画面停滞、超时、失焦或回执异常时停。按住 **F12** 或独立执行 `python -B skill/controller.py stop` 急停。不要同时操作。已发出的点击无法撤回。
- Stop on estimated HP below 55%, a drop of at least 12 percentage points from the burst peak, missing or multiple bars, slot changes, unclear HUD, stalls, timeout, focus loss or bad receipts. Hold **F12** or separately issue `python -B skill/controller.py stop`. Do not share control. Sent clicks cannot be recalled.
- 不识别怪物身份、攻击距离、招式、确切冷却或玩家全部输入，不移动、不自动放技能、切人、治疗或闪避。战斗结束与否仍要重新看画面。禁止将候选条当成确认命中。
- The detector cannot determine identity, reach, attack patterns, exact cooldowns or all manual interventions. No movement, skills, switches, healing or evasion. Confirm hits and encounter changes visually.

## 如何看报告 / Reading the receipt

先看 `ok`。实际攻击要求 `mode=run`、`vision.shadow=false`、`submitted=completed=vision.decisions`、无未确认停止。大于零时 `released=true`，零次时为 null。零次可能是主动保护，不能自动重复。校准模式中 `decisions` 为模拟次数，提交数始终为零。首次不满足条件后本轮不重新武装，只读模式仍继续统计画面。

Check success and matching live counts. Positive counts require release confirmation. Zero actions leave release null. Never replay a blocked or uncertain result. In watch mode decisions are hypothetical and submissions are always zero. After the first veto watch keeps collecting frames without rearming.

| 字段 / Field | 含义 / Meaning |
| --- | --- |
| `vision.last` | 末帧估算血量百分比、出战槽位、技能按键框、敌方候选条数（2 表示至少两个）、目标在 1600×900 参考坐标中的位置。Last estimated HP, slot, action keycaps, bar count capped at two and reference coordinates. |
| `e_bright_pct`, `q_color_pct` | 图标亮部与色彩比例，仅供校准。Icon brightness and saturation proxies only. |
| `vision.reason`, `states`, `events` | 停止原因、状态统计与关键事件。Stop reason, counts and key events. |
| `vision.changed_frames` | 统计识别出界面的帧间中央场景变化，包括无怪时。若游戏在动但这里持续为零，或切人后槽位不符，停止实战并重查采集。Counts changes between valid scene samples even without a target. Stay read-only if a moving scene appears frozen or the party slot disagrees. |
| `board_setup_ms`, `frame_p95_ms`, `first_decision_ms` | 顶层串口准备时间、视觉报告内采集加识别的第 95 百分位、从采样开始到首次决策的时间（-1 为未触发）。Connection setup, frame acquisition plus analysis p95, first decision after sampling began (-1 if none). |
| `events[].plan_to_down_ms`, `cycle_ms` | 从预检到按下回执、从决策到松开回执，均不代表游戏已命中。Plan to DOWN and decision to release. Neither measures a hit in the game. |
