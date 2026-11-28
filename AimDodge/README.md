# AI Aim Dodge

**作者：Kirisame dish**

**版本：1.0.1**
**BepInEx GUID：`com.kirisame.aimdodge`**

AI Aim Dodge 是一个面向 SPT 的 AI 瞄准躲避模块。当玩家准星持续锁定 AI，或玩家开火时，符合条件的 AI 会通过摆头、侧身、短促半蹲和快速回正等动作规避爆头线，同时尽量保持原本的移动与战斗节奏。

## 主要特性

- **准星触发自适应机动**：根据准星停留部位、移动速度和稳定程度，在摆头、侧身、半蹲点蹲和站起回正之间切换。
- **开火触发强化闪避**：玩家开火后进入短暂强化窗口；持续开火会刷新窗口，结束后进入冷却，避免 AI 永久处于闪避状态。
- **短促半蹲脉冲**：以快速下蹲并回正为主，减少 AI 长时间蹲立导致移动迟缓、暴露爆头线的问题。
- **姿势安全还原**：关闭模块或 AI 脱离锁定后，会释放临时姿势写入并恢复原始移动状态。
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
- 可选：SAIN、BlackDiv、ISB Special Forces、EventRotator
- 未安装可选 Mod 时，模块仍可正常加载
- 支持 Fika 房主与 Fika Headless；非房主客户端不会改写 Bot 姿态
- 已安装 Fika 但进行单机游戏时，仍按单机模式正常运行

## Fika 联机说明

Fika 房主端会使用服务器同步的玩家朝向与真实开枪射线判断瞄准和开火压力。多玩家同时瞄准同一只 AI 时，扫描会轮流处理各玩家的观测，不会让非房主客户端直接控制 Bot。普通房主使用房主客户端模拟 Bot；使用 Fika Headless 时，由无头客户端负责模拟和写入姿态。

## 设计边界

- 只控制移动、姿势、头部和侧身等输出，不替代 AI 的索敌、射击或战术决策。
- 对 SAIN 与 ISB 保留其战斗逻辑和状态所有权。
- 使用纯身份白名单判定兼容性，不依赖 Mod 是否安装作为唯一判断条件。

## 从源码编译

仓库里不含游戏程序集，`AimDodge.csproj` 用 `HintPath` 指向本机的 SPT 安装位置，**每个人第一次编译前要先改成自己的路径**。

需要引用的 DLL（7 个）：

```
<SPT 根目录>\BepInEx\core\BepInEx.dll
<SPT 根目录>\BepInEx\core\0Harmony.dll
<SPT 根目录>\EscapeFromTarkov_Data\Managed\Comfort.dll
<SPT 根目录>\EscapeFromTarkov_Data\Managed\UnityEngine.dll
<SPT 根目录>\EscapeFromTarkov_Data\Managed\UnityEngine.CoreModule.dll
<SPT 根目录>\EscapeFromTarkov_Data\Managed\UnityEngine.PhysicsModule.dll
<SPT 根目录>\EscapeFromTarkov_Data\Managed\Assembly-CSharp.dll
```

两种做法任选：

1. **直接改**：把 `AimDodge.csproj` 里 7 条 `HintPath` 换成你自己的路径；
2. **用属性覆盖**（不改仓库文件）：在项目同目录建一个 `LocalPaths.props`，内容如下，然后在 `AimDodge.csproj` 顶部 `<Project ...>` 之后加一行 `<Import Project="LocalPaths.props" Condition="Exists('LocalPaths.props')" />`。

```xml
<Project>
  <PropertyGroup>
    <SPT_DIR>D:\PureEFTv4.1\EFTv4.1</SPT_DIR>
  </PropertyGroup>
</Project>
```

编译：

```
dotnet build -c Release
```

产物在 `bin/Release/netstandard2.1/AimDodge.dll`，复制到 `<SPT 根目录>\BepInEx\plugins\AimDodge\` 即可。

> `bin/`、`obj/` 已在 `.gitignore` 中忽略，不会被提交。

## 许可证

本项目使用 [MIT License](LICENSE)。

