# DragonLink 1.0 本地 API

[English](API.en.md) · [项目与安装说明](../README.md)

视觉功能按场景分为[战斗](Combat.md)、[金色路线](Vision.md)和[简体中文剧情](Story.md)。只读命令只观察游戏。明确授权且核对当前画面后，才使用单轮战斗或普通剧情操作。

程序运行在 Windows 本机。Python 把有限步数的请求交给 C# 主机，主机通过 USB 串口与 Pico 通信。板子通过同一根数据线向系统发送 USB HID 键鼠报告，再通过串口确认进度。项目不开放网络服务。板子无法读屏、监听另一把键盘或验证游戏结果。

## 第一次调用

从仓库根目录运行。先按 [README](../README.md) 准备 Python 3.9+、编译主机。下面所有 `preview` 示例均可在不接板、不开游戏的情况下运行。

```powershell
$ctl = '.\skills\genshin-dragon\scripts\controller.py'
python -B $ctl preview interact
python -B .\DragonLink\python\dragon.py preview key F
'{"steps":[{"keys":["F"],"ms":80}]}' | .\DragonLink\DragonLink.exe preview
```

三种入口应得到相同的单步预览。核对 `ok=true`、`mode="preview"`、`steps[0].keyboard_hex="0000090000000000"` 和 `submitted=0`。预览不会发送上述键盘报告。

**接板前先了解如何停止。** 运行时按住 F12 直到停止，或从另一个进程调用 `.\DragonLink\DragonLink.exe stop`。释放状态不明时停止发新指令，必要时拔下板子。已送出的单次输入无法撤回。请先核对所用游戏和平台的规则，只在获得授权的环境中测试。

## 调用顺序

| 命令 | 效果 | 核对结果 |
| --- | --- | --- |
| `preview` | 主机本地校验并计算报告 | 检查 `steps`，无串口访问 |
| `watch` | 只读观察前台游戏画面，无串口访问 | `vision.shadow=true`，`submitted=0`。按[校准要求](Combat.md)核对当前场景 |
| `route` | 只读检查三帧金色路线，无串口访问 | `vision.trail` 为 `visible`、`unclear` 或 `absent`。缺少路线不能单独决定按 V |
| `story-watch` | 只读检查中文对白和回复，无串口访问 | 核对 `vision.last_kind`、`last_score` 和 `scene_reason`。对白与选项分开校准 |
| `combat-session` | 交互进程持有已绑定串口，等待逐轮请求 | 启动时不发键。每个请求都要使用新令牌，按[短时常驻说明](Combat.md)检查结果 |
| `bind` | 仅主机 EXE 支持。首次绑定唯一匹配的 Pico，握手后写本地 `board-id.txt` | 不覆盖已有绑定，不发 HID。详见安装说明 |
| `status` | 连接已绑定的板子并检查游戏前台 | `state="IDLE"`，操作前还需 `game_foreground=true` 和最新画面 |
| `plan` | 板端解析整批，主机逐步比对预期报告 | 不发 HID。先用它核对新动作，即使协议版本号相同 |
| `probe` | 在两个 HID 接口上进行约 550 毫秒全零自检 | `neutral_hid=true` 和 `released=true`。不按键、不移动 |
| `open` | 启动已配置的游戏，或复用已有进程。不访问板子 | `game_running=true` 仅说明进程存在，`reused` 表示是否复用。等加载完成后再核对前台 |
| `run` | 校验游戏前台。固定批次先整批预检，视觉模式逐步决策、预检和提交 | 按下文检查每项回执，最后观察游戏画面 |
| `stop` | 通知正在执行的批次停止，无运行批次时联系板子停止 | `released=true` 或 `stopped_before_input=true`。后者表示急停发生在提交动作之前 |

按 [安装说明](../README.md) 安装固件并绑定后，可在仓库根目录做无按键检查。下面的 `plan` 需要真实设备。

```powershell
python -B .\skills\genshin-dragon\scripts\controller.py status
python -B .\skills\genshin-dragon\scripts\controller.py plan interact
```

使用真实输入前由操作者明确授权，确认游戏已在前台并检查画面。在前台终端直接执行 `run` 通常会被拒绝。游戏失焦时先停，让用户切回游戏。主机不主动抢焦点。只有 `run` 会执行请求指定的键鼠动作。

## Python 接口

从仓库根目录启动 Python。构造函数只返回步骤数据，调用 `execute` 后才启动本地主机，模式默认是 `preview`。

