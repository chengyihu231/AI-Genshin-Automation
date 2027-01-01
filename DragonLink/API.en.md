# DragonLink 1.0 local API

[中文](API.md) · [Project and setup](../README.md)

Local vision supports [combat](Combat.md), [golden trails](Vision.md) and [Simplified Chinese dialogue](Story.md). Start with read-only observation. Use a live combat or story segment only after explicit authorization and a review of the current screen.

DragonLink runs locally on Windows. Python submits a finite set of steps to the C# host, which talks to the Pico over USB serial. The board sends USB HID keyboard and mouse reports over the same cable, then acknowledges progress over serial. There is no network service. The board cannot see the screen, monitor a separate keyboard or verify an in-game result.

## First call

Run these commands from the repository root. Use the [README](../README.md) to prepare Python 3.9+ and compile the host. All `preview` examples work without a board or a running game.

```powershell
$ctl = '.\skills\genshin-dragon\scripts\controller.py'
python -B $ctl preview interact
python -B .\DragonLink\python\dragon.py preview key F
'{"steps":[{"keys":["F"],"ms":80}]}' | .\DragonLink\DragonLink.exe preview
```

All three entry points should produce the same one-step preview. Check for `ok=true`, `mode="preview"`, `steps[0].keyboard_hex="0000090000000000"` and `submitted=0`. No keyboard report is sent in preview mode.

**Learn how to stop before connecting a board.** Hold F12 until the action stops, or invoke `.\DragonLink\DragonLink.exe stop` from a separate process. If release is uncertain, stop submitting actions and disconnect the board if necessary. A delivered input cannot be undone. Check the rules of your game and platform and test only in an authorized environment.

## Call sequence

| Command | Effect | What to verify |
| --- | --- | --- |
| `preview` | The host validates requests and computes reports offline | Inspect `steps`. No serial access |
| `watch` | Observe the foreground game without opening a serial port | Expect `vision.shadow=true` and `submitted=0`. Check the [calibration criteria](Combat.md) |
| `route` | Check three trail frames without opening a port | `vision.trail` can be `visible`, `unclear` or `absent`. A missing trail alone never authorizes V |
| `story-watch` | Check dialogue and replies without opening a port | Compare `vision.last_kind`, `last_score` and `scene_reason` with dialogue and reply scenes separately |
| `combat-session` | Keep the paired port open for requests from an attached process | Starting sends no input. Use a fresh token per request and check the [session receipts](Combat.md) |
| `bind` | Host EXE only. Pair the single matching Pico and write a local `board-id.txt` after the handshake | No overwrite, no HID. See the setup instructions |
| `status` | Connect to the paired board and check foreground state | Require `state="IDLE"`, `game_foreground=true` and a current view of the game before acting |
| `plan` | The host compares each expected report with the board's interpretation of the batch | No HID. Check new actions even if the reported protocol version matches |
| `probe` | Test both HID interfaces with zero reports for about 550 ms | `neutral_hid=true` and `released=true`. No key press or movement |
| `open` | Start the configured game or reuse the existing process, without accessing the board | `game_running=true` only indicates a running process. `reused` indicates reuse. Wait for loading and check focus |
| `run` | Require foreground focus. Preflight fixed batches together. In vision modes decide, plan and submit each input separately | Validate the receipt as described below and observe the game |
| `stop` | Signal the active batch to stop. Contact the board directly if there is no active batch | Look for `released=true` or `stopped_before_input=true`. The latter means cancellation preceded submission |

Once the firmware is installed and the board is paired as described in the [setup guide](../README.md), use these checks without pressing keys. The `plan` command here requires hardware.

```powershell
python -B .\skills\genshin-dragon\scripts\controller.py status
python -B .\skills\genshin-dragon\scripts\controller.py plan interact
```

Get explicit permission from the operator, verify the foreground game and inspect the screen before live input. A `run` invoked from a foreground terminal will normally be rejected. If the game loses focus, pause and ask the user to return to the game. The host does not force focus. Only `run` executes the requested HID actions.

## Python interface

