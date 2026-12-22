# AI Aim Dodge

**作者：Kirisame dish**

**版本：1.0.3**
**BepInEx GUID：`com.kirisame.aimdodge`**

AI Aim Dodge 是一个面向 SPT 的 AI 瞄准躲避模块。当玩家准星持续锁定 AI，或玩家开火时，符合条件的 AI 会通过摆头、侧身、短促半蹲和快速回正等动作规避爆头线，同时尽量保持原本的移动与战斗节奏。

## 主要特性

- **准星触发自适应机动**：根据准星停留部位、移动速度和稳定程度，在摆头、侧身、半蹲点蹲和站起回正之间切换。
- **开火触发强化闪避**：玩家开火后进入短暂强化窗口；持续开火会刷新窗口，结束后进入冷却，避免 AI 永久处于闪避状态。
- **短促半蹲脉冲**：以快速下蹲并回正为主，减少 AI 长时间蹲立导致移动迟缓、暴露爆头线的问题。
- **姿势安全还原**：关闭模块或 AI 脱离锁定后，会释放临时姿势写入并恢复原始移动状态。
- **Fika 客机本地预测与多人仲裁**（1.0.3 起）：触发闪避的客机先在本地出动作（无网络往返等待），同时把 Intent 发给主机确认或纠正；其他客机通过主机广播的 Event 提前预览（约一个网络单程）。主机仍是唯一权威，负责合并所有瞄准者（含主机玩家自己）的争夺与方向，旧版对方自动回退旧同步。
- **SAIN / 原版双路线**：不依赖 SAIN；安装 SAIN 时仅增加输出层，不修改 SAIN 的战斗决策。
- **身份白名单兼容**：只接管明确允许的 AI 身份，不会因为检测到某个 Mod 就默认接管全部 Bot。
- **可选测试模式**：可临时让所有 Bot 参与高频动作测试，便于快速验证适配效果。

## 默认接管范围

独立版默认只接管：

- BlackDiv
- ISB Special Forces

以下身份默认关闭，可在配置中单独开启：

- EventRotator 自定义 AI
- GUS
- Scourge
- PMC
- Scav
- Boss
- Boss 小弟
- BTR

未安装对应 Mod 时不会报错；未知自定义身份默认不接管。

## 安装

将压缩包内容解压到游戏根目录，确保文件位于：

```text
BepInEx/plugins/AimDodge/AimDodge.dll
BepInEx/config/com.kirisame.aimdodge.cfg
```

首次启动游戏后会自动生成配置文件。

## 配置说明

配置文件：

```text
BepInEx/config/com.kirisame.aimdodge.cfg
```

常用选项：

| 配置 | 说明 | 默认值 |
|---|---|---|
| `Enabled` | 模块总开关 | `true` |
| `Adaptive evasion` | 准星自适应机动 | `true` |
| `Enable body lean` | 允许侧身 | `true` |
| `Enable quick crouch` | 允许短促半蹲 | `true` |
| `Enable fire dodge boost` | 开火强化闪避 | `true` |
| `Fire dodge duration (seconds)` | 单次开火强化窗口 | `1.0` |
| `Fire dodge cooldown (seconds)` | 开火强化冷却 | `30.0` |
| `Fire dodge speed multiplier` | 强化期间动画速度倍率 | `1.5` |
| `Fika client prediction` | Fika 客机本地预测（仅客机生效，主机仍为唯一权威） | `true` |
| `Test mode (all bots)` | 所有 Bot 参与测试 | `false` |

兼容性开关位于同一配置文件，可按需启用 `Compatibility - EventRotator custom AI`、`Compatibility - GUS`、`Compatibility - Scourge` 等选项。

## 与 EventRotator 的关系

AimDodge 可独立运行，也已被 EventRotator 集成。

- 同时安装独立版和 EventRotator 内置版时，**独立版优先**。
- EventRotator 检测到 `com.kirisame.aimdodge` 后会跳过内置副本，避免双重接管。
- EventRotator 网页端的 AI 闪避总开关只控制内置副本，不控制独立版。

## 兼容性

- SPT 4.1.x
- BepInEx 5
- 可选：Fika（联机）、SAIN、BlackDiv、ISB Special Forces、EventRotator
- 未安装可选 Mod 时，模块仍可正常加载

### Fika 联机说明

