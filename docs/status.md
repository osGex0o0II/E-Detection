# 项目状态

## 当前版本

| 项目 | 信息 |
| --- | --- |
| 当前版本 | `2.0.4`（源码，待发布） |
| 最新发布 | [v2.0.3](https://github.com/osGex0o0II/E-Detection/releases/tag/v2.0.3) |
| 桌面端 | C#、.NET 11、WinUI 3 |
| 检测后端 | 进程内 `EDetection.NativeCore` |
| 发布产物 | Windows x64 安装器与便携 ZIP |
| 许可证 | [MIT](../LICENSE) |
| 代码签名 | 以对应 Release 说明为准 |

## 验证

[Windows CI 工作流](../.github/workflows/desktop.yml) 覆盖构建、测试、包健康与安装器检查；历史 Actions 日志已清理。

交互式 UI 检查需桌面会话，默认 CI 不执行。

## 已知限制

- ARM64 尚无完整安装器与发布验证流程。
- 未签名发布物可能触发安全提示；SHA-256 仅验证文件完整性，不能验证发布者身份。
- 新版界面截图需在 Windows 环境重新采集验证。
