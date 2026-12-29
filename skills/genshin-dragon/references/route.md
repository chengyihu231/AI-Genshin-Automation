# 什么时候按 V · When to tap V

**先看路。** 金线在脚下就沿第一段安全路面走。拐弯后短暂看不见，先转镜头看地面、楼梯和通道。小地图菱形说明目的地方向，隔着墙或有高度差时，先找能走的路。连续两次移动没有进展就停步，检查障碍、楼层和任务面板。

**Check the ground first.** Follow the first safe section of a visible trail. If it disappears around a corner, turn to inspect the ground, stairs and openings. A diamond behind a wall or on another floor gives a bearing. After two moves without progress, stop and check terrain, elevation and the journal.

## 每次判路 · Each route decision

沿用[检查时钟](checkpoints.md)。只在最新 `review` 上调用一次 `watch.route`，包括已见金线的情况。由看画面的人或助手填写字段。函数不读屏、不发键。以下为示意输入，不能照抄为实机判断。

Keep one [checkpoint clock](checkpoints.md). Call `watch.route` once on the latest reviewed frame, including when a trail is visible. The observer supplies the fields. This helper does not read pixels or send keys. The example is hypothetical.

```js
const result = watch.route({
  stage: 'Inazuma / Meet Mizuki',
  scene: 'travel',
  trail: 'visible',
  prompt: true,
  stalled: 0
})
// { decision: 'follow' }
```

| 字段 / Field | 如何判断 / Evidence |
|---|---|
| `stage` | 固定的任务名和步骤，不含米数、镜头或时间。完成一个步骤后才换。Stable quest and step, without distance, camera angle or time. Change only on a confirmed new step. |
| `scene` | `travel` 仅限安全自由移动。调时、门口交互、圈内搜索分别用 `clock`、`interaction`、`search`，各自核对提示。危险或加载时用 `blocked`。Only use `travel` for safe movement. Handle a clock, interaction or search separately. Use `blocked` for danger or loading. |
| `trail` | `visible` 已见，`absent` 看清地面且没有，`unclear` 视角不清。Visible, clearly absent or unclear. |
| `prompt` | 仅确认当前地点任务明确提示 V 追踪时为 `true`。Only true for an explicit V tracking hint on the active destination step. |
| `stalled` | 连续无进展的实际移动次数。Count unsuccessful moves, not observations. |

## 返回后接着做什么 · Next action

- `track` 是唯一附带 `ticket` 的结果。只调用一次获准的 `track`，不再调 `begin`，不与 W 连发。拿到成功松键回执后用 `watch.finish(result.ticket, receipt)`，立即重新看画面。无回执或执行失败时停下，不补按。
- `follow` 对准可走路段，`inspect` 转镜查路，`verify-quest` 停步核对目标，`recheck` 重看。其他结果转对应流程。若需另做非 V 动作，仍要检查画面有效性并按常规登记。失焦或用户接手立即停。
- 同一会话中，已见金线或已登记 V 都会阻止同一步骤反复按。只有在 J 面板明确核对同一目标的追踪状态后才传 `journal-on` 或 `journal-off`。后者解除该步限制，仍需退出面板，重新读屏再判断。切场和超时不解除。新会话先核实状态。无法加载模块时人工遵守相同规则。

- Only `track` includes a `ticket`. Call the authorized `track` controller action once without another `begin` or any movement. On confirmed release call `watch.finish(result.ticket, receipt)` and read again immediately. Stop on failure or missing confirmation.
- `follow` means face the safe path, `inspect` means look around, `verify-quest` means stop and check the objective, and `recheck` requires a new view. Handle other scenes separately. Register any non-V action normally on a valid view. Stop on focus loss or takeover.
- A visible trail or a registered tap suppresses further taps for that step in this session. Use `journal-on` or `journal-off` only for explicit tracking status of that same objective in J. Only the latter clears the guard. Close the journal and reassess on a new frame. Waiting or teleporting never clears it. Verify again on a new handoff. Apply the same rules manually if the module is unavailable.