**协议与权威**
- 1.0.3 使用协议 2：`Hello/Ack` 握手后，触发闪避的客机发送 `Intent`（动作、方向、瞄准视野与开火几何），主机用单份 `DodgeState` 权威判定并回复 `Result`（接受/纠正/拒绝），同时向所有客机广播 `Event`（动作变化、争夺标记、动作结束）。主机保留 1.0.2 的相机协议 1 兼容路径。
- 客机本地预测只在本地表现层先行驱动 `ObservedPlayer` 的姿势、侧身和头颈旋转，并在 Fika 快照追上主机动作前压住快照覆盖；主机 `Result` 接受或 `Event` 确认后平滑交还给 Fika 快照，拒绝或超时则自动回滚。
- 其他客机通过主机 `Event` 预览闪避（约一个网络单程延迟，仍非 0）；主机 `Event` 每 0.4 秒心跳刷新活动状态，结束时广播 `None` 释放头部预览。
- **多人 / 主机同目标争夺**：主机统计 0.5 秒窗口内所有瞄准者（含主机玩家本人）。优先级：开火压力 > 头部 > 胸部/腹部/肢体/未知，同级取准星更居中者；同侧合并摆头/侧身方向，两侧夹击优先短促半蹲（不可用时半蹲/现有动作）。主机已有该 Bot 的活动闪避状态时，客机不再另起本地预测，而是跟随主机广播（`Contested` 标记随事件下发）；未激活时的争夺由主机收到首个 Intent 时合并仲裁。
- **延迟表现**：触发闪避的客机本地动作几乎没有额外网络延迟（瞄准触发仍按本地扫描间隔采样，默认 0.033 秒；开火触发同帧开始），其他客机预览约等于主机到该客机的一个网络单程；若主机判定不同或争夺仲裁改变动作，客机会在一次往返内被纠正/回滚。Fika 快照仍负责主机权威状态的最终同步与交还，ping 越高确认/纠正越慢。
- **手动修改 Fika 配置（不自动修改）**：打开 `BepInEx/config/com.fika.core.cfg`，把 `Send Rate = Medium` 改为 `Send Rate = High`（主机与客机都建议修改），保存后重启游戏/战局。`High` 让 Fika 快照以最高 30Hz 发送；保持 `Medium`（20Hz）会增加约 15–35ms 的主机快照追赶/交还时间，也会略降低其他客机后续姿态更新的平滑度。
- **兼容与回退**：主机与客机都为 1.0.3 时启用协议 2；客机 1.0.3 遇到旧主机时先尝试 3 次协议 2 握手（每秒一次），无响应则回退 1.0.2 的协议 1 相机同步，旧主机可能短暂记录少量未注册包异常日志；旧客机连 1.0.3 主机仍走协议 1（主机即时处理相机包，客机无本地预测）。一方旧版时功能仍可用，但失去了客机本地 0 延迟预测与 Event 预览，延迟表现退回 1.0.2（约 130–180ms）。
- 关闭 `Fika client prediction` 后，客机不再本地预测或预览，改为主机收到相机包后立即判定并等快照回传。
- **排查日志**：反馈联机问题时，请把主机和所有客机的配置 `Debug log` 都设为 `true` 后复现，并收集各自的 `BepInEx/LogOutput.log`。常用日志关键字：
  - 握手：`Fika v2 handshake`、`host accepted protocol`、`fika-hello-send`、`host did not answer`
  - 客机预测：`client prediction`、`client-intent`、`client-result`、`client-event-recv`、`client-handoff`、`client-snapshot-pose-match`、`client-snapshot-tilt-match`、`client prediction end ... reason=...`
  - 主机判定与仲裁：`fika-intent`、`authority-event`、`multi-aim merged`、`fika-scan`、`started ... source=fika-*`
  - 相机流：`fika-camera-send`、`fika-camera-recv`

## 设计边界

- 只控制移动、姿势、头部和侧身等输出，不替代 AI 的索敌、射击或战术决策。
- 对 SAIN 与 ISB 保留其战斗逻辑和状态所有权。
- 使用纯身份白名单判定兼容性，不依赖 Mod 是否安装作为唯一判断条件。

## 从源码编译

仓库里不含游戏程序集，`AimDodge.csproj` 用 `HintPath` 指向本机的 SPT 安装位置，**每个人第一次编译前要先改成自己的路径**。

需要引用的 DLL（8 个）：