Start Python from the repository root. The constructors below return step data. Only `execute` starts the host for those steps, and its default mode is `preview`.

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

| Call | Return value or use |
| --- | --- |
| `dragon.step(keys=["W"], ms=600, dx=60, dy=0, button="none", gap_ms=100)` | One step dictionary. See field limits below |
| `dragon.key("W+SHIFT", ms=800)`, `dragon.move(-120, 30, ms=200)` | Key chord, relative movement |
| `dragon.click("left", ms=80)`, `dragon.wheel(-1)` | Click or hold and release, scroll down one tick |
| `dragon.alt_click(-400, -200, ms=1000)` | Hold left Alt, move, verify, click left and release |
| `dragon.dialogue(3)` | A **list of steps**. Allows 1–6 taps of F, 80 ms each with a 420 ms gap except after the final tap. Pass the list directly to `execute` |
| `dragon.straight(5000, sprint=True)` | Forward steps. Defaults to W. Set `sprint=True` to add Shift. Pass the list to `execute` once. |
| `dragon.execute(steps, mode="preview")` | Choose `preview`, `plan` or `run`. Returns a receipt dictionary |
| `dragon.watch()` | Read-only observation with simulated decisions and candidate bar counts |
| `dragon.route()` | Read-only trail report. Pass the full receipt as `observation` to `watch.route` and review the screen independently |
| `dragon.combat(mode="preview")` | Defaults to offline preview. Explicit `mode="run"` permits 0–8 basic attacks based on fresh observations |
| `dragon.combo(mode="preview")` | Defaults to offline preview. With explicit permission to use skills, `mode="run"` attempts E, Q and up to six normal attacks in sequence |
| `dragon.combat_session()` | Blocking, attached session. Prints one JSON object per line and returns 0 on normal closure |
| `dragon.story_watch()` | Read-only story calibration. `vision.decisions` counts simulated taps |
| `dragon.story(mode="preview")` | Defaults to offline preview. Explicit `mode="run"` permits 0–8 taps of F within eight seconds |
| `dragon.status()`, `dragon.open_game()`, `dragon.probe()`, `dragon.stop()` | Standalone calls outside the action batch |

Wrap individual step dictionaries in a list, for example `dragon.execute([dragon.wheel(-1)])`. The constructors may raise `ValueError` on invalid input. Single host calls have a 20-second timeout. Failures raise `DragonError` with `response` and `returncode`. The SDK never retries automatically.

### Vision commands and serial reuse

Controller commands `preview combat` and `run combat` map to `combat-preview` and `combat-run` on the host. The same pattern applies to `combo` and `story`. All three default to preview and accept only `preview` or `run`. The standalone commands `watch`, `route`, `story-watch` and `combat-session` have the same names in both interfaces. Keep them outside fixed batches.

**Standalone combo**　Run `python -B $ctl preview combo` and verify `vision.model="hud-combat-cnn-green7-synthetic"` and `vision.policy="eq-normal-v1"`. Public weights use synthetic training data only. [Calibrate](Combat.md), verify foreground focus, a centered cursor and a single target within reach, then obtain permission for skills before `run combo`. The attached `combat-session` does not support combo. Close any existing session and verify `CLOSED` first.

The local rule permits up to 8 inputs over 4 seconds. E and Q last 70 ms each, followed by minimum waits of 710 and 660 ms after release respectively. Left taps last 60 ms with at least 300 ms after release. Each plan requires another valid frame before input. A missing bar pauses attacks, including during skill effects. Resume only on reconfirmation. In `vision.events`, actions with state `released` must match a prefix of `E Q left×6`. Confirm skill readiness and hits separately on screen.

For `combat-session`, keep stdin and stdout open. Each `mode="combat-ready"` message gives a single-use token. Send one line containing `status <token>`, `watch <token>` or an authorized `run combat <token>`. Wait for the matching `request` receipt. In-session watch rechecks the port without sending HID input. Standalone watch needs no board. Verify the result and a new screen before requesting another burst. Never queue commands, reuse tokens or loop attacks automatically. Send `close` when finished and check for `state="CLOSED"`. The session stops accepting requests after 30 seconds of inactivity, 120 seconds total or 10 requests. An independent `stop` or F12 can interrupt the wait.