```python
from pathlib import Path
import sys

sys.path.insert(0, str(Path("DragonLink/python").resolve()))
import dragon

steps = [dragon.key("W+SHIFT", ms=800, dx=-80)]
try:
    result = dragon.execute(steps)
    print(result["steps"])
except ValueError as exc:
    print("Invalid input", exc)
except dragon.DragonError as exc:
    print("Host error", exc.response.get("error"), exc.returncode)
    raise  # Never auto-retry an uncertain action.
```

| 调用 | 返回或用途 |
| --- | --- |
| `dragon.step(keys=["W"], ms=600, dx=60, dy=0, button="none", gap_ms=100)` | 一个步骤字典，所有字段规则见下节 |
| `dragon.key("W+SHIFT", ms=800)`、`dragon.move(-120, 30, ms=200)` | 组合键、相对位移 |
| `dragon.click("left", ms=80)`、`dragon.wheel(-1)` | 单击或按住后释放、向下滚一格 |
| `dragon.alt_click(-400, -200, ms=1000)` | 按住左 Alt、移动、核对后左击并释放 |
| `dragon.dialogue(3)` | **步骤列表**。允许 1–6 次 F，每次 80 毫秒，除最后一次外间隔 420 毫秒。直接传给 `execute` |
| `dragon.straight(5000, sprint=True)` | 前进步骤列表，默认只按 W。传入 `sprint=True` 加 Shift。一次传给 `execute` |
| `dragon.execute(steps, mode="preview")` | 模式可选 `preview`、`plan`、`run`。返回回执字典 |
| `dragon.watch()` | 只读观察，报告中包含模拟判断和候选血条统计 |
| `dragon.route()` | 只读取得路线回执。把完整结果传入 `watch.route` 的 `observation`，并独立核对画面 |
| `dragon.combat(mode="preview")` | 默认离线预演。只有指定 `mode="run"` 才允许本轮按观察结果发出 0–8 次普攻 |
| `dragon.combo(mode="preview")` | 独立连招，默认离线预演。明确授权使用技能后，`mode="run"` 按顺序尝试 E、Q 和最多 6 次普攻 |
| `dragon.combat_session()` | 启动交互式逐行会话，阻塞至结束。逐条输出 JSON，正常关闭时函数返回 0 |
| `dragon.story_watch()` | 只读校准剧情，模拟按键数见 `vision.decisions` |
| `dragon.story(mode="preview")` | 默认离线预演。明确指定 `mode="run"` 才允许单轮 0–8 次 F，最多 8 秒 |
| `dragon.status()`、`dragon.open_game()`、`dragon.probe()`、`dragon.stop()` | 独立命令，不放入动作批次 |

单步构造函数要放在列表里，例如 `dragon.execute([dragon.wheel(-1)])`。构造步骤时的参数错误也可抛出 `ValueError`。单次主机调用超时为 20 秒，失败抛出 `DragonError`，可查 `response` 和 `returncode`。SDK 不自动重试。

### 视觉命令与串口复用

控制器的 `preview combat`、`run combat` 分别调用主机的 `combat-preview`、`combat-run`。`combo` 和 `story` 遵循同样的命名规则。三种动作省略模式时均只预演，仅支持 `preview` 或 `run`。`watch`、`route`、`story-watch` 和 `combat-session` 是同名独立命令，不能装进固定批次。

**独立连招**　先运行 `python -B $ctl preview combo`，核对 `vision.model="hud-combat-cnn-green7-synthetic"` 和 `vision.policy="eq-normal-v1"`。公开版仅用合成样本训练。按[校准步骤](Combat.md)确认前台、居中光标、近身单目标及技能授权后，才可用 `run combo`。它不加入 `combat-session`，已有会话须先关闭并核对 `CLOSED`。

本地规则每轮最多 4 秒、8 次输入。E、Q 各按 70 毫秒，松开后分别至少等 710、660 毫秒。左键按 60 毫秒，松开后至少等 300 毫秒。每次预检后再看一帧，丢失目标时停火。技能特效短暂遮挡时只观察，重新确认才能继续。实战回执中 `vision.events` 内标为 `released` 的动作必须按 `E Q left×6` 从头依次出现，可提前结束。技能可用性与命中结果需另看游戏画面。

使用 `combat-session` 时，调用方要保持标准输入和输出畅通。每次收到 `mode="combat-ready"`，从当前回执取一次性令牌。逐行发送 `status <token>`、`watch <token>` 或获得授权的 `run combat <token>`，等待对应 `request` 的回执。会话内的 `watch` 复查串口但不发 HID。独立 `watch` 无需硬件。核对本轮回执及新画面后才可请求下一轮。禁止预排命令、重用令牌或自动续打。请求不再需要时发送 `close`，等待 `state="CLOSED"`。30 秒空闲、总时长 120 秒或 10 次请求后停止接收新请求。独立 `stop` 和 F12 在等待期间仍然有效。

