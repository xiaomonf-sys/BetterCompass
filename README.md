# 更好的指南针 · BetterCompass v1.1.2

《空洞骑士：丝之歌》的实时小地图与探索助手。小地图默认位于右上角，跟随角色移动，切换房间时立即定位。打开背包、原版地图或进入过场时自动收起。

**作者：[xiaomonf-sys](https://github.com/xiaomonf-sys) · 仅在作者本人 B 站和 [GitHub](https://github.com/xiaomonf-sys/BetterCompass) 免费发布。若付费购得，请直接退款并举报。**

## 安装

使用 **BepInEx 5** 加载，无需任何其他前置模组。将单个 `BetterCompass.dll` 放入游戏目录的 `BepInEx\plugins\BetterCompass\`（没有该文件夹就新建），启动游戏即可。

- **独立菜单**：按 `F6`，或点击主菜单、暂停菜单左下角的「更好的指南针」。第 1 项「打开菜单快捷键」可改绑；清除绑定后仍可从左下角进入。
- **已安装 Silksong.ModMenu**：可直接共存。检测到兼容版本（0.7.5、0.8.0）时，请在 ModMenu 中调整设置和使用游戏预览，内置菜单和独立快捷键会停用。

## 探索与追踪

- **实时小地图**：悲拗之海的 10 座独立岛屿分别显示，避免不同岛屿的标记混在一起。可显示本区死亡茧，回收后标记消失。
- **收集与任务**：提供 237 个收集品和 29 只跳蚤的实景提示，支持追踪 30 条任务线和 11 种特殊钥匙。
- **《纺络珍馐》**：详情页分五行列出食材，可逐项追踪。未获得的食材显示为原版黑色剪影；前置条件未满足时，该行会显示提示，尝试追踪时会轻微晃动。
- **钓鱼**：查看 60 种鱼的图鉴，支持全水域追踪。
- **地图工具**：用轮盘放置自定义标记，在地图上预览商店商品。
- **角色切换**：兼容 KnightInSilkSong。切换小骑士后，头像和指南针装备判定随当前角色更新。

## 常用操作

| 场景 | 默认操作 |
| --- | --- |
| 开关独立菜单 | 按 `F6`，按 `Esc` 逐层返回 |
| 移动小地图 | 按住左 `Alt` 唤出光标，用鼠标左键拖动，松开保存位置 |
| 缩放小地图 | 按 `=` / `-`，或在光标可见时将鼠标移到小地图上滚动滚轮（50%–250%） |
| 放置标记 | 在放大的地图上按住 `Alt`，在目标位置按住鼠标中键，移向轮盘中的图标后松开中键 |
| 删除标记 | 按住 `Alt`，右键点击自定义标记 |
| 追踪任务 | 在任务详情中长按界面提示的按键，追踪后短按同一键取消 |
| 手柄操作 | 暂停/主菜单按 `R3` 开关配置菜单（十字键/左摇杆导航）；大地图右摇杆移动准星，`R3` 查看详情，长按 `L3` 唤出标点轮盘，短按 `L3` 删除标点 |

设置自动保存到 `BepInEx\config\io.github.bettercompass.cfg`。关闭 `Enabled` 只关闭小地图，不影响小骑士在原版地图上的指南针兼容。

## 从源码构建

安装 .NET SDK，自备合法正版游戏和 BepInEx 5。仓库不含游戏本体文件。用 PowerShell 在仓库根目录运行，按提示输入包含 `Hollow Knight Silksong_Data` 和 `BepInEx` 的游戏根目录：

```powershell
$env:SilksongDir = Read-Host '游戏根目录'
dotnet build BetterCompass.csproj -c Release
```

产物为 `bin\BetterCompass\Release\netstandard2.1\BetterCompass.dll`。也可通过 MSBuild 属性 `-p:SilksongDir=...` 指定目录。默认构建不会部署到游戏。

`tests/OfflineChecks` 使用 .NET 9；`tests/SilksongMonoProbe` 需要 .NET Framework 4.7.2 targeting pack 和 Python。部分辅助脚本依赖本地分析数据（如 `tests/scene_areas.txt`），这些数据不随仓库分发。

## 授权

- 代码：[PolyForm Noncommercial License 1.0.0](LICENSE)。免费、源码可见，允许非商用学习与二次修改，严禁任何形式的商业用途、收费打包或倒卖。
- 原创图标与自定义文案：[CC BY-NC-SA 4.0](https://creativecommons.org/licenses/by-nc-sa/4.0/)（署名、非商用、相同方式共享）。

请保留作者署名 **xiaomonf-sys** 和[本仓库链接](https://github.com/xiaomonf-sys/BetterCompass)。
