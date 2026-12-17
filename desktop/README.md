# 桌面开发指南

C# / .NET 11 / WinUI 3 桌面应用。检测核心 `EDetection.NativeCore` 不依赖 WinUI。

## 环境

- Windows 10（1809 及以上）或 Windows 11（x64）
- .NET SDK `11.0.100`
- Inno Setup 7.1.1（构建安装器必需；脚本使用 Inno 7 的 dynamic/windows11 向导样式）

Windows App SDK 由 NuGet 还原。发布使用 `WindowsPackageType=None` 与 `WindowsAppSDKSelfContained=true`。

## 运行

从仓库根目录执行：

```powershell
dotnet restore .\desktop\EDetection.Desktop.slnx
dotnet build .\desktop\EDetection.Desktop.slnx -c Debug --no-restore
dotnet run --project .\desktop\EDetection.Desktop\EDetection.Desktop.csproj -c Debug
```

首次启动在 `%LOCALAPPDATA%\E-Detection\Desktop` 创建 `settings.json` 与 `detection-config.json`；默认值取自 [`config.json`](config.json)。

## 测试

```powershell
dotnet format .\desktop\EDetection.Desktop.slnx --verify-no-changes --no-restore
dotnet test .\desktop\EDetection.Tests\EDetection.Tests.csproj -c Debug --no-build
dotnet desktop/EDetection.SmokeTests/bin/Debug/net11.0/EDetection.SmokeTests.dll --verify
dotnet desktop/EDetection.UiTests/bin/Debug/net11.0-windows/EDetection.UiTests.dll settings ./artifacts/desktop/local-win-x64/publish/E-Detection.exe ./artifacts/desktop/settings 920 580
# 从仓库根目录执行。请先构建 Debug 解决方案和发布目录。
dotnet desktop/EDetection.UiTests/bin/Debug/net11.0-windows/EDetection.UiTests.dll tray ./artifacts/desktop/local-win-x64/publish
dotnet desktop/EDetection.UiTests/bin/Debug/net11.0-windows/EDetection.UiTests.dll report ./artifacts/desktop/local-win-x64/publish/E-Detection.exe ./artifacts/desktop/native-run-report-smoke 960 700
# 需要交互式桌面。此项临时将 Windows 文字大小设为 200%，结束后恢复原值，执行时请勿强制中断。
dotnet desktop/EDetection.UiTests/bin/Debug/net11.0-windows/EDetection.UiTests.dll settings-200 ./artifacts/desktop/local-win-x64/publish/E-Detection.exe ./artifacts/desktop/settings-textscale-smoke 920 580
```

检查见 [Windows CI 工作流](../.github/workflows/desktop.yml)；UI 检查需 Windows 桌面会话，先执行下方 publish 命令，或使用本地 `desktop\EDetection.Desktop\bin\Debug\net11.0-windows10.0.26100.0\win-x64`  中的程序。

## 界面约定