## 命令行与批次

**四叶印**　`controller.py preview grapple` 等价于预演一次 `dragon.key("T")`。默认 80 毫秒，键盘报告为 `0000170000000000`，松开时八字节全零。预览不访问设备。首次使用时，在已绑定的设备上用 `controller.py plan grapple` 核对板端支持，不发键。旧固件即使协议号相同也可能返回 `DR1 ERR KEYS`，主机会在执行第一步前取消整批。此时需核对 SDK、重新构建主机并更新板上程序后再验证。

直路上，`controller.py preview forward 5000` 和 `controller.py preview sprint 5000` 分别预演普通前进和冲刺。SDK 等价调用是 `dragon.py preview straight 5000` 和 `dragon.py preview straight 5000 --sprint`。总按键时长 20–6000 毫秒。按每步最多 2500 毫秒取最少步数，均分到 1–3 步。五秒用两步，六秒用三步。步骤之间没有额外等待，仍会松键并核对回执，实际耗时包含通信开销。保持原有固件和单步限制。侧移、后退和通用 `key` 仍限单步。

`dragon.py` 支持 `key`、`move`、`click`、`wheel`、`alt-click`、`dialogue`、`straight` 和 `batch`。`controller.py` 还提供游戏动作别名，如 `interact` 表示 F、`forward 600` 表示 W 持续 600 毫秒。两个 Python 入口省略动作模式时均默认预览。独立命令直接跟在脚本名后。技能用法见 [SKILL.md](../skills/genshin-dragon/SKILL.md)。

```powershell
$ctl = '.\skills\genshin-dragon\scripts\controller.py'
python -B $ctl preview grapple
python -B $ctl preview forward 600
python -B $ctl preview key W+SHIFT --ms 800 --dx -80
python -B $ctl preview move -120 30 --ms 200
python -B $ctl preview click left
python -B $ctl preview wheel -1
python -B $ctl preview alt-click -400 -200 --ms 1000
python -B $ctl preview dialogue 2
'{"steps":[{"keys":["F"],"ms":80,"gap_ms":420},{"keys":["F"]}]}' | python -B $ctl preview batch -
```

其他语言也可启动 `DragonLink.exe preview`、`DragonLink.exe plan` 或 `DragonLink.exe run`。将仅含 `steps` 数组的 UTF-8 JSON 对象写入标准输入并关闭输入流。主机最多接收 8192 字节，向标准输出写一条 JSON。退出码为 0 表示调用成功。Python 的 `batch` 接受 UTF-8 文件路径或 `-` 表示标准输入。

| 步骤字段 | 默认值 | 限制 |
| --- | --- | --- |
| `keys` | `[]` | `A B D E F J M Q R S T V W X Z 1 2 3 4 SPACE ESC` 中最多六个普通键，可加左 `SHIFT`。`ALT` 只用于特殊手势 |
| `ms` | 80 | 整数 20–2500 毫秒 |
| `gap_ms` | 0 | 释放后等待 0–1500 毫秒，整数 |
| `button` | `"none"` | `"none"`、`"left"`、`"right"` |
| `dx`、`dy` | 0 | 整数，各轴 −1600 至 1600。正数向右、向下，表示整个步骤的相对移动总量 |
| `wheel` | 省略 | 整数 ±1 至 ±6，正数向上。单独一步，至少 80 毫秒，不含按键、按钮或移动 |

每批 1–12 步，所有 `ms + gap_ms` 合计不超过 6000 毫秒。实际时间还包括进程和串口开销。拒绝空动作、重复键、相反方向组合、单独的 Shift 和未知字段。每步结束都释放。需要同时按住的动作写在同一步。主机一次只接受一个板端请求，忙时拒绝，不排队。

### 鼠标与 Alt 手势

普通步骤把鼠标按钮和位移放在一起会拖动。菜单单击先移动，核对实际落点，再单独点击。相对位移和屏幕像素或游戏视角没有固定换算比例。滚轮与中键不同，当前接口不提供中键按下。

`alt-click` 必须是批次中唯一一步。`keys=["ALT"]`、`button="left"`、`ms` 为 500–2500，至少一轴移动绝对值为 7 或以上。只在已确认光标一比一映射的界面中使用。板子先按左 Alt，等待 120 毫秒，以 `ms − 400` 毫秒为移动预算。末帧停稳至少 60 毫秒后回报 `AIM`。主机检查前台、窗口大小和光标归属，实际落点距预计落点每轴误差不超过 6 像素才发 `CLICK`。板子按左键约 60 毫秒，先松左键再松 Alt。主机不能辨认图标，光标偏移或目标不清时停止。

