# AI Aim Dodge

**作者：Kirisame dish**

**版本：1.0.2**
**BepInEx GUID：`com.kirisame.aimdodge`**

AI Aim Dodge 是一个面向 SPT 的 AI 瞄准躲避模块。当玩家准星持续锁定 AI，或玩家开火时，符合条件的 AI 会通过摆头、侧身、短促半蹲和快速回正等动作规避爆头线，同时尽量保持原本的移动与战斗节奏。

## 主要特性

- **准星触发自适应机动**：根据准星停留部位、移动速度和稳定程度，在摆头、侧身、半蹲点蹲和站起回正之间切换。
- **开火触发强化闪避**：玩家开火后进入短暂强化窗口；持续开火会刷新窗口，结束后进入冷却，避免 AI 永久处于闪避状态。
- **短促半蹲脉冲**：以快速下蹲并回正为主，减少 AI 长时间蹲立导致移动迟缓、暴露爆头线的问题。
- **姿势安全还原**：关闭模块或 AI 脱离锁定后，会释放临时姿势写入并恢复原始移动状态。
- **Fika 联机相机瞄准同步**（1.0.2 起）：Fika 客机把真实镜头瞄准数据（位置、朝向、视野、转速，约 60Hz）发给主机，主机用与本地一致的瞄准、跟踪连招和开火判定逻辑驱动闪避；旧版对方自动回退旧同步。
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

- 主机与客机都需要安装 1.0.2 才能启用相机瞄准同步；一方是旧版时自动回退旧同步（仍可用，但客机触发和连招会明显变弱）。旧版主机收到 1.0.2 客机的握手包时，可能短暂刷少量未注册包的异常日志（客机最多尝试 5 次、约 12 秒，之后停止握手并回退旧同步），不影响使用。
- Fika 中 Bot 由主机权威运行。客机触发的闪避流程是：客机发送相机瞄准包 → 主机扫描判定并让 Bot 闪避 → 主机把 Bot 动作同步回客机屏幕。
- **延迟限制**：Fika 的 Bot 姿态同步最高 30Hz（33ms/帧；需 Fika `Send Rate = High`，默认 `Medium` 为 20Hz / 50ms 每帧，会再多约 15–35ms），客机插值缓冲约 50ms，再加上客机瞄准包采样（默认扫描间隔 0.033s 下为 ≤16.5ms，扫描间隔调大时发送间隔同步变长）、主机扫描（33ms 周期，平均约 16ms）与往返网络延迟，客机看到自己触发的闪避通常比主机本地晚约 **130–180ms**（低延迟联机；ping 越高越晚）。这部分延迟来自 Fika 的主机权威同步机制，插件无法消除。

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
> `AimDodge.PatchProbe` 的 net48 源码宿主目标会跳过 `FikaCameraLink.cs` / `AimCameraPacket.cs`（Fika.Core 仅支持 netstandard2.1）；net8.0 目标正常引用全部源码。

编译：

```
dotnet build -c Release
```

产物在 `bin/Release/netstandard2.1/AimDodge.dll`，复制到 `<SPT 根目录>\BepInEx\plugins\AimDodge\` 即可。

> `bin/`、`obj/` 已在 `.gitignore` 中忽略，不会被提交。

## 更新日志

### 1.0.2

- **新增 Fika 相机瞄准同步**（协议 1）：客机经 Hello/Ack 握手后以约 60Hz 发送真实相机数据（位置、朝向、投影、水平转速），主机用与本地等价的瞄准、持续跟踪连招和开火判定逻辑驱动闪避。
- **修复 Fika 远端玩家被存活检查跳过**：改用通用 `HealthController`（远端玩家是 `ObservedPlayer`，其 `ActiveHealthController` 为空）。
- 兼容回退：对方为旧版或视角数据超过 0.5 秒未更新时自动走旧同步；主机与客机都需更新到 1.0.2 才能启用新同步（旧版主机在握手期间可能短暂报少量未注册包异常）。
- 调试日志增强（`Debug log = true` 时）：`fika-scan ... views=...`、`source=fika-aim/fika-tracked/fika-fire/local-*`、`fika-camera-send/recv`。
- 已知限制（Fika 同步）：Fika 以最高 30Hz（33ms/帧，`Send Rate = High`）加约 50ms 插值回传 Bot 动作，客机看到的闪避反应通常比主机本地晚约 **130–180ms**（含网络延迟；Fika 默认 `Send Rate = Medium` 时再多约 15–35ms），无法由插件消除。

## 许可证

本项目使用 [MIT License](LICENSE)。

