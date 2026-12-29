# 十秒观察 · Ten-second checks

[checkpoints.mjs](../scripts/checkpoints.mjs) 只在当前调用期间维护时钟和回执状态。没有后台任务、屏幕采集、设备连接或网络操作。会话暂停或调用阻塞时可能迟到。

The helper tracks deadlines and receipts within the active session. It does not schedule background work, capture screens, connect to devices or send inputs. A blocked tool or suspended session can delay observation.

示例从技能目录运行，只演示时钟。This offline example only exercises the clock. Run it from the skill directory with Node.js.

```sh
node --input-type=module -e "import {createCheckpoints} from './scripts/checkpoints.mjs'; const w=createCheckpoints(); console.log(await w.check(async()=>true)); w.stop()"
```

## 实际接手 · Live handoff

1. 每次授权只建一个 `const watch = createCheckpoints()`。由会话提供只读函数 `view`，核对目标窗口和前台并展示新画面后才返回 true。失败或失焦返回 false。示例里的模拟函数只能离线用。

   Create one clock per authorized handoff. Provide an authorized read-only `view` function that displays the latest game frame and returns true only for the verified foreground game. Return false on failure or focus loss. Never use the mock view for play.
2. 首次 `await watch.check(view)` 立即读屏，以后沿原时钟每十秒一次。临时复核用 `await watch.check(view, 'now')`，场景切换不重置。若不足三秒，工具在原检查点最多再看一帧，只看最后一帧做判断。

   The first check is immediate. Subsequent checks follow the same 10-second grid. Use the now mode for early checks. With under three seconds left, one extra read at the scheduled tick may occur. Decide from the last frame only.
3. 仅在 `review` 状态且已审查画面后，用 `const ticket = watch.begin(stepCount)` 登记一次普通动作。找路线时先用 [watch.route](route.md)，收到 `track` 直接使用返回的票据。随后单独调用控制器。登记不发键。若画面过期，先立即重看再决定。出现 `pending` 只观察，禁止重发。

   Register ordinary actions after reviewing a valid frame. For navigation use [watch.route](route.md) first and reuse its ticket for `track`. Call the controller separately. Registration never sends input. If the frame expires, reassess on a fresh frame. While pending, observe only.
4. 进程成功退出且有完整回执时调用 `watch.finish(ticket, receipt)`，随后取新画面。已有等待中的观察时，使用它被唤醒后的结果。遇到 `recheck` 再调用 `watch.check(view)`。同一时间只发起一次检查。

   Pass the complete receipt after a successful process exit. Read again after release, using the newly awakened observer if one is already waiting. A frame that started before release needs another check. Never overlap checks.
5. `lateMs` 记录迟到毫秒，`skippedTicks` 为漏过的整周期数。漏过整周期且无待核对动作时，首帧返回 `recheck`。清掉旧计划，马上再调用一次 `watch.check(view)`，重新采集现场。两次读屏之间若又漏检，仍然不能发起动作。对照前台、控制权、目标、角色、血量和脚下路面。只有最新的 `review` 可以用于新决定。若仍有动作未完成，`pending` 优先，先等原回执。

   `lateMs` measures schedule lateness. After one or more full missed periods (`skippedTicks`), the first view returns `recheck` unless an action is pending. Discard the plan and immediately call `watch.check(view)` again for a new capture. Another gap blocks registration again. Compare focus, control, objective, character, HP and footing. Only the latest `review` can inform an action. If `pending`, wait for the original receipt.
6. 确认是过场或轨道自动行驶时，可在有效的 `review` 上调用 `watch.observeOnly()`，放弃这一帧的动作登记机会，接着按原时钟检查。它不识别画面，不改变设备状态。视角突变、扣血或控制权不明时先停下核实。失焦、撤回授权、未知结果、异常或任务到点时调用 `watch.stop()`。设备急停另行执行。

   After identifying a cutscene or scripted ride on a current `review`, use `watch.observeOnly()` to discard that frame for both action types. Keep the original schedule. This does not classify images or change device state. Reassess unexpected camera changes, damage or uncertain control. Stop the clock on focus loss, withdrawal, error, uncertain results or completion. **Stopping the clock does not release a device.** Use the [independent stop command](controls.md) for active input.

漏检时不要补按。再次调用必须采集新画面，计时器无法辨别缓存图像。正常读屏临近下一检查点时仍可按原逻辑刷新。见[离线演示](../../../examples/observe.mjs)。

Never replay missed inputs. The second read must capture a new view. The timer cannot detect a cached image. The usual near-deadline refresh still applies to a normal read. See the [offline demonstration](../../../examples/observe.mjs).

## 短时战斗 · Bounded combat

仅在获准实战且已核对最新画面时，为一次 `run combat` 调用登记 `const ticket = watch.beginCombat()`。控制器返回后用 `watch.finish(ticket, receipt)` 核对本地决策、提交和完成次数一致（0–8 次）。零次时松键字段应为 `null`，否则应为 `true`。即使零次也要重看画面，不自动重试。固定步数仍用 `begin(stepCount)`。控制器的只读 `watch` 无需登记。

After authorization and a fresh review, register one `run combat` with `watch.beginCombat()`. Pass the returned ticket and the controller receipt to `watch.finish(ticket, receipt)`. Decisions, submissions and completions must match (0–8), with `released` equal to `null` for zero taps and `true` otherwise. Always check a fresh frame afterward, even for zero taps. Never retry automatically. Use `begin(stepCount)` for fixed batches. The read-only `watch` command needs no ticket.