```
<SPT 根目录>\BepInEx\core\BepInEx.dll
<SPT 根目录>\BepInEx\core\0Harmony.dll
<SPT 根目录>\BepInEx\plugins\Fika\Fika.Core.dll
<SPT 根目录>\EscapeFromTarkov_Data\Managed\Comfort.dll
<SPT 根目录>\EscapeFromTarkov_Data\Managed\UnityEngine.dll
<SPT 根目录>\EscapeFromTarkov_Data\Managed\UnityEngine.CoreModule.dll
<SPT 根目录>\EscapeFromTarkov_Data\Managed\UnityEngine.PhysicsModule.dll
<SPT 根目录>\EscapeFromTarkov_Data\Managed\Assembly-CSharp.dll
```

两种做法任选：

1. **直接改**：把 `AimDodge.csproj` 里 8 条 `HintPath` 换成你自己的路径；
2. **用属性覆盖**（不改仓库文件）：在项目同目录建一个 `LocalPaths.props`，内容如下，然后在 `AimDodge.csproj` 顶部 `<Project ...>` 之后加一行 `<Import Project="LocalPaths.props" Condition="Exists('LocalPaths.props')" />`。

```xml
<Project>
  <PropertyGroup>
    <SPT_DIR>D:\PureEFTv4.1\EFTv4.1</SPT_DIR>
  </PropertyGroup>
</Project>
```

> `Fika.Core.dll` 只在编译期引用（`Private=false`），运行时是 BepInEx 软依赖：没装 Fika 也能正常加载，不会报错。
> `AimDodge.PatchProbe` 的 net48 源码宿主目标会跳过 `FikaCameraLink.cs` / `AimCameraPacket.cs` / `AimDodgePacket.cs` / `FikaClientPrediction.cs`（Fika.Core 仅支持 netstandard2.1）；net8.0 目标正常引用全部源码。

编译：

```
dotnet build -c Release
```

产物在 `bin/Release/netstandard2.1/AimDodge.dll`，复制到 `<SPT 根目录>\BepInEx\plugins\AimDodge\` 即可。

> `bin/`、`obj/` 已在 `.gitignore` 中忽略，不会被提交。

## 更新日志

### 1.0.3

- 修复了 Fika 客机触发闪避需等主机快照回传、延迟约 130–180ms 的问题：客机现在本地立即开始预测动作，主机确认后交还快照，拒绝或超时自动回滚。
- 修复了多名客机或主机与客机同时瞄准同一 Bot 时各自触发、方向冲突的问题：主机统一收集瞄准者并按优先级与两侧夹击规则合并决策。
- 修复了 Fika 客机触发时主机要等下一轮 33ms 扫描才判定的问题：主机收到协议 2 `Intent` 或协议 1 相机包后立即处理。
- 新增协议 2（`Hello/Ack/Intent/Event/Result`）：其他客机可通过主机 `Event` 预览闪避，主机以 0.4 秒心跳保持活动状态并在结束时释放；旧版主机自动回退协议 1 相机同步。
- 新增配置 `Fika client prediction`（默认 `true`），仅控制客机本地预测/预览，主机权威不变。
- 说明：请手动将 Fika 配置 `BepInEx/config/com.fika.core.cfg` 中的 `Send Rate` 从 `Medium` 改为 `High`（插件不会自动改 Fika 配置）。

### 1.0.2

- **新增 Fika 相机瞄准同步**（协议 1）：客机经 Hello/Ack 握手后以约 60Hz 发送真实相机数据（位置、朝向、投影、水平转速），主机用与本地等价的瞄准、持续跟踪连招和开火判定逻辑驱动闪避。
- **修复 Fika 远端玩家被存活检查跳过**：改用通用 `HealthController`（远端玩家是 `ObservedPlayer`，其 `ActiveHealthController` 为空）。
- 兼容回退：对方为旧版或视角数据超过 0.5 秒未更新时自动走旧同步；主机与客机都需更新到 1.0.2 才能启用新同步（旧版主机在握手期间可能短暂报少量未注册包异常）。
- 调试日志增强（`Debug log = true` 时）：`fika-scan ... views=...`、`source=fika-aim/fika-tracked/fika-fire/local-*`、`fika-camera-send/recv`。
- 已知限制（Fika 同步）：Fika 以最高 30Hz（33ms/帧，`Send Rate = High`）加约 50ms 插值回传 Bot 动作，客机看到的闪避反应通常比主机本地晚约 **130–180ms**（含网络延迟；Fika 默认 `Send Rate = Medium` 时再多约 15–35ms），无法由插件消除。

## 许可证

本项目使用 [MIT License](LICENSE)。

