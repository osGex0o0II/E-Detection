# 维护说明

命令见 [桌面开发指南](../desktop/README.md)，依赖见 [架构](architecture.md)，字段与规则见 [数据模型](data-model.md)。

## 关键位置

| 路径 | 职责 |
| --- | --- |
| [`EDetection.NativeCore`](../desktop/EDetection.NativeCore/) | CSV 解析、检测与 Excel 报告 |
| [`Detection/`](../desktop/EDetection.NativeCore/Detection/) | 行级规则管线、冻结检测 |
| [`EDetection.Desktop.Core`](../desktop/EDetection.Desktop.Core/) | 设置、运行状态、历史和诊断 |
| [`EDetection.Desktop`](../desktop/EDetection.Desktop/) | WinUI 3 视图、通知与窗口集成 |
| [`EDetection.Build`](../desktop/EDetection.Build/) | 构建、发布、安装器与包完整性检查 |
| [`EDetection.UiTests`](../desktop/EDetection.UiTests/) | Windows 桌面交互测试 |
| [`desktop.yml`](../.github/workflows/desktop.yml) | Windows 构建、测试与发布 |

## 维护约束

- `NativeCore` 不引用 WinUI；`Domain`、`Desktop.Core` 保持 UI-free。
- 行级规则统一由 `DetectionRowRulePipeline` 执行，顺序为电压 → 电流 → 有功 → 功率因数 → 温度；冻结检测随后运行。
- 规则或报告格式变更前，核对 [数据模型](data-model.md) 并补测试。
- 用户密钥存于 `%LOCALAPPDATA%\E-Detection\Desktop\secrets.dat`（DPAPI CurrentUser），不写入 `settings.json`；卸载会删除该文件与迁移 marker。
- 报告先写临时文件，校验后移动到目标名；安装与卸载流程需保留路径安全检查。

## 注意事项

- `SettingsView`、`MainViewModel` 与 `NativeDetectionBackendService` 已拆为 partial 文件；静态测试扫描 `*.cs` 文件组。
- xUnit v3 使用 `Microsoft.Testing.Platform`；保留 `global.json` 的测试运行器配置。
- 发布物可能未签名，状态以 Release 说明为准；SHA-256 仅验证文件完整性，不能验证发布者身份。
- 修改发布流程后运行包健康、正式版覆盖升级与 Inno Setup 安装器烟测；UI 烟测需桌面会话。
- 安装器为简体中文单语言，检测到已安装版本时提供修复/卸载维护页；默认卸载保留设置，`/RemoveSettings` 才清理。修改 `.iss` 后同时运行安装器静态检查与烟测。
- 修改设置页后运行 920×580、960×700 与 200% 文本缩放烟测，测试期间保持桌面解锁。

项目限制见 [项目状态](status.md)。
