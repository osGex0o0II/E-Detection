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

## 检测引擎性能基准

在仓库根目录使用 Release 构建执行。测试会生成临时 CSV，完成后自动清理。执行期间保持电源模式和后台负载一致。

```text
dotnet build desktop/EDetection.SmokeTests -c Release
dotnet desktop/EDetection.SmokeTests/bin/Release/net11.0/EDetection.SmokeTests.dll --benchmark-suite
```

使用已有样本时，将最后一个参数改为 `--benchmark "样本目录"`。每组预热 3 次、计时 15 次，包含文件发现、读取、检测和汇总，关闭 Excel 写入。计时结束后核对文件顺序、状态、异常计数、异常类型、消息、明细和证据备注的 SHA-256。摘要只要有一次不一致，测试就会失败。跨版本对比时也要核对摘要和跳过数。

### 2026-12-18 本机对比

在同一台 Windows x64 电脑上交替执行旧版和优化版各三轮，下表取三轮中位数。基线使用优化前的检测引擎，两个版本使用同一测试程序。样本为合成的变压器日报，每份包含 12 列，每 97 行注入一次低电压，末尾另有一行统计值。

| 文件数 × 每份采样行数 | 原耗时 | 优化后 | 原累计分配 | 优化后 |
| --- | ---: | ---: | ---: | ---: |
| 512 × 96 | 289.42 ms | 244.26 ms | 176.88 MB | 94.25 MB |
| 4 × 14,400 | 276.15 ms | 226.37 ms | 151.05 MB | 76.76 MB |

两组均未跳过文件，各组新旧结果摘要一致。`median_allocated_bytes` 统计每次检测中整个进程累计分配的托管字节数，表中 1 MB 为 1,000,000 字节。另一次 4,096 份短日报的独立进程测试中，峰值工作集约为 86.7 MB 和 86.0 MB，差异很小。上述数据用于同机回归对照，不能据此估算包含 Excel 导出或高压回路分析的端到端耗时。

### 大文件、高压回路与 Excel

用同一 Release 测试程序分别运行下面的命令。每次运行独立创建临时目录并在结束后清理，预热 3 次，正式测量 7 次。

```text
dotnet desktop/EDetection.SmokeTests/bin/Release/net11.0/EDetection.SmokeTests.dll --benchmark-io large
dotnet desktop/EDetection.SmokeTests/bin/Release/net11.0/EDetection.SmokeTests.dll --benchmark-io feeders
dotnet desktop/EDetection.SmokeTests/bin/Release/net11.0/EDetection.SmokeTests.dll --benchmark-io excel
```

| 场景 | 合成样本 | 核对项 |
| --- | --- | --- |
| large | 24,000 行，每行附带 2,048 个 ASCII 备注字符 | 观察单独进程的峰值工作集。原始文本逐行释放，冻结检测仍保留测量值 |
| feeders | 16 份带 BOM 的 UTF-8 日报，每份 96 个回路、24 个整点 | 第 7 时三组线电压为零且有电流。核对结果摘要和跳过数 |
| excel | 8,192 行低电压记录，开启 Excel 导出 | `write_ms` 从汇总事件计至写入完成，含归档校验。`sheet_sha256` 校验解压后的明细 XML，避开生成时间和 ZIP 元数据 |

无 BOM 宽表头另有回归测试。它让 4,096 字节探测区恰好停在汉字中间，检查设备档案发现和实际检测能否识别全部 96 个回路。

### 2026-12-18 流式读取与导出对比

基线为 `d2ffa39` 的检测引擎。新旧引擎在本机 Windows x64 环境使用同一测试程序，交替执行五轮。每轮独立启动进程，取各轮测量中位数的中位数。峰值工作集包含样本生成、检测和结果校验，按进程峰值取五轮中位数。

| 场景 | 端到端耗时（旧 → 新） | 累计托管分配（旧 → 新） | 峰值工作集（旧 → 新） |
| --- | --- | --- | --- |
| 大文件 | 122.99 → 133.28 ms | 128.23 → 36.30 MB | 273.65 → 95.59 MB |
| 高压日报 | 40.37 → 36.55 ms | 32.95 → 16.93 MB | 76.22 → 75.87 MB |
| 检测并导出 Excel | 393.11 → 370.01 ms | 169.46 → 133.99 MB | 123.04 → 124.05 MB |

大文件中位耗时增加 10.29 ms，各轮最大耗时的中位数从 215.89 ms 降至 155.22 ms。该样本含大量备注，普通窄行文件的内存收益可能更小。Excel 单独写入和校验耗时从 177.08 ms 降至 168.16 ms。各组新旧检测结果摘要相同，明细工作表 XML 摘要相同。

项目限制见 [项目状态](status.md)。
