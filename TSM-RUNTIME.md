# TSM 本体运行时与嵌合兽修订

本次面向 TSM 1.1.341，创意工坊 ID 为 2852411866。检查环境为 Windows、Barotrauma 1.15.40.0、LuaCsForBarotrauma 1.0.125。保留换弹 0.2.6 的入枪计时机制、枪械数值、原有快捷键、物品标识、素材与任务。Home & Harbor 附属包和 DLC 未改动。

## 安装与回退

1. 双方退出游戏和专服。保留原版及存档备份，复制完整的 TSM 1.1.341 到 LocalMods 测试目录。
2. 将 `TSM-1.1.341-Combined.zip` 解压到这份副本内能看到 `filelist.xml` 的目录，合并同名目录并覆盖文件。只测试一部分时，`Runtime` 包提供 Lua、C# 和配套物品 XML，`EyiMotion` 包仅含五份角色 XML。合并包已经包含两者。请勿在其上再覆盖早期单文件换弹补丁。
3. 服务端与所有客户端使用同一套文件，禁用其余 TSM 副本，启用 LuaCs 及 C# 后完整重启。原生槽位可以保住组件顺序。没有 C# 时，缩放、军需、感染区、屏幕播放与其他 C# 功能不完整，避免用这种状态保存正式战役。
4. 回退时停机切回保留的完整副本。新版增加了入口和模块文件，只用旧文件覆盖无法清除新增脚本。若已在新版中保存自定义屏幕或穿戴设置，回退时一并恢复备份存档。

Git 分支保留了 1.1.340 文件清单以及适配旧弹匣的 `MagazineFeedCompatibility.cs`。1.1.341 覆盖包不携带这两个文件，不重写本体版本号，不含 DLL、贴图或音效。编译和组件测试分别覆盖了这两种代码组合。

## 故障与日志

截图中的首个异常发生在 `tsm_rz_3a` 实例化时。旧 XML 直接使用自定义组件名。客户端找不到 `TsmScalingWearable` 时，穿戴组件及其嵌套灯光都会缺失。该物品只剩 `ItemContainer`，收到服务端按组件序号发送的状态时就可能读错对象。后续 `IServerSerializable` 异常与这种错位相符。单机也会丢失穿戴功能。仅凭该截图无法判定每次 LuaCs 未加载的起因。

| 物品 | 原生 XML 槽位 | C# 就绪时的实现 |
| --- | --- | --- |
| `tsm_rz_3a`、`tsm_rap_suit` | `Wearable` | `TsmScalingWearable` |
| `tsmqm_terminal` | `ItemComponent` | `TSMTerminal` |
| `tsm_radiation_zone` | `ItemComponent` | `FogZoneComponent` |
| `set_videoscreen` | `ItemComponent` | `VideoScreenComponent` |

- 启动时检查两端日志中的 `[TSM组件] 原生槽位检查 5/5`、`构造失败 0`、`[TSM] C# 模块` 和 `生命周期异常 0`。槽位检查只反映预制件配置，后续创建物品仍需留意带物品标识的降级日志。配件分组与 WeaponMaster 单独报告局部失败。
- 有换弹提示而完全没有 C# 启动日志时，先看 LuaCs 最早的编译、加载和插件激活异常，再核对双方游戏、LuaCs、模组版本及重复副本。Lua 加载成功无法证明 C# 已启动。
- 屏幕显示和暂停由服务端同步。专用消息 `tsm.screen.req.1` 和 `tsm.screen.state.1` 携带实体 ID 和状态字节。客户端尝试查询初值，服务端校验目标、访问权与请求频率。旧存档读取时仅在副本中转换五种物品对应的旧标签，保留原始输入。

## 扩展方式