- 默认窗口 1120×720 DIP（14:9），最小 920×580 DIP（约 1.59:1，接近默认比例）；旧 700 DIP 最小高度在 1920×1080 @200% 下高于工作区，现改为按工作区高度创建。窗口按物理位置、DIP 尺寸与保存时显示器 DPI 持久化（`WindowPlacementVersion=2`），恢复时按保存的物理点找目标显示器并用其 DPI 换算，多显示器/混合 DPI 不再乘除启动 DPI；旧物理像素与 DIP 文件只读迁移。窗口高度低于 620 DIP（扣除标题栏后低于 560 DIP）时进入紧凑高度：状态带收为单行；宽度同时低于 900 DIP 时，工作台上下两区按 0.45/0.55 分配并各自滚动，设置页收紧间距且页头保留标题与诗词。
- 设置页用 `ContentControl` 在缓存面板之间切换，section 保持同一实例；切换动效是平台 `EntranceThemeTransition`（10 DIP 垂直入场、不 stagger），系统“减少动画”时立即切换。设置内容与表单使用 `MaxWidth` + `Stretch`；页面级反馈位于页头第二行，不压缩布局。页面切换只对标题栏以下的页面主体做 10 DIP 垂直入场/6 DIP 退出与 250/167 ms 交叉淡化，共享标题与诗词不位移；工作台标签同样使用 8 DIP 轻量入场。
- 顶部诗词静默预取：没有刷新按钮，也不显示“已刷新”。运行中保持显示、不再隐藏后突兀恢复；切换设置页或返回工作台会从缓存轮换下一首并后台补足（缓存上限 10 条、预取目标 5 条，离线从 10 首内置诗词随机切换），托盘/最小化隐藏时也推进队列；15 分钟节流，403/429/5xx 退避 5/15/60 分钟。体裁选择默认随机，内置 13 个体裁；旧 `/api/poems/random` 仅 404 时回退 `/api/v1/poems/random`。
- 检测设置自动保存：450 ms 防抖（连续输入最多 2 s），失焦/Enter/开始/关闭/托盘/会话结束/返回工作台/导出/切页前 flush；窗口与托盘边界会先提交 NumberBox 已输入但未失焦的文本。普通 TextBox/PasswordBox（输入/报告目录、诗词来源、报告文件名模板、推送渠道）同样在关闭、隐藏到托盘、开始检测、导入/导出、打开/离开设置页与切换设置类别前提交，焦点仍停在输入框时也不会丢最后一段文本。校验失败不写文件并在设置页显示具体错误，导入立即应用，导出前先保存。
- 设置文案与 `AutomationProperties.Name` 保持同一用户语言（如“检测设置”“窗口背景”）；长路径在界面只显示文件名，完整值放在提示、错误信息与诊断中。

## 发布

```powershell
dotnet run --project desktop/EDetection.Build --no-build -- publish
dotnet run --project desktop/EDetection.Build --no-build -- health
dotnet run --project desktop/EDetection.Build --no-build -- fixture
dotnet run --project desktop/EDetection.Build --no-build -- setup
```

本地构建前请设置 `ISCC`。工具要求输出目录为空，请先移走上次构建结果。CI 使用 `artifacts/desktop/win-x64/`。本地产物位于 `artifacts/desktop/local-win-x64/`：`publish/` 与 `installer/E-Detection-Setup.exe`。

安装器按用户安装，默认路径 `%LOCALAPPDATA%\Programs\EDetection`。向导为简体中文，使用现代动态 Windows 11 样式，并提供中文软件特色页；检测到已安装版本时显示维护页，可修复/重新安装或卸载。卸载默认保留 `%LOCALAPPDATA%\E-Detection\Desktop` 中的设置与报告，运行 `unins000.exe /RemoveSettings` 才会删除。

签名状态以 Release 为准；未签名安装包可能触发“未知发布者”或 SmartScreen。SHA-256 仅验证文件完整性，不能验证发布者身份。

## 常见问题

| 问题 | 处理 |
| --- | --- |
| 找不到 `ISCC.exe` | 设置环境变量 `ISCC` 为 Inno Setup 7 编译器的完整路径 |
| `dotnet test` 失败 | 保留 `global.json` 的 `Microsoft.Testing.Platform` 配置，先构建 |
| 发布包缺少 WinAppSDK DLL | 同时检查 `WindowsAppSDKSelfContained=true` 与 `WindowsPackageType=None`，重新发布 |
| 安装文件清单不一致 | 重新发布后构建安装器，不要手工修改 `install-files.txt` |

技术参考：[架构](../docs/architecture.md) · [数据模型](../docs/data-model.md) · [维护说明](../docs/maintenance.md)。


## 验收与维护

- `EDetection.Build installer-test` 仅在 GitHub 托管的临时 Windows 环境执行，检查危险目录拒绝、文件修复、用户数据保留、凭据和启动项清理。升级验证工作流使用 main 构建编号和当前正式版安装包。
- 使用上方 UI 命令替换场景名即可执行 `visual`、`instance`、`session`、`preflight`、`close`、`edits`。每次使用独立设置目录。`layout-200` 和 `settings-200` 会临时改变系统文字缩放，`contrast` 和 `motion` 限托管环境运行。
- 发布后通过 `dotnet run --project desktop/EDetection.Build -- manifest <tag> <sha256>` 核对 GitHub 最新不可变版本并更新 `updates/latest.json`。需要已认证的 GitHub CLI。核对差异后将清单提交到 main。
