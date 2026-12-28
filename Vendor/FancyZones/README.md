# PromptHannis 的 FancyZones 组件

原生引擎、布局编辑器和必要的共享代码取自 [Microsoft PowerToys v0.102.3290](https://github.com/microsoft/PowerToys/tree/0bff690ef0b6055145a88efdce42769fb1a3477b/src/modules/fancyzones)，对应提交为 0bff690ef0b6055145a88efdce42769fb1a3477b。保留上游 LICENSE 和 NOTICE.md。简体中文字符串来自本机同版本 zh-CN 编辑器的资源程序集。deps/spdlog 为 [spdlog v1.15.3](https://github.com/gabime/spdlog/tree/v1.15.3) 的头文件，附带 spdlog-LICENSE 和 fmt 的许可。

## 与上游的差异

- 保留 FancyZones.exe 的父进程 PID 监视、原版分区逻辑、键鼠钩子、布局 JSON 格式、组策略检查和单实例锁。PromptHannis 提供设置界面和进程管理，不加载 PowerToys Runner、模块接口 DLL 或其他工具。
- SettingsAPI 和 FancyZonesPaths 使用 PromptHannis 本地目录。退出和切换编辑器事件使用独立名称。编辑器从 editor-parameters.json 读取引擎 PID 并在引擎退出时关闭。
- 分区遮罩首次显示时创建 Direct2D 渲染目标，停止绘制约五秒后释放。引擎不启动 PowerToys 的 ETW 收集会话，日志默认记录警告与错误。
- SideButtonGestures 在现有引擎中处理可配置的触发键（鼠标侧键、中键或键盘按键），GestureTrigger 判断按键是否匹配。GestureTarget 根据八方向和真实布局矩形匹配分区，自由拖动调用 Layout::ZonesFromPoint。两种方式都通过 WorkArea::Snap 维护窗口分配和历史。tools/test-gesture-target.cpp 可用任意 C++17 编译器独立测试。
- 去掉未使用的 RunNonElevatedEx 与 RunNonElevatedFailsafe，资源字符串改用 Win32 接口读取，编译引擎不再需要 Visual Studio 的 ATL 组件。
- 编辑器使用 WPF、ModernWpfUI、ControlzEx 和 System.IO.Abstractions。复用上游主题组件，用本地日志和父进程监视替代对整套 PowerToys 运行时的依赖。上游已隐藏的返回设置按钮仍保持隐藏。
- 原生项目保留上游目录结构。Workspaces 仅提供窗口属性头文件，interface 仅提供编译所需声明。构建脚本只编译 FancyZones 及其引用的静态库和布局编辑器。

## 更新与验证

从仓库根目录执行 tools/build-zones.ps1 -Platform x64，或直接构建主项目。脚本按架构在 bin 下暂存两个程序，主项目在 FancyZones 子目录中分发它们。首次构建会从 NuGet 获取指定版本的 C++/WinRT 与 WIL 并核对 SHA-256。编辑器独立发布为自包含程序，仅在调用时启动。

同步上游时检查 Settings.cpp、Settings.h、shared_constants.h、FancyZonesPaths.cs、SettingsAPI 和编辑器启动参数。用 tools/test-zones.ps1 对照配置键并测试导入、备份及错误恢复。手动回归应包含多显示器缩放、Shift 拖动、三个窗口在同一区域的前后切换、编辑器保存布局、快速切换布局、提示词录音点击粘贴、模块开关以及主进程退出。
