# PromptHannis

Windows 桌面提示词编辑器。支持置顶、透明度调节、实时听写、完整转写、文字润色与提示词历史同步。

**单击托盘图标**打开编辑器，右键可进入设置或退出。最小化后可从托盘恢复，关闭主窗口会退出应用。

## 开机自启

在「设置 → 常规」中打开「开机自启」，更改立即生效。默认关闭。开启后，当前用户登录 Windows 时应用会进入托盘，手动运行仍会打开编辑器。自启偏好只保存在本机，移动程序或升级到新文件名后，请在新版本中重新开启。

## 录音与历史

- 在设置中选择麦克风并配置转写服务。自动复制默认使用本次转写原文，可切换为关闭或润色后的文本。
- 在「录音存档」页查看容量和打开文件夹。WAV 与 Opus 共用 **50 MB**（52,428,800 字节）。启动和录音处理完成后，应用按录制时间从早到晚删除超额录音。单条超过上限也会被清理，需要长期保留的音频请另行备份。
- 清理只处理应用命名的音频，独立保存的转写文本与历史记录不受影响。仅录音模式不会生成转写文本。
- 「提示词历史」按更新时间展示项目转写及其编辑内容。其他云端收藏不会加入历史。

本机数据位于 `%LOCALAPPDATA%\PromptHannis`。请勿提交录音、转写、密钥或导出的设置。

## 目录导航

| 目录 | 主要内容 |
| --- | --- |
| [Source/Editor](Source/Editor) | 主窗口、托盘、录音控制、转写回填和润色 |
| [Source/Audio](Source/Audio) | 麦克风、实时听写、音频压缩和容量管理 |
| [Source/History](Source/History) | 转写文件、提示词模型和同步队列 |
| [Source/Settings](Source/Settings) | 设置窗口、麦克风预览、服务配置和加密导入导出 |
| [Assets](Assets) | 应用图标 |
| [tools](tools) | 构建、发布和独立回归测试 |

应用入口在 [App.xaml.cs](App.xaml.cs)。窗口布局与对应的 C# 文件放在同一目录。

## 开发与验证

使用 Windows x64、.NET 10 SDK 和 PowerShell。以下命令从仓库根目录执行。

```powershell
dotnet build PromptHannis.csproj -c Release -p:Platform=x64 -r win-x64
.\tools\test-startup.ps1
.\tools\test-storage.ps1
.\tools\test-sync.ps1
.\tools\test-config.ps1
```

四个测试脚本使用临时目录、临时注册表项和模拟数据。确认没有录音正在进行后，可运行 `.\tools\restart.ps1` 重新构建并启动本工作区的 Release 版本。
