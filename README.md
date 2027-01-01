# AI自动化原神 · AI Genshin Automation

[English quick start](README.en.md) · [中文 API](DragonLink/API.md) · [English API](DragonLink/API.en.md) · [双语技能](skills/genshin-dragon/SKILL.md) · [最新复盘](docs/field-notes/2027-01-01.md)

用一块 **Raspberry Pi Pico（RP2040）**，让能看画面的助手按玩家授权操作《原神》PC 版。你可以单独查技巧、离线预演按键，也可以在自己的 Windows 电脑上调用 Python API。仓库包含技能、板端源码、Windows 主机、测试和示例。**你需要另备能观察画面和调用本地程序的助手**。

本地视觉模型分别辅助[战斗](DragonLink/Combat.md)、[金色路线识别](DragonLink/Vision.md)和[普通剧情](DragonLink/Story.md)。模型在电脑上运行，先只读校准，再由 RP2040 执行获准的输入。战斗会话可短时复用串口，空闲时不发键。

```mermaid
flowchart LR
    A[玩家指定目标] --> B[助手读屏并查技能]
    B --> C[Python API]
    C --> D[DragonLink 前台检查]
    D -->|USB 串口| E[RP2040]
    E -->|USB HID| F[游戏]
    E -->|执行和释放回执| D
    F -->|下一帧| B
```

## 1. 不插板也能试

在仓库根目录运行。技巧查询和控制接口只需 Python 3.9+ 标准库，离线计时示例需要 Node.js 20+。主机编译与完整测试使用 64 位 Windows、PowerShell 和 .NET Framework 4.8 的 C# 编译器。剧情文字识别和对应测试还需要 Windows 简体中文 OCR。

```powershell
git clone https://github.com/chengyihu231/AI-Genshin-Automation.git
Set-Location AI-Genshin-Automation
python -X utf8 .\skills\genshin-dragon\scripts\techniques.py find 推理
node .\examples\observe.mjs
.\Test-Offline.ps1
```

完整测试会构建主机、校验双语条目、运行模拟设备与时序测试，并预演按键。看到 `Offline checks passed` 就能确认本地工具链工作。若只需要主机与一次 F 预演，可以跳过 Node 和完整测试，直接运行以下两行。

```powershell
.\DragonLink\Build.ps1
python -B .\skills\genshin-dragon\scripts\controller.py preview interact
```

预期键盘报告为 `0000090000000000`，`submitted=0` 表示没有发键。更多示例见 [Python 调用](examples/preview.py) 和 [模拟切场](examples/observe.mjs)。

## 2. 在自己的板子上复刻

| 需要 | 说明 |
| --- | --- |
| Raspberry Pi Pico | 原项目使用 Pico 版 CircuitPython 11.0.0。设备筛选为 USB VID 239A、PID 80F4、接口 00。其他 RP2040 板及其他固件构建可能不同。 |
| USB 数据线一根 | 同一条线承载串口和 HID。无需 FT232、杜邦线或第二个 USB 口。 |
| Windows PC | 运行 [主机源码](DragonLink/DragonLink.cs) 编译生成的程序。关闭占用串口的编辑器与终端。 |

