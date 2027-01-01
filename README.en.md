# AI Genshin Automation · AI自动化原神

[中文](README.md) · [API](DragonLink/API.en.md) · [Bilingual skill](skills/genshin-dragon/SKILL.md) · [Latest field notes](docs/field-notes/2027-01-01.md)

A **Raspberry Pi Pico (RP2040)** lets a player-authorized assistant send short keyboard and mouse actions to Genshin Impact on Windows. Use the playbook alone, preview actions offline, or call the local Python API. **Bring your own assistant with authorized screen observation and local tool access.**

Local models assist with [combat](DragonLink/Combat.md), [golden trails](DragonLink/Vision.md) and [routine dialogue](DragonLink/Story.md). They run on the PC. Calibrate read-only before using the RP2040 for authorized input. A short combat session can keep the serial port open without sending input while idle.

```mermaid
flowchart LR
    A[Player sets scope] --> B[Assistant observes and consults skill]
    B --> C[Python API]
    C --> D[DragonLink foreground check]
    D -->|USB serial| E[RP2040]
    E -->|USB HID| F[Game]
    E -->|Execution and release receipts| D
    F -->|New frame| B
```

## 1. Try it without a board

Run from the repository root. Technique lookup and the controller need Python 3.9+ with the standard library. Use Node.js 20+ for the checkpoint example. The full suite and host build target 64-bit Windows, PowerShell and the .NET Framework 4.8 C# compiler. Dialogue recognition and its tests also require Windows Simplified Chinese OCR.

```powershell
git clone https://github.com/chengyihu231/AI-Genshin-Automation.git
Set-Location AI-Genshin-Automation
python -X utf8 .\skills\genshin-dragon\scripts\techniques.py --lang en find investigation
node .\examples\observe.mjs
.\Test-Offline.ps1
```

The offline script checks catalog consistency, simulates the host, firmware and timing, builds the host and runs previews. Look for `Offline checks passed`. For a minimal build without Node, run just these commands from the checkout.

```powershell
.\DragonLink\Build.ps1
python -B .\skills\genshin-dragon\scripts\controller.py preview interact
```

Look for the F report `0000090000000000` and `submitted=0`. No key was sent. See the [Python example](examples/preview.py) and [simulated scene change](examples/observe.mjs).

## 2. Reproduce the hardware setup

| Part | Details |
| --- | --- |
| Raspberry Pi Pico | The original setup used the Pico build of CircuitPython 11.0.0. The host filters for VID 239A, PID 80F4, interface 00. Other RP2040 boards and firmware builds may differ. |
| One USB data cable | Carries serial and HID traffic. No external serial adapter, jumper wires or second USB port needed. |
| Windows PC | Build the [host](DragonLink/DragonLink.cs) locally and close editors and terminals holding the serial port. |

1. Back up your board. Check the model and download a compatible UF2 from the [official CircuitPython Pico page](https://circuitpython.org/board/raspberry_pi_pico/). Skip flashing if a compatible runtime is already installed. Flashing replaces the existing firmware.
2. Hold BOOTSEL while connecting USB. Copy the UF2 to RPI-RP2. After reconnection, copy [code.py](DragonLink/firmware/code.py) to the root of CIRCUITPY. Keep the default USB serial console, HID keyboard and mouse. Connect exactly one matching board.
3. Run the following from the repository root. The first command checks an idle board and creates a local `DragonLink/board-id.txt`. It refuses to overwrite an existing binding. To switch boards, verify the new hardware and move your existing binding outside the checkout before pairing again.

```powershell
.\DragonLink\DragonLink.exe bind
.\DragonLink\DragonLink.exe status
python -B .\skills\genshin-dragon\scripts\controller.py plan interact
```

Expect `ok=true` and `state=IDLE` from `status`. The board validates `plan` without sending HID input. Pairing selects the intended device. It does not block other local programs from using the port. Keep the binding, serial logs and credentials private.

## 3. Connect an assistant

Read [SKILL.md](skills/genshin-dragon/SKILL.md) and invoke [controller.py](skills/genshin-dragon/scripts/controller.py) in place. For clients supporting local skills, you can instead copy the entire `skills/genshin-dragon` directory into the client's skill directory. Preserve any existing customized copy. Set the variables below before launching the client and make sure the process inherits them. Load only code you trust.

```powershell
$env:DRAGONLINK_HOME = (Resolve-Path .\DragonLink).Path
# Optional. Skip for manual launch. Select the folder containing the game EXE and matching _Data directory.
$env:GENSHIN_GAME_DIR = Read-Host 'Absolute local game directory'
```

`open` launches YuanShen.exe or GenshinImpact.exe from the configured directory or reuses a running process. Handle sign-in, updates and verification yourself. The game can stay closed for lookup and preview. A sample first instruction:

> Look up scene transitions. Preview one F key press and explain its report. Do not operate the game.

Before live input, verify permission, the current scene, an idle board and `game_foreground=true`. Actions default to `preview`. Only explicit `run` sends the requested actions. A foreground terminal will normally cause live requests to fail. The host does not steal focus. Hold **F12** to stop a batch or run `.\DragonLink\DragonLink.exe stop` from a separate process. If release cannot be confirmed, stop sending actions and disconnect the board if needed. Delivered events cannot be undone.

## 4. Field notes and limits

[Jan 1, 2027 · One defeat with E, short bars and skill effects](docs/field-notes/2027-01-01.md)

[Dec 29 · When to tap V on the way to the bathhouse](docs/field-notes/2026-12-29.md) · [Route decision interface](skills/genshin-dragon/references/route.md)

[Dec 26 · Vision, investigations, Mavuika’s story and missed checkpoints](docs/field-notes/2026-12-26.md) · [Dec 25 · The secret garden, Four-Leaf Sigils and Hotel Debord](docs/field-notes/2026-12-25.md) · [Dec 21 · Investigating the inn](docs/field-notes/2026-12-21.md)

- The catalog includes 42 techniques in [English](skills/genshin-dragon/references/techniques.en.json) and [Chinese](skills/genshin-dragon/references/techniques.json). See [local learning](skills/genshin-dragon/references/learning.md). Check bindings and sensitivity on your system.
- If motion continues after release, check `control-handoff` and `auto-rail`. Only treat travel as scripted if the track and successive views explain it. Near platform gaps or fire, use `hazard-recovery` to check a safe exit.
- The public build, `hud-combat-cnn-green7-synthetic`, uses synthetic crops only. Check the version with `preview combat` and calibrate read-only with `watch`. Normal attacks remain the default. Use `preview combo` to inspect the optional [E, Q and normal attacks](DragonLink/Combat.md) without sending inputs.
- After assistant positioning, the personal build defeated one Hilichurl with E. The complete sequence has only passed simulation. The public build still needs its own live trial.
- [Checkpoints](skills/genshin-dragon/references/checkpoints.md) keep a ten-second schedule and request a new view after release. Missing a full period requires a comparison view and a fresh read before registering another action. Use `observeOnly()` to discard the current review during a cutscene. See the [offline demo](examples/observe.mjs). This cannot eliminate session delays. Nothing runs after the session ends.
- The public pairing flow and launch configuration have been tested offline. End-to-end operation on another physical setup is still unverified. Stop on focus loss, an unknown UI or an uncertain receipt.
- Use only where authorized and check the applicable game and platform rules. Automation may put an account at risk. This independent project includes no game client, assets, accounts or protection bypass.

**[Local-use permission](LICENSE.md)** covers downloading, calling and local reproduction. No redistribution or commercial use.