## Command line and batches

**Four-Leaf Sigil** — `controller.py preview grapple` previews one `dragon.key("T")` locally. The default hold is 80 ms. The keyboard report is `0000170000000000` followed by eight zero bytes on release. To check support on a paired board without sending input, use `controller.py plan grapple`. Older firmware can report `DR1 ERR KEYS` even with the same protocol version. The host cancels the whole batch before the first action. Check the SDK, rebuild the host and update the board code before testing again.

Use `controller.py preview forward 5000` or `controller.py preview sprint 5000` for a clear straight path. The SDK equivalents are `dragon.py preview straight 5000` and `dragon.py preview straight 5000 --sprint`. Total hold time ranges from 20 to 6000 ms. The SDK distributes it evenly across the minimum number of steps up to 2500 ms each. Five seconds takes two steps, six seconds takes three. The board releases between steps and the host checks each receipt without an added delay. Allow for communication time. No firmware update is necessary. Sideways movement, backing up and generic `key` actions retain the single-step limit.

`dragon.py` supports `key`, `move`, `click`, `wheel`, `alt-click`, `dialogue`, `straight` and `batch`. `controller.py` adds action names such as `interact` for F and `forward 600` for holding W for 600 ms. Both Python entry points default to preview when the action mode is omitted. Pass standalone commands directly after the script name. See [SKILL.md](../skills/genshin-dragon/SKILL.md) for the skill.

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

Other languages may launch `DragonLink.exe preview`, `DragonLink.exe plan` or `DragonLink.exe run`. Write a UTF-8 JSON object containing only the `steps` array to standard input and close the stream. The host accepts up to 8192 bytes and writes a single JSON object to standard output. Exit code 0 indicates success. The Python `batch` action accepts a UTF-8 file path or `-` for standard input.

| Step field | Default | Limits |
| --- | --- | --- |
| `keys` | `[]` | Up to six ordinary keys from `A B D E F J M Q R S T V W X Z 1 2 3 4 SPACE ESC`, plus optional left `SHIFT`. `ALT` is reserved for the special gesture |
| `ms` | 80 | Integer 20–2500 milliseconds |
| `gap_ms` | 0 | Integer 0–1500 milliseconds after release |
| `button` | `"none"` | `"none"`, `"left"` or `"right"` |
| `dx`, `dy` | 0 | Integer −1600 to 1600 per axis. Positive right and down. Each is the total relative motion for the step |
| `wheel` | omitted | Integer ±1 to ±6, positive up. A separate step of at least 80 ms with no keys, buttons or motion |

Each batch contains 1–12 steps. The sum of `ms + gap_ms` must be at most 6000 ms. Process and serial overhead add to elapsed time. Empty actions, duplicate or opposing keys, Shift alone and unknown fields are rejected. Each step releases its inputs. Put controls that must overlap in one step. The host accepts one board request at a time and rejects concurrent requests without queuing them.

### Mouse and Alt gesture

An ordinary step that combines a button and movement is a drag. To click a menu item, move first, verify the actual pointer location and click in a separate step. No universal conversion relates relative motion to screen pixels or camera angles. A wheel scroll is distinct from a middle click. The interface does not expose middle-button presses.

`alt-click` must be the sole step in its batch. Use `keys=["ALT"]`, `button="left"`, `ms` of 500–2500 and at least 7 units of absolute movement on either axis. Use only with a verified 1:1 pointer mapping. The board holds left Alt, waits 120 ms and allows `ms − 400` milliseconds for motion. It waits at least 60 ms after the final frame before reporting `AIM`. The host verifies focus, window size and which window owns the pointer. It sends `CLICK` only if the actual pointer is within 6 pixels of the expected point on each axis. The board holds the left button for about 60 ms, then releases the button before Alt. The host cannot recognize an icon. Stop on a missed target or an ambiguous screen.

## Receipts and failures

