# PromptHannis

Windows 桌面提示词编辑器。支持置顶、透明度调节、实时听写、完整转写、文字润色与提示词历史同步。

**单击托盘图标**打开编辑器，右键可进入设置或退出。最小化后可从托盘恢复，关闭主窗口会退出应用。

## 开机自启

在「设置 → 常规」中打开「开机自启」，更改立即生效。默认关闭。开启后，当前用户登录 Windows 时应用会进入托盘，手动运行仍会打开编辑器。自启偏好只保存在本机，移动程序或升级到新文件名后，请在新版本中重新开启。

## FancyZones 窗口分区

在「设置 → FancyZones」中可以先从 PowerToys 导入布局、快捷键和应用分区历史，再打开「启用 FancyZones」。默认关闭。引擎与微软原版共用单实例锁，请先关闭原有的 FancyZones。无需安装或启动 PowerToys。关闭设置页后仍可使用分区，关闭模块或退出 PromptHannis 会停止引擎。

- 单击「启动布局编辑器」创建网格或画布布局。默认按住 Shift 拖动窗口进入分区。
- **按住鼠标后退键划动**，预览并松手，将焦点窗口送入该窗口所在屏幕的实际分区。八个方向对应工作区四角和四边中点，优先选择离目标点最近的分区。若左侧是一个完整分区，左上、左、左下都进入它。竖屏使用上下布局时，向上或向下分别进入上区或下区。
- **按住鼠标前进键拖动**，可从窗口内部任意位置抓取窗口并跨屏拖动。松手时按指针位置吸附，落在分区外则保持自由位置。按 Esc 取消。轻点侧键保留前进、后退操作。两种模式默认开启，可在「鼠标侧键与分区」中单独关闭、互换按键或调整触发距离（默认 32 像素）。鼠标驱动需将侧键设为标准 XButton1 / XButton2。
- 同一区域内的窗口可用 Win + PgDn 和 Win + PgUp 前后切换，导入后以页面显示的组合键为准。快捷键框接受 `Alt + W` 这样的文本，移开焦点后保存。
- 配置位于 `%LOCALAPPDATA%\PromptHannis\FancyZones`，启用状态记录在上级目录的 `zones.enabled`。重新导入会将现有目录备份为 `zones-import-*.backup`，不回写微软的配置。这些数据独立于常规页的 TOML 导入导出。
- 需要管理以管理员身份运行的窗口时，Windows 的权限隔离可能限制普通权限进程对它们的操作。

## 点击自动粘贴

「设置 → 常规」第一项是「自动粘贴」，可单独开启或关闭。点击「保存设置」生效。自动复制模式在下方「语音转写」中选择。默认在首次自动复制后的 15 秒内，单击其他应用的可编辑输入框可粘贴一次。有效时间可设为 1 到 120 秒。完整转写更新剪贴板时不会重新开始计时。按 Esc、手动按 Ctrl+V、更换剪贴板内容或开始新录音会取消等待。无法识别的输入框请手动粘贴。

## 配置文件

「常规」底部可导入和导出 TOML 格式的 `.config` 文件，支持用原密码导入旧版 `.phconfig`。本机设置保存在 `%LOCALAPPDATA%\PromptHannis\PromptHannis.config`，只记录非默认值。全部恢复默认后删除配置文件。旧配置在保存设置或更改窗口偏好时迁移，原文件保留为 `.bak`。

**本机和导出文件均包含明文 API Key**，请勿分享或提交。导入时缺失的设置恢复默认，麦克风与开机自启保留本机选择。正文、历史和录音独立保存。

## 录音与历史

- 在设置中选择麦克风并配置转写服务。自动复制默认使用本次转写原文，可切换为关闭或润色后的文本。
- 在「常规 → 录音存档」查看容量和打开文件夹。WAV 与 Opus 共用 **50 MB**（52,428,800 字节）。启动和录音处理完成后，应用按录制时间从早到晚删除超额录音。单条超过上限也会被清理，需要长期保留的音频请另行备份。
- 清理只处理应用命名的音频，独立保存的转写文本与历史记录不受影响。仅录音模式不会生成转写文本。
- 「提示词历史」按更新时间展示项目转写及其编辑内容。其他云端收藏不会加入历史。

本机数据位于 `%LOCALAPPDATA%\PromptHannis`。请勿提交录音、转写、密钥或导出的设置。

## 目录导航

| 目录 | 主要内容 |
| --- | --- |
| [Source/Editor](Source/Editor) | 主窗口、托盘、录音控制、转写回填和润色 |
| [Source/Audio](Source/Audio) | 麦克风、实时听写、音频压缩和容量管理 |
| [Source/History](Source/History) | 转写文件、提示词模型和同步队列 |
| [Source/Settings](Source/Settings) | 设置窗口、麦克风预览、服务配置和 TOML 导入导出 |
| [Assets](Assets) | 应用图标 |
| [tools](tools) | 构建、发布和独立回归测试 |
| [Vendor/FancyZones](Vendor/FancyZones) | 微软 FancyZones 原生引擎、WPF 编辑器、公共依赖及许可 |

应用入口在 [App.xaml.cs](App.xaml.cs)。窗口布局与对应的 C# 文件放在同一目录。

## 开发与验证

使用 Windows x64、.NET 10 SDK、PowerShell、Visual Studio 2022 或 2026 的 C++ 桌面工作负载和 Windows SDK 10.0.26100。首次构建会下载 NuGet 依赖并编译原生引擎和独立编辑器，后续构建复用输出。以下命令从仓库根目录执行。

```powershell
dotnet build PromptHannis.csproj -c Release -p:Platform=x64 -r win-x64
.\tools\test-startup.ps1
.\tools\test-storage.ps1
.\tools\test-sync.ps1
.\tools\test-config.ps1
.\tools\test-zones.ps1
g++ -std=c++17 tools/test-gesture-target.cpp -o "$env:TEMP\test-gesture-target.exe"
& "$env:TEMP\test-gesture-target.exe"
```

测试脚本使用临时目录、临时注册表项和模拟数据。确认没有录音正在进行后，可运行 `.\tools\restart.ps1` 重新构建并启动本工作区的 Release 版本。

## 录音诊断

右键托盘图标，选择「打开录音日志目录」。当前日志为 `%LOCALAPPDATA%\PromptHannis\Logs\voice.log`，达到 2 MiB 后轮换，保留最近 4 份归档（.1 最新）。同一次录音共用一串 12 位编号，时间后的 +ms 表示从开始操作起经过的毫秒数。

排查时先看 audio 的 voicedFrames（每两秒内超过语音阈值的帧数），再看 preview 的耗时和返回字数、commit 的排队时间和 display 的显示字数。分句或停止时取消未完成的预览属于正常行为。full 表示停止后的完整转写。日志只保存在本机，不写入音频、转写正文、服务地址或密钥。