1. 备份板上文件。确认板型后，从 [CircuitPython 官方 Pico 下载页](https://circuitpython.org/board/raspberry_pi_pico/) 获取相符的 UF2。已有兼容环境可跳过刷写。刷写会替换原固件。
2. 按住 BOOTSEL 插入数据线，向 RPI-RP2 盘复制 UF2。等板子重新连接并出现 CIRCUITPY 盘，将 [code.py](DragonLink/firmware/code.py) 复制到其根目录。保留默认 USB 串口控制台与 HID 键盘、鼠标。只接一块匹配的设备。
3. 在仓库根目录执行以下命令。首次绑定通过握手核对设备待机状态，创建本机专属的 `DragonLink/board-id.txt`，不会覆盖已有绑定。换板时先确认设备，另存旧绑定到仓库外再重新绑定。

```powershell
.\DragonLink\DragonLink.exe bind
.\DragonLink\DragonLink.exe status
python -B .\skills\genshin-dragon\scripts\controller.py plan interact
```

`status` 应返回 `ok=true` 和 `state=IDLE`。`plan` 让板子核对动作，但不发键。设备编号仅用于匹配，不能防止其他本地程序访问串口。不要把绑定文件、串口日志或凭据上传。

## 3. 接入助手

在仓库中直接读取 [SKILL.md](skills/genshin-dragon/SKILL.md) 并调用 [controller.py](skills/genshin-dragon/scripts/controller.py)。若使用支持本地技能的客户端，也可以把整个 `skills/genshin-dragon` 放入该客户端的技能目录，保留已有自定义版本，并在启动客户端前设置下面的环境变量。请确保客户端继承该环境，且仅加载你信任的代码。

```powershell
$env:DRAGONLINK_HOME = (Resolve-Path .\DragonLink).Path
# 可选。手工启动游戏时无需设置。路径指向游戏本体及同名 _Data 文件夹所在目录。
$env:GENSHIN_GAME_DIR = Read-Host '请输入本机游戏目录的完整路径'
```

`open` 只启动指定目录的 YuanShen.exe 或 GenshinImpact.exe，已有进程会复用。登录、更新和验证码由本人完成。预览和查技巧不需要游戏。给助手的首次指令可以是：

> 先查场景切换技巧。只预演一次 F，告诉我报告内容，不要操作游戏。

实机操作前，核对授权、当前画面、板子待机和 `game_foreground=true`。默认使用 `preview`，只有明确选择 `run` 才执行动作。从前台终端调用实机动作通常会被拒绝。主机不抢焦点。执行中按住 **F12** 急停，或在独立进程执行 `.\DragonLink\DragonLink.exe stop`。松键未确认时停止后续操作，必要时断开板子。已有输入无法撤回。

## 4. 现场经验与边界

[2027 年 1 月 1 日 · 一次 E 击败、短血条漏检与技能遮挡](docs/field-notes/2027-01-01.md)

[12 月 29 日 · 去秋沙钱汤，何时按 V 找路线](docs/field-notes/2026-12-29.md) · [路线判断接口](skills/genshin-dragon/references/route.md)

[12 月 26 日 · 视觉实测、案件调查、玛薇卡传说任务与漏检处理](docs/field-notes/2026-12-26.md) · [12 月 25 日 · 秘密花圃、四叶印与饭店赴约](docs/field-notes/2026-12-25.md) · [12 月 21 日 · 旅馆调查](docs/field-notes/2026-12-21.md)

- 现有 42 条双语技巧。查 [中文库](skills/genshin-dragon/references/techniques.json)、[英文库](skills/genshin-dragon/references/techniques.en.json) 或 [学习接口](skills/genshin-dragon/references/learning.md)。按本机设置重新核对键位和灵敏度。
- 松键后角色仍在走，先查 `control-handoff` 和 `auto-rail`。只有轨道和连续画面都能解释运动时才按自动行驶处理。平台落差和火源附近查 `hazard-recovery`，优先确认退路。
- 公开版 `hud-combat-cnn-green7-synthetic` 只用合成图块训练。先用 `preview combat` 核对版本，再用 `watch` 只读校准。默认战斗只用普攻。可用 `preview combo` 预演可选的 [E、Q 和普攻](DragonLink/Combat.md)，预演不发键。
- 本机个人版在助手走位后用 E 击败了一只丘丘人。完整连招仅通过模拟测试，公开版需要独立实测。
- [检查工具](skills/genshin-dragon/references/checkpoints.md) 维护十秒节奏，回执后再观察。漏过整周期后，首帧只供对照，必须重新读屏才能登记下一步。过场可用 `observeOnly()` 放弃当前帧的操作机会。[离线演示](examples/observe.mjs)可复现这一过程。工具无法消除会话停顿，结束后不会在后台运行。
- 公开版的首次绑定和可配置启动已做离线测试，尚未在另一台实体电脑上完整验证。遇到失焦、未知界面或回执异常时停手核对。
- 仅在获准环境使用，自行核对游戏与平台规则。使用自动化可能带来账号风险。本项目与游戏方无隶属关系，不含游戏客户端、素材、账号或绕过保护的功能。

**[使用许可](LICENSE.md)**　仅供下载、调用和本地复刻，未授权再发布或商用。