**Live combat** requires `ok=true`, `mode="run"`, `vision.shadow=false`, no unconfirmed stop and `vision.decisions=submitted=completed`. Require `released=null` for zero submissions and `true` otherwise. Read-only decisions are hypothetical. See the [combat receipt guide](Combat.md).

**Live story** uses the same count rules and requires `vision.dialogues + vision.replies = vision.decisions`. Stop and review a fresh screen on `handoff=true` or any unknown scene. Board receipts only establish delivery. In the skill, register each burst using `watch.beginCombat()` or `watch.beginStory()`, then pass the individual receipt to `watch.finish(ticket, receipt)`.

**Fixed batches** must match the requested step count. For a two-step batch, the key fields of a successful live receipt should look like this.

```json
{"ok":true,"mode":"run","submitted":2,"completed":2,"released":true}
```

- Require exit code 0, `ok=true`, `mode="run"`, `submitted` and `completed` both equal to the requested step count, `released=true` and no `stop_unconfirmed=true`. `submitted` counts DO writes, while `completed` counts UP DONE replies. A null release field does not establish release. A successful release alone does not establish completion.
- Stop on missing or inconsistent receipts, serial interruption, timeout or nonzero exit. Never automatically replay a request, even when the counter is zero. Reassess the device, screen and focus. Use a new view after the hardware action completes to verify dialogue, position or a hit.
- `GAME_NOT_FOREGROUND`, `GAME_LOST_FOCUS`, `CURSOR_OUTSIDE_GAME` and `CANCELLED` block subsequent actions. The window title must be “原神” or “Genshin Impact” and the process must be `YuanShen` or `GenshinImpact`. Buttons and wheel actions also require the pointer to be over the foreground game's client area. Focus checks and HID reports occur on different devices, so an input may already be in flight when focus changes.
- The caller is responsible for observing the screen. A batch does not detect changes of scene or dialogue options. Near choices or transitions, submit only one step. Do not let unreviewed text or external batch files drive inputs. Remove local paths, port names and device IDs before sharing diagnostic output.

## Serial protocol overview

This illustrative trace helps interpret logs. Applications should use the host interface for focus checks and emergency stops. Serial settings are 115200, DTR enabled, ASCII lines terminated by LF. A session uses an eight-digit uppercase hexadecimal ID. The board ID below is a placeholder. This identifier selects a local board and provides no access authentication.

```text
Host  → Pico  DR1 HELLO A1B2C3D4
Pico  → Host  DR1 READY A1B2C3D4 <BOARD_ID> 1.0
Host  → Pico  DR1 STATE A1B2C3D4
Pico  → Host  DR1 STATE A1B2C3D4 IDLE
Host  → Pico  DR1 PLAN A1B2C3D4 1 80 F 0 0 0
Pico  → Host  DR1 PLAN A1B2C3D4 1 0000090000000000 0 0 0 80
```

`plan` ends here. `run` submits steps in order, starting at 1 for each session. This example omits keepalives.

```text
Host  → Pico  DR1 DO A1B2C3D4 1 80 F 0 0 0
Pico  → HID   00 00 09 00 00 00 00 00
Pico  → Host  DR1 DOWN A1B2C3D4 1
Pico  → HID   00 00 00 00 00 00 00 00
Pico  → Host  DR1 UP A1B2C3D4 1 DONE
```

The request fields are `DR1 PLAN|DO sid seq ms keys buttons dx dy`. Use `-` for no keys. Button codes 0, 1 and 2 mean none, left and right. `WHEEL` uses the final field for signed ticks, and the plan reply ends in `WHEEL`. The host handles `gap_ms`. HID lines above show keyboard report payloads. They do not travel over the serial channel. Mouse payloads contain four bytes for buttons, relative X, relative Y and vertical wheel.

The host sends `DR1 KEEP sid seq` roughly every 80 ms during an action. If no renewal arrives for about 300 ms, the board attempts to release inputs and report `UP … TIMEOUT`. Keepalives do not extend the requested hold. On serial disconnect the board clears the session and attempts release. A successful emergency stop returns `DR1 STOPPED`. Errors return `DR1 ERR` and a reason.
