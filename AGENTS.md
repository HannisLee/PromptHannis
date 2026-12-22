# 项目约定

- 尽量使用中文交流。
- FFmpeg 位于 `D:\Code\ffmpeg\bin`。
- 每次修改完成后，运行相关验证并创建 Git commit。只提交本次任务涉及的改动，保留用户其他未提交的工作。提交说明应清楚描述改动。
- 每次修改完成后，在本机用 `pwsh -File tools/publish-single.ps1 -Version <版本号> -StableName` 发布最新 x64 Release。先关闭旧版 PromptHannis 的开机自启，让旧进程正常退出并等待保存完成，再用 `bin\portable\current\win-x64\PromptHannis.exe` 替换 `D:\Code\PromptHannis.exe`。不要直接改名带版本号的 WinUI 程序。
- 将当前用户的 PromptHannis 登录启动项设为 `"D:\Code\PromptHannis.exe" --startup` 并确认 Windows 已启用它。立即用该命令启动新版，核对进程路径、文件哈希和自启项，确保只运行一个新版实例。保留用户配置，部署失败时恢复原程序和自启状态。