## 回执与异常

**战斗观察**的实战回执需检查 `ok=true`、`mode="run"`、`vision.shadow=false`、无未确认停止，以及 `vision.decisions=submitted=completed`。零次提交时 `released=null`，有提交时须为 `true`。只读观察中的决策数是模拟值。详见[战斗回执](Combat.md)。

**剧情回执**按同样的计数规则核对，另要求 `vision.dialogues + vision.replies = vision.decisions`。遇到 `handoff=true` 或未知画面，停止发键并检查最新画面。单片机的松键回执只能证明输入已执行。按技术流程分别登记 `watch.beginCombat()` 或 `watch.beginStory()`，并将单轮回执传给 `watch.finish(ticket, receipt)`。

**固定批次**按请求的步数核对。假设一批有两步，成功运行回执应包含以下字段。示例只列关键部分。

```json
{"ok":true,"mode":"run","submitted":2,"completed":2,"released":true}
```

- 要求主机正常退出、`ok=true`、`mode="run"`、`submitted=completed=预期步数`、`released=true` 且无 `stop_unconfirmed=true`。`submitted` 计已写入的 DO，`completed` 计收到的 UP DONE。`released=null` 不能证明已释放。`released=true` 本身也不能证明整批完成。
- 缺失或矛盾的回执、串口中断、超时或非零退出都要停止新动作。即使计数为零也不自动补发。核对设备、画面和焦点后重新判断。设备执行完成后再读新画面，才能判断剧情、位置或命中情况。
- `GAME_NOT_FOREGROUND`、`GAME_LOST_FOCUS`、`CURSOR_OUTSIDE_GAME`、`CANCELLED` 会阻止后续动作。窗口标题须为「原神」或「Genshin Impact」，进程名为 `YuanShen` 或 `GenshinImpact`。点击和滚轮还要求光标属于前台游戏客户区。前台检查与 HID 报告在不同设备上进行，失焦时仍可能有一次在途输入。
- 屏幕检查由调用方负责。一个批次内不会自动识别选项或场景变化，临近选项、过场或任务切换时只发单步。不要交给未经审查的文本或外部批次直接决定输入。共享故障报告前去掉个人路径、端口和设备标识。

## 串口协议摘要

以下是用于读懂日志的示意。应用应调用主机接口，由主机进行前台与急停检查。串口为 115200、DTR 开启，ASCII 行以 LF 结束。会话号使用 8 位大写十六进制，示例板号用占位符替代。设备标识只用于选择本地板子，不提供访问认证。

```text
Host  → Pico  DR1 HELLO A1B2C3D4
Pico  → Host  DR1 READY A1B2C3D4 <BOARD_ID> 1.0
Host  → Pico  DR1 STATE A1B2C3D4
Pico  → Host  DR1 STATE A1B2C3D4 IDLE
Host  → Pico  DR1 PLAN A1B2C3D4 1 80 F 0 0 0
Pico  → Host  DR1 PLAN A1B2C3D4 1 0000090000000000 0 0 0 80
```

`plan` 到此结束。`run` 按顺序发送单步请求，每次会话从第 1 步开始。下例省略保活消息。

```text
Host  → Pico  DR1 DO A1B2C3D4 1 80 F 0 0 0
Pico  → HID   00 00 09 00 00 00 00 00
Pico  → Host  DR1 DOWN A1B2C3D4 1
Pico  → HID   00 00 00 00 00 00 00 00
Pico  → Host  DR1 UP A1B2C3D4 1 DONE
```

请求字段依次为 `DR1 PLAN|DO sid seq ms keys buttons dx dy`。无键写 `-`，按钮 0、1、2 分别表示无、左、右。`WHEEL` 使用最后一个字段表示滚动格数，预演回执末尾附加 `WHEEL`。`gap_ms` 由主机等待。上面的 HID 行表示键盘报告载荷，不是串口文本。鼠标报告为按钮、相对 X、相对 Y、滚轮四字节。

执行时，主机约每 80 毫秒发送 `DR1 KEEP sid seq`。板子在约 300 毫秒未续约时尝试释放并回报 `UP … TIMEOUT`。保活不会延长动作本身。断开串口时板子清空会话并尝试释放。急停成功返回 `DR1 STOPPED`，故障返回 `DR1 ERR` 及原因。
