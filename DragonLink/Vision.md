# 本机视觉模型 · Local vision

电脑端用 CPU 判断局部画面，权重随主机编译，无需安装 CUDA、Ollama 或模型服务。模型只给候选区域打分，无法确认敌人身份、实际命中或路线是否安全。切换模型、队伍或界面布局后请重新校准。

The host runs local CPU classifiers with compiled weights. No GPU runtime or model server is required. Scores alone cannot determine enemy identity, confirm a hit or establish that a path is safe. Recalibrate after changing the model, party or HUD.

| 用途 / Purpose | 模型 / Model | 参数量 / Parameters | 训练脚本 / Training |
|---|---|---:|---|
| [战斗候选血条 / Combat bars](Combat.md) | `hud-combat-cnn-green7-synthetic` | 151,586 | [train_combat.py](vision/train_combat.py) |
| 金色路线 / Golden trail | `hud-trail-cnn-v1` | 4,979 | [train.py](vision/train.py) |
| [中文剧情布局 / Chinese story layout](Story.md) | `story-cnn-v1` | 4,979 | [train_story.py](vision/train_story.py) |

## 只读调用 · Read-only commands

已在前台的游戏才允许采样。以下两个入口都不连接串口、不按键、不保存画面或上传数据，也不切窗口。仅在获准看游戏时使用。离线预演用 `preview combat` 或 `preview combo`。

```powershell
# Run from the installed DragonLink folder using Python 3.9+.
python -B skill/controller.py watch
python -B skill/controller.py route
```

| 入口 / SDK | 返回结果 | 怎么用 |
|---|---|---|
| `dragon.watch()` | `vision.last.bar_score_pct`、`first_target_ms`、`first_decision_ms`、`confirm_ms` | 校准先看无怪，再对准单只近身小怪。检查血量、槽位和分数。决策未出现时延迟返回 -1。 |
| `dragon.route()` | `vision.trail`、`direction`、`x`、`y`、`support`、`reason` | 只读三帧。出现稳定光点链时给出 left / straight / right 和 1600×900 参考坐标。方向只表示局部走向。 |

- **战斗**　颜色和形状先提出候选，网络再评分。`bar_uncertain` 表示模型无法确认。至少两帧一致且画面有变化才产生模拟决策。目标采样周期 25 毫秒，窗口采集、串口握手和游戏响应都可能更慢。`watch` 只模拟普攻。明确启用的独立 `run combo` 按[本地规则](Combat.md)依次尝试 E、Q 和普攻。模型不选招，也不能确认技能是否可用。
- **路线**　先排除菜单、无效 HUD、战斗和画面冻结。分析画面中央偏下的金色连通区域。至少四个通过评分的光点组成连贯路径，最后两帧方向和位置一致，才返回 `visible`。单点、多条竞争路线、密集亮色、采样太慢等返回 `unclear`。`absent` 只说明本次采样没有检测到轨迹，不代表任务追踪已关闭。
- **V 键**　用同一轮的 `watch.route({stage,scene,trail,prompt,stalled,observation})`。`observation` 是 `route` 的完整回执。`trail`、`prompt` 由助手独立核对。金线已显优先沿路走。结果冲突先调整视角复核。只有两边一致未见轨迹、明确提示 V 追踪、阶段符合原有防重复规则时，才可能登记一次按键。此函数本身不发键。读屏失败或游戏失焦时停止。
- **剧情**　由独立的[剧情小模型和中文 OCR](Story.md)判断，不使用寻路或战斗模型代替对白阅读。

Both standalone commands require a focused game and return `submitted=completed=0`. They never open a port or persist pixels. Use `watch` in a quiet area and then facing a single nearby enemy. Compare the reported HP, slot and bar position with the current view. The target sampling period is 25 ms. Capture, board setup and game response add latency. `watch` simulates normal attacks only. The optional standalone `run combo` uses [local rules](Combat.md) to attempt E, Q and normal attacks. The model neither chooses skills nor checks readiness.

`route` checks three frames. It returns `visible` when at least four scored dots form a chain and the last two frames agree on its direction and position. Coordinates use a 1600×900 reference. A single point, competing trails, clutter or slow sampling can produce `unclear`. A result of `absent` cannot establish that tracking is off.

Pass the full receipt as `observation` to `watch.route({stage,scene,trail,prompt,stalled,observation})`. Review the ground and prompt independently. If a line is already visible, follow it. If observations disagree, inspect the scene from a different angle. Only a fresh reviewed prompt with no trail and no previous attempt in that stage may yield a ticket. The helper never sends V. Stop on loss of focus or unreadable frames.

## 训练、复验和局限 · Reproduction and limits

- 公开战斗模型使用 24 个卷积通道、128 个隐藏单元。105,000 张训练小图全部合成，其中基础样本 30,000 张、场景样本 60,000 张、模拟像素采样 15,000 张。仅场景样本按每张 35% 的概率将已有字形笔画染绿，血条和干扰图案使用同样的概率。仓库不含私有实战权重或游戏采样。
- 核对 `vision.cnn_frames` 和 `vision.cnn_evaluations` 了解多少帧实际进入网络、共打分多少次。未出现候选条的画面可以完全跳过网络。`bar_total_width` 表示估计整槽宽度。
- 路线模型用 NumPy 生成 18,000 张合成 RGB 小图，另用不同随机种子生成 4,500 张有更强噪声的测试小图。3×3 卷积、8 个通道、12 个隐藏单元，识别背景、血条、金色颗粒三个类别。[路线权重](PatchWeights.cs) 与 [C# 推理](PatchNet.cs) 一起编译。评分未经真实游戏分布校准。
- [验证脚本](vision/verify.py) 把相同的测试小图输入 Python 与 C#，比较分数。`Test.ps1` 另测完整合成画面、方向、模糊状态、模拟时序、串口回执和 SDK。离线通过不等于游戏实测。灯带、树叶、角色服饰、特效和低对比度金线仍可能误判。三帧观察后必须结合当前地面与任务提示复核。
- The public combat classifier uses 24 convolution channels and 128 hidden units. Its 105,000 synthetic patches comprise 30,000 base examples, 60,000 field examples and 15,000 simulated raster crops. Only field examples receive a 35% per-patch chance to tint existing glyph strokes green, equally for bars and distractors. Private gameplay weights and samples are excluded.
- Check `vision.cnn_frames` for frames that needed inference and `vision.cnn_evaluations` for individual scores. Frames with no candidates may skip inference. `bar_total_width` estimates the full track width.
- The trail model uses eight convolution channels, 12 hidden units and three classes. It trains on 18,000 synthetic patches with 4,500 noisier examples held out. Verify Python and C# scores on the same patches before rebuilding. Foliage, lamps, effects and low contrast may still confuse the detector in game.
- Training and parity verification require Python 3.10+ and NumPy. Normal use requires no training libraries. Scores and inference timings on synthetic fixtures do not measure accuracy or attack latency in game.

```powershell
# Offline, no board, no game. Only training regenerates weights.
python -B vision/verify.py
python -B vision/verify_combat.py
.\Test.ps1 -Python python
# Optional retraining in a working copy
python -B vision/train.py
python -B vision/train_combat.py
python -B vision/train_story.py
.\Build.ps1
```
