# 联想小新 · AC 关屏降频 · Lenovo LowPower

插电时，屏幕因闲置超时关闭后，把当前电源方案 AC 分支的处理器最小/最大状态复制成电池（DC）分支的值；屏幕点亮立即还原。电池供电时完全不介入。

一个 WinForms 单文件 exe：免安装、免管理员权限，常驻后台，只监听显示器开关和供电切换两个电源事件。

![界面截图](docs/images/ui.png)

## 它解决什么

联想小新 / IdeaPad 插电时默认用较高的处理器最低状态。屏幕关了、人不在，机器仍然按这个最低状态待机，频率和温度都下不来。

这个工具在「插电 + 屏幕关闭」时，把 DC 分支的处理器设置套到 AC 分支，让待机频率降到电池档；亮屏再写回原值。它不改电源方案本身，也不改电池分支。

适合：

- 联想小新 / IdeaPad，Win10 / Win11。
- 插电合盖、关屏下载、挂机、放音乐等「屏幕黑着但机器还要工作」的场景。
- 想让关屏待机更凉一点、频率更低一点，但不希望装电源管理套件。

不适用：

- 需要睡眠 / 休眠策略、亮度调节、风扇曲线的场景。
- 想靠它提升续航：插电时省下的电非常有限，主要收益是待机频率与温度。

## 快速开始

1. 下载 [`dist/LowPower.exe`](dist/LowPower.exe)，放到一个固定目录（例如 `C:\LenovoQuickFix\联想小新笔记本最低运行\`）。
2. 双击运行，不用安装、不用管理员权限。
3. 勾选 **开机自启（后台运行）**，让它在登录后静默驻留。
4. 按需设置 **插入电源时，闲置以下时间后关闭屏幕**；设为「从不」就不会自动关屏，降频只在手动关屏时触发。

程序不会创建桌面快捷方式，也不会写「应用和功能」卸载项；整个工具就是一个 exe 和同目录的几个运行时文件。

## 界面说明

- **插入电源时，闲置以下时间后关闭屏幕**：读写当前电源方案 AC 分支的 `VIDEOIDLE`，档位与 Windows 电源设置一致，0 = 从不。只改交流（插电）分支，改完立即生效。
- **开机自启（后台运行）**：勾选后写 `HKCU\Software\Microsoft\Windows\CurrentVersion\Run\LenovoLowPower`，值固定为 `"...\LowPower.exe" --hidden`；取消则删除。登录后无窗口启动。
- **隐藏托盘 / 显示托盘**：在「回到默认」右侧，点一下切换；状态写入 `prefs.ini`（`tray=1/0`），重开界面和重启都保持。未勾选开机自启时置灰不可点。
- **立即关屏**：关闭显示器，等同把关屏超时提前到现在；点击后主窗口自动收起，进程继续后台运行，托盘状态不变。关屏指令延迟 1 秒发出，避开点击动作本身被系统判成唤醒、屏幕黑一下又亮。未勾选开机自启时置灰不可点。
- **LowPower 状态**：`LowPower：` 黑色，后接 `生效中` 绿色或 `未启用` 灰色。
- **回到默认**：还原改动前的 AC 值、插电关屏超时，恢复托盘默认显示并取消自启；程序继续运行。
- **卸载**：还原 AC 值与插电关屏 → 删除自启 → 退出 → 删除整个程序目录。执行前有二次确认。

「回到默认」回到的是本程序第一次改动之前的 AC 值，不是 Windows 出厂值。本机测试时 AC 最小为 80%，所以默认回到 80%。

## 托盘与启动方式

| 启动方式 | 表现 |
|---|---|
| 双击 exe（无参数） | 窗口启动；托盘按「隐藏/显示托盘」的持久状态决定 |
| `LowPower.exe --hidden` | 后台启动：无窗口；托盘同样按按钮状态决定 |
| 开机自启 | 固定写 `--hidden`；登录后无窗口，托盘按按钮状态决定 |

- **单击托盘图标**：显示主界面。托盘没有右键菜单。
- **关闭窗口（X）**：窗口收进后台，不退出进程；即使托盘隐藏，也会保持运行。
- **点「立即关屏」**：显示器关闭的同时主窗口自动收起，效果与点 X 相同。
- **再次双击 exe**：不会开第二个实例，而是唤出已在运行的窗口。
- **退出**：使用命令行 `LowPower.exe --quit`，会执行「回到默认」并退出。

## 命令行

| 参数 | 作用 |
|---|---|
| （无） | 窗口启动 |
| `--hidden` | 后台启动：无窗口；托盘按「隐藏/显示托盘」状态 |
| `--quit` | 让正在运行的实例执行「回到默认」并退出 |
| `--probe` | 只读自检，把当前电源读数写进 `probe.txt` |
| `--probe-write` | 自检并按原值写回 AC 最小值、AC 关屏超时，验证写权限 |

`--probe` / `--probe-write` 不启动常驻界面，适合排查「为什么没生效」。`--probe-write` 只写回原值，不会留下改动。

## 工作方式

```text
LowPower.exe
  → RegisterPowerSettingNotification
      GUID_CONSOLE_DISPLAY_STATE      显示器开/关
      GUID_SESSION_DISPLAY_STATUS     会话显示状态
      GUID_ACDC_POWER_SOURCE          AC / DC 切换
  → 插电 + 屏幕关闭
      PowerReadDCValueIndex(THROTTLE_MIN / THROTTLE_MAX)
      PowerWriteACValueIndex(同一个值)
  → 屏幕点亮 / 拔电
      写回改动前的 AC 值