- C# 由 `CSharp/Shared/TsmPlugin.cs` 一个入口接收 LuaCs 生命周期和服务注入。新功能实现 `TSM.Runtime.IRuntimeModule` 并在入口中注册工厂。客户端专用代码放在 Client 目录并用 CLIENT 限定注册。共享组件最先安装，卸载时最后移除。模块启动失败会单独清理并记录异常。编译错误仍会阻止整个程序集启动。
- 新组件在 `TsmComponents.cs` 的 `Prefabs` 中登记物品、标记、旧标签与构造函数。原生和增强实现的组件队列及联网接口必须一致。独立功能使用独立 Harmony ID，释放时清理自己的回调和缓存。
- Lua 保留原 Autorun 文件名，业务代码位于 `Lua/Modules` 或原有 Scripts、Cards、Reload 目录。入口调用 `runtime.load(path, id, file)`，路径相对 Lua，不加扩展名。启动时通过 `hook`、`patch`、`receive`、`onStop` 管理注册和释放。定时器要检查停止状态，跨局缓存另在 roundEnd 重置。可选 C# 类型通过 `tryStatic` 按需查找，失败后最短五秒再试。
- 26 条 Neurotrauma 加成按原顺序处理。快捷键、换弹姿势在 C# 延后就绪时可以重新绑定。牌桌、肩甲扫描、门、激光和火力支援等各自管理清理。保留原先未启用的脚本状态。

## 嵌合兽

参考原版 Husk_chimera 的四足步态，按 eyi 自己的四肢比例重新设置足部参考关节、牵引点、前后腿相位与身体姿态。保留 17 个肢体、16 个关节、攻击、贴图和移动速度。对照页采用原图集和物理采样，不包含地形碰撞、AI 寻路或攻击混合。

| 动作 | 移速 | 调整前躯干角度跨度 | 调整后 |
| --- | ---: | ---: | ---: |
| 步行 | 1.5 | 8.8° | 5.6° |
| 奔跑 | 3.4 | 16.8° | 11.6° |
| 慢游 | 1.4 | 44.2° | 28.9° |
| 快游 | 3.2 | 33.0° | 30.3° |

各模式强制水平移动，以 60 Hz 推进 300 帧。角度跨度按第 100 至 299 帧的最大值减最小值计算。单次模拟仅用于对照参数，不能代表所有实机地形。

## 回归方法

在仓库根目录用 PowerShell 7 运行。将 `$game` 指向隔离的游戏副本，`$lc` 指向 LuaCs 根目录，`$base` 指向完整 TSM，`$src` 指向分支本体目录或已覆盖补丁的完整测试副本。每个原生测试使用新的进程。

```powershell
$out = (New-Item -ItemType Directory -Path (Join-Path ([IO.Path]::GetTempPath()) ([guid]::NewGuid()))).FullName
pwsh -NoProfile -File tools/tsm-check/compile.ps1 -Game $game -LuaCs $lc -Mod $src -OutputDirectory $out
foreach ($side in 'Client','Server') {
    pwsh -NoProfile -File tools/tsm-check/components.ps1 -Game $game -LuaCs $lc -Mod $base -Scripts $src -Assemblies $out -Side $side
}
pwsh -NoProfile -File tools/tsm-check/runtime.ps1 -LuaCs $lc -Scripts $src
pwsh -NoProfile -File tools/tsm-check/test.ps1 -Game $game -LuaCs $lc -Mod $base -Scripts $src
pwsh -NoProfile -File tools/tsm-check/gait.ps1 -Game $game -Mod $src -OutputDirectory $out
```

本次双端 Release 编译零错误、零警告。五种物品在原生、增强、原生、增强、原生五轮构造中保持相同顺序及服务端状态接口。另检查两件装备的倍率、13 条商品、旧存档属性、显示状态字节和截断消息。35 份 Lua 文件通过 MoonSharp 解析。单机、联机客户端和专服模拟启动、重复加载、故障注入、反向卸载、253 项逐发与 80 项弹匣检查通过。测试日志中的 intentional startup failure 和缺失拖拽接口均为主动注入的用例。

尚未进行真人联机长局。发布前应实机检查中途加入、跨轮重连、混装其他模组、装备穿脱、屏幕播放及嵌合兽上下坡和出入水。