```

- 处理器子组：`54533251-82be-4824-96c1-47b60b740d00`
- 最小状态：`893dee8e-2bef-41e0-89c6-b55d0929964c`
- 最大状态：`bc5038f7-23e0-4960-96da-33abaf5935ec`
- 显示子组：`7516b95f-f776-4464-8c53-06167f40cc99`
- 关屏超时：`3c0bc021-c8a8-4e07-a973-6b14cbcb2b7e`

第一次改动前把 AC 原值写入 `state.ini`；如果进程被强杀，下次启动会先按 `state.ini` 还原，再按当前屏幕状态决定是否重新降频。插电关屏的原值写入 `video.ini`，点「回到默认」「卸载」或 `--quit` 时写回。覆盖前会留 `video.ini.bak-<时间戳>`。

## 实际效果

本机测试：小新 Air 14 2020（R5 4600U，Win11，平衡方案）。

| 项目 | AC（插电） | DC（电池） |
|---|---|---|
| 处理器最小状态 | 80% | 5% |
| 处理器最大状态 | 100% | 100% |
| 关屏超时 | 从不 | 从不 |

关屏后 AC 最小变为 5%，实际频率约 `1.68GHz → 1.4GHz`（硬件最低 P-State 约 1.4GHz）；最大仍为 100%，有负载时照常睿频。省电不到 0.5W，主要收益是待机频率与温度，不是续航。

## 文件与配置

运行时会在 exe 同目录生成：

| 文件 | 用途 |
|---|---|
| `lowpower.log` | 运行日志 |
| `state.ini` | 降频前的 AC 原值，异常退出恢复用 |
| `video.ini` | 插电关屏原值 |
| `video.ini.bak-*` | 还原前对当前值的备份 |
| `prefs.ini` | 托盘显示状态 `tray=1/0` |
| `probe.txt` | `--probe` / `--probe-write` 输出 |

这些文件都不在系统目录，删除程序目录即可清理干净（自启项需先取消或点「卸载」）。

## 构建

需要 .NET Framework 4.x（Win10/11 自带），不需要 Visual Studio 或 SDK。

运行 `build.cmd`，或手动：

```powershell
C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe `
  /target:winexe /optimize+ `
  /win32icon:assets\LowPower.ico `
  /out:dist\LowPower.exe src\LowPower.cs `
  /r:System.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll
```

源码只有一个 `src/LowPower.cs`，使用 C# 5 语法，能直接被 `csc.exe` 编译。

## 文件结构

```text
lenovo-lowpower/
├── README.md
├── LICENSE
├── build.cmd
├── .gitignore
├── src/LowPower.cs
├── assets/LowPower.ico
├── dist/LowPower.exe
└── docs/
    ├── images/ui.png
    └── 实测记录.md
```

## 卸载

1. 打开界面，点「卸载」，按提示确认；或运行 `LowPower.exe --quit` 先还原并退出。
2. 确认 `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` 下的 `LenovoLowPower` 已删除。
3. 删除整个程序目录。

「卸载」按钮会还原 AC 值、插电关屏、自启项，然后删除目录；删除后不可恢复。

## 已知限制

- 只作用于当前电源方案（本机为「平衡」）。切换方案后按新方案读写。
- 只改处理器最小/最大状态和 AC 关屏超时，不动睡眠、休眠、亮度、风扇。
- 关屏超时只在主动改下拉时写入；正常收进托盘或直接结束进程不会还原它。
- 开机自启固定后台启动；需要在开机时看到窗口就手动双击 exe。
- 未勾选开机自启时，托盘按钮置灰，因为工具不介入时托盘没有意义。
- exe 未做代码签名，Windows SmartScreen 可能提示「未知发布者」；可自行按上面的命令编译。
- 托盘没有右键菜单；正常退出用 `--quit`。

## 实测记录

关键验证记录见 [docs/实测记录.md](docs/实测记录.md)。

## License

[MIT](LICENSE)
