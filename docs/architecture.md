# E-Detection 原生桌面架构

本文描述桌面端的模块职责与运行流程。历史实现见 [后端迁移记录](history/native-backend-migration.md)。

## 概览

E-Detection 是 Windows 桌面工作台，输入 SCADA/电力监控 CSV 日报，输出电气异常 Excel 报告。UI 使用 WinUI 3 + Windows App SDK 2.7.0，自包含发布，不依赖预装 Windows App Runtime；`native` 是唯一运行后端，不存在 Python 运行时、wheelhouse 或双后端分支。

`EDetection.Domain` 包含运行结果、终态、设备档案、测量质量策略和同表回路比较规则，业务模型主要位于 `EDetection.NativeCore` 与 `EDetection.Desktop.Core`。

## 分层与依赖

依赖方向应为“领域 → 检测核心 → 基础设施/应用服务 → 桌面壳”；实际 `csproj` 中 `Infrastructure` 与 `Desktop.Core` 并列引用 `Domain` 和 `NativeCore`，彼此不引用。

```text
Desktop
├── Desktop.Core ──► Domain
│                └─► NativeCore
├── Infrastructure ──► Domain
│                  └─► NativeCore
└── NativeCore ──► Domain
    ├── Services/       （CSV、编排、汇总、报告）
    └── Detection/      （纯行级规则管线）
```

| 项目 | 目标框架 | 直接项目引用 | 关键约束 |
| --- | --- | --- | --- |
| `EDetection.Domain` | `net11.0` | — | 运行终态、设备档案、测量质量与高压比较规则；不得引用 WinUI / Windows App SDK。 |
| `EDetection.NativeCore` | `net11.0` | `Domain` | 纯检测核心；不得引用 WinUI、Windows App SDK 或 `Desktop.Core`；`Detection/` 规则管线不依赖后端服务或文件 IO。 |
| `EDetection.Infrastructure` | `net11.0` | `Domain`、`NativeCore` | 只做 DI 适配，不承载规则。 |
| `EDetection.Desktop.Core` | `net11.0` | `Domain`、`NativeCore` | WinUI-free；不得引用 `Infrastructure`。 |
| `EDetection.Desktop` | `net11.0-windows10.0.26100.0` | `Desktop.Core`、`Infrastructure`、`NativeCore` | 唯一 WinUI 壳；不承载规则。 |
| `EDetection.Tests` | `net11.0` | `Desktop.Core`、`Domain`、`Infrastructure` | xUnit v3，组合根与架构测试。 |
| `EDetection.SmokeTests` | `net11.0` | `Desktop.Core`、`NativeCore` | 无界面控制台冒烟；启动时断言未加载 UI 运行时。 |

`WindowPlacementController` 管理窗口位置、DPI 和最小尺寸。`ReportDetailViewModel` 负责明细分组、排序和筛选项同步，按类型名称保留选择，类型消失时回到全部类型。

依赖方向只允许向下。新增引用前，确认不破坏 `Domain` / `Desktop.Core` 的 WinUI-free 约束与 `NativeCore` 的独立运行能力。

### 命名与模块边界

`EDetection.Domain`、`EDetection.Infrastructure` 与 `Desktop.Core` 的名称是刻意保留的架构接缝，不是待清理的历史包袱：

- `EDetection.Domain` 固定领域类型的归属；用于阻止核心逻辑向 WinUI 或宿主层反向渗透。
- `EDetection.Infrastructure` 隔离 DI 与宿主适配，使 `NativeCore` 不依赖桌面运行时；替换后端或接入新宿主时只改这一层。
- `Desktop.Core` 承载可无界面测试的应用服务，明确 WinUI 壳之外的可测试边界。

调整上述边界需同步更新架构门禁与测试；普通重构不应重命名项目或命名空间。

## 项目职责

### `EDetection.NativeCore`

| 文件 | 职责 |
| --- | --- |
| `NativeDetectionBackendService.cs`、`DetectionRun.cs` | 服务入口、运行校验、汇总、报告写入及历史提交。 |
| `DetectionSettingsReader.cs` | 配置读取与校验，直接生成共享的规则配置。 |
| `TelemetryCsv.cs` | 按逻辑记录流式解码，支持跨行引号。4,096 字节探测边界允许未读完的 UTF-8 字符。解码失败后从文件开头重新分析，成功后才提交证据。 |
| `MeasurementColumns.cs` | 变压器列名、单位和测量字段识别。 |
| `FeederReportReader.cs` | 高压八列回路识别、设备档案匹配、单位归一化和同表同等级比较。每份日报共用时间列，最多保留 24 个不重复整点，遇到重复整点或列数错误时整表退出阈值判断。 |
| `FeederRules.cs` | 按回路独立检查线电压、相电流、三相偏差和零电压带电流等异常。 |
| DailyPowerHistory.cs | 领域层按设备及日期保存本次运行的整点功率方向，按自然日窗口计算历史中位数和重合时段。 |
| ProfileChange.cs、DeviceProfileStore.cs | 桌面服务按指定字段修改选中档案，统一校验后单次替换文件。 |
| `HourlySeries.cs` | 高低压共用的整点解析、重复时点检查与全天覆盖判断。 |
| `TransformerFileAnalyzer.cs` | 逐行解析变压器日报，保留冻结检测和证据汇总所需的测量值，判定离线与传感器状态。 |
| `DetectionBatch.cs` | 按文件调度变压器与高压分析，收集结果，发出文件级进度事件。 |
| `MeasurementReader.cs` | 每个文件复用测量缓冲区，每行先清空再解析。同步规则执行后保存独立快照，冻结检测和报告共用该快照。 |
| `Detection/DetectionRowContext.cs` | 行上下文与规则接口定义。 |
| `Detection/DetectionRuleOptions.cs` | 检测、报告与历史策略共用的阈值与开关。 |
| `Detection/DetectionRowRulePipeline.cs` | 固定顺序规则管线及电压、电流、有功功率、功率因数、温度规则实现。 |
| `Detection/FreezeRowDetector.cs` | 行序列冻结/恒定检测、待机行抑制与 `FreezeDetectionRow`。 |
| `Detection/DetectionMath.cs` | 相别映射、中位数、电流活跃判断等辅助。 |
| `IssueClassification.cs`、`IssueSummary.cs` | 分类、排序及异常摘要。 |
| `IssueValues.cs`、`VoltageIssueFormatter.cs` | 解释测量值和电压异常。 |
| `ParityTraceBuilder.cs` | 按行生成诊断摘要，保留标签顺序与空行边界。 |
| `RowDetailComposer.cs`、`DetailPreviewFactory.cs` | 生成精简或详细明细，附加等级、建议和判定依据。 |
| `DetectionSource.cs` | 设备位置与日期提取。 |
| `DetectionReportRows.cs` | 将内部配置和传感器状态转换为报告行。 |
| `ReportComposer.Statistics.cs` | 按设备身份分组，汇总问题类型和首末时间。工作台与报告共用本次统计结果。 |
| `ReportComposer.cs`、`ReportDocument.cs` | 用完整明细生成六张基础表和可选的高压回路趋势表。受影响字段与严重等级使用业务标记，Excel 写入器负责映射到样式。 |
| `ExcelReportWriter.cs` | 按表计算列宽，将工作表 XML 分块写入 ZIP，逐项校验后原子发布。 |
| `DetectionModels.cs` | 内部配置、列组、位置、行/文件分析与传感器状态记录（含跳过行）。 |

公开类型包括 `DetectionRequest`、`DetectionBackendEvent`、`IDetectionBackendService`、`DetectionExecutionService`、`NativeDetectionBackendService`、`DetectionBackendServiceFactory`、`NativeParityTrace`、`ReportDetailPreview`、`ReportDeviceSummary`、`ReportIssueType`、`ReportSensorOverview`、`DetectionRowContext`、`DetectionRuleOptions`、`IDetectionRowRule`、`DetectionRowRulePipeline`、`FreezeDetectionRow`、`FreezeRowDetector` 与 `SemanticVersionComparer`。列组、行与文件分析、传感器状态等辅助类型保持 `internal`；规则可脱离后端服务独立测试。

### 检测规则管线

行级规则位于 `EDetection.NativeCore/Detection/`，是纯 `net11.0` 子命名空间，不引用批次调度器、WinUI 或文件 IO。`TransformerFileAnalyzer` 负责解析与单文件编排，规则只消费行上下文：

```text
TransformerFileAnalyzer.cs
  ├─ BuildRowVoltageValues / BuildRowNumericValues
  │     └─ 重复测点跳过文件，每个测量单元格只解析一次，按测量类型判断有效性
  ├─ new DetectionRowContext(电压、电流、有功、功率因数、温度, 电压列数)
  ├─ DetectionRowRulePipeline.Default.Evaluate(context, ToRuleOptions(config))
  │     ├─ VoltageAnomalyRule
  │     ├─ CurrentAnomalyRule
  │     ├─ ActivePowerAnomalyRule
  │     ├─ PowerFactorAnomalyRule
  │     └─ TemperatureAnomalyRule
  └─ FreezeRowDetector.Detect(FreezeDetectionRow[], options, cancellationToken)
        └─ rowTypes → NativeRowAnalysis → ReportDetailPreview / 汇总 / 工作簿
```

规则顺序是检测契约的一部分，固定为 **电压 → 电流 → 有功功率 → 功率因数 → 温度**。冻结/恒定检测随后按整列序列执行，并向对应行追加 `数据冻结` / `数据恒定`；`FREEZE_CONSTANT_SCOPE` 只选择恒定检测的测点范围（0 关闭、1 仅线电压 `Uab/Ubc/Uca`、2 仅无功/功率因数、3 全部，默认 1）。线电压恒定要求三列齐全、整窗无缺失、电流活跃且非待机；非电压核心列同时平坦时 `数据冻结` 优先，同一行不会出现双标签。`IssueRuleOrder` 只调整明细与摘要的展示顺序，不改变管线输出。

| 契约 | 职责 |
| --- | --- |
| `DetectionRowContext` | 每行的电压、电流、有功功率、功率因数、温度字典；键为归一化列名，仅含本行可用测点。`VoltageColumnCount` 是文件发现的电压列组总数（含空单元格），用于区分“全零行”与“缺相行”。 |
| `DetectionRuleOptions` | 17 个阈值与开关，加载配置后由各检测阶段直接使用。 |
| `IDetectionRowRule` | `Evaluate(context, options, ICollection<string> issueTypes)`；规则只追加异常类型字符串。 |
| `DetectionRowRulePipeline` | `public sealed`，`Default` 为单例；构造器可注入自定义规则，供测试替换。 |
| `FreezeDetectionRow` / `FreezeRowDetector` | 只依赖核心字典（`Uab/Ubc/Uca/Ia/Ib/Ic/有功功率`）与辅助字典（`无功功率/功率因数`）；`Detect` 返回与输入等长的逐行类型列表，`ConstantScopeColumns` / `ConstantScopeMeasurementText` 暴露 `FREEZE_CONSTANT_SCOPE` 对应测点供报告层复用。 |
| `DetectionMath` | `internal` 辅助：相别到列名/列名到相别、`Median`、`IsCurrentActive`、可选值读取。 |

稳定性与取消：

- 相别文本集中在 `DetectionMath.VoltagePhaseColumns` / `PhaseForCurrentColumn`；数值格式使用 `InvariantCulture`（`F1`/`F3`），不受区域设置影响。
- 关闭 `detail_output` 时，电流过大与温度异常按超限相数重复通用标签（如两个“电流过大”），保留行级重数；结构化明细只汇总一次。
- 行级规则无 IO，不接收取消令牌；`Analysis.cs` 在逐行循环检查，`FreezeRowDetector` 在辅助列、核心列、滑窗与输出行检查。
- `DetectionRulePipelineTests.cs` 覆盖全零行、PT 接线、相电压不平衡（含逐相详情）、多相电压、电流重数、电流不平衡开关、CT 极性、有功下限、功率因数开关、温度相别与通用标签重数、数据冻结、待机行抑制、数据恒定 scope 0–3、线电压三列齐全、相电压别名排除、缺失样本、全零列与阈值边界；完整 xUnit 套件由 CI 执行。

### `EDetection.Desktop.Core`

WinUI-free 应用服务，供 WinUI 壳与无界面测试引用：

- `SettingsService`：`settings.json` 原子读写、版本迁移、设置目录覆盖。
- `DetectionConfigService`：用户阈值配置的创建、加载、归一化、保存与校验。
- `DesktopDiagnosticsService`：输入目录、配置文件和输出目录的运行前检查。
- `ReportHistoryService`：最近报告增删、筛选、上限裁剪与“最新”标记。
- `RuntimeLogService`、`RunTelemetryService`、`RunEventService`、`RunStateService`：运行日志、遥测、事件映射与状态快照。
- `ReportDetailPreviewService`：异常明细的搜索、等级/类型筛选、排序。
- `DetailRangeComposer`：把同一设备、同一问题族/相别、同一天的连续小时（或同小时多条）合并为 `08:00–13:00` 区间组；不同设备、问题、日期或未知时间不合并，间隔 ≥ 2 小时切组。只生成 `DetailRangeGroup` 供 UI 展示，不修改原始 `ReportDetailPreview`。
- `LocationDisplayFormatter`：工作台与后续 Excel 共用的相对位置文本；输入目录叶名 + 最多两级相对子目录 + 设备 rawId，顶层显示“（顶层）”，不输出盘符、UNC、`..` 或原生 `根目录` 占位。
- `ReportSummaryComposer`：生成可复制的检测汇报文本。
- `BarkNotificationService`、`NtfyNotificationService`、`PushChannelDispatcher`、`PushChannelCredentialMaintenance`、`PoetryStatusService`、`PoetryRefreshPolicy`、`PoetryGenreCatalog`、`PoetryPanelRestorePolicy`、`PoetryVisibleUpdateTracker`：可选网络能力与诗词状态策略。
- `UpdateCheckService`、`UpdateCacheStore`、`UpdateSourceCatalog`、`UpdateSourceSelector`、`UpdateDownloadService`、`UpdateTrustPolicy`：官方 Release 元数据、24 小时 ETag 缓存、镜像健康排序、SHA-256 下载校验与发布者信任边界；镜像只做下载加速。
- `StartupService`、`StartupDiagnostics`：登录启动与启动诊断。

### `EDetection.Desktop`

WinUI 3 壳只负责界面与系统集成：

- `App.xaml.cs`：单实例注册、Host 构建、启动参数与窗口创建。
- `MainWindow.xaml.cs`：窗口放置、最小尺寸（920×580 DIP）与 DPI 换算、标题栏、托盘、任务栏图标、桌面通知与会话结束。
- `Views/AppShellView.xaml`：标题栏、单行状态带（完成符号 + 检测时间/历史快照时间、当前运行徽标、居中的诗词列；历史快照不显示“历史报告”徽标）、工作台/设置页切换与紧凑高度布局。
- `Views/RunSetupView.xaml`：输入、输出、运行开关、就绪提示与诊断入口；报告历史已移到工作台标签。
- `Views/DetectionWorkbenchView.xaml`：指标卡、风险设备、异常类型、异常明细、运行记录与报告历史；运行中/完成后的“运行详情/运行性能”卡使用固定 2×2 遥测网格（进度、速度、已用、百分比+进度条）。
- `Views/SettingsView.xaml` 及其 partial 文件：设置分区、搜索、导航与动作；分类导航使用原生 `NavigationView`（`PaneDisplayMode="Left"`、`OpenPaneLength=216`，始终展开），搜索框固定在 pane header；主菜单顺序为常规、检测、通知、报告与数据，“关于”固定在 `FooterMenuItems` 左下角。返回按钮位于标题栏原设置齿轮槽位（46×32，与齿轮互斥），设置页头只有标题与右侧诗词块；检测设置采用 450 ms 防抖（最大 2 s）自动保存，页级反馈 InfoBar 覆盖在内容顶部，不占布局行；设置行统一使用 `SettingsCard`；分类内容由 `ContentControl` 在 5 个缓存面板之间切换。
- `Views/Settings/DetectionRulesSettingsSection.xaml`：独立检测规则设置分区；可由设置页搜索与分类导航定位。
- 设置卡片与展开区使用 `CommunityToolkit.WinUI.Controls.SettingsControls`（`SettingsCard` / `SettingsExpander`）；`UpdateResponsiveLayout` 负责内容宽度、阈值网格换行（按 `contentWidth / TextScaleFactor` 的未缩放有效宽度判断 640 DIP），并在首次进入“关于”时触发懒加载、占位骨架与系统/硬件双列到单列切换。页头诗词与设置页头共用同一有效宽度阈值（900 DIP 显示、880 DIP 隐藏，20 DIP 回差）、运行中保留诗词与进入/返回页面时主动轮换预取的规则。
- `Models/DetectionConfigSettingsComparer`：逐项比较 17 个检测参数（double 使用 `==`，NaN 与 NaN 视为相等，-0 与 0 视为相等），用于检测设置的脏状态判断，避免 JSON 序列化归一化造成误报。
- `ViewModels/MainViewModel*.cs`：命令、属性、设置持久化、报告文本、运行事件编排。
- `Composition/AppHost.cs`：WinUI 壳的 DI 组合根。
- `Services/SecureCredentialService.cs`：应用内 DPAPI 密钥文件封装；`Core/Services/FileSecretVault.cs` 负责原子读写、大小限制与损坏隔离；`Core/Services/DesktopPackageHealth.cs` 继续为安装器/包健康检查区分开发输出与发布包。

### 窗口与响应式布局

- 默认窗口 1120×720 DIP（14:9），最小 920×580 DIP（约 1.59:1，接近默认窗口比例，避免最小窗口显得过宽扁）（`WindowPlacementPolicy` / `MainViewModel.DefaultWindow*` / `MinWindow*`）。`WindowPlacementVersion=2` 保存 `AppWindow.Position` 的物理像素、DIP 尺寸与保存时显示器 DPI（`WindowPlacementDpi`）；恢复时用保存的物理点通过 `DisplayArea.GetFromPoint` 找到目标显示器，按目标显示器 DPI 把 DIP 尺寸换算成物理像素（`GetDpiForMonitor` 估计，移动后以 `GetDpiForWindow` 复核），再 clamp 到其工作区，找不到或完全越界才回主屏居中。版本 0（旧物理像素，自定义尺寸保持物理含义）和 1（旧 DIP，位置按启动 DPI 兼容换算）只读兼容，恢复后立即写回版本 2；旧的 1240×760 默认尺寸迁移到 1120×720 并居中。工作区上限仍为 92%，`MaxRestoredDimension` 与 `MaxWorkAreaRatio` 不变。
- `AppShellView.IsCompactHeight` 在高度低于 620 DIP，或扣除标题栏后内容高度低于 560 DIP 时进入紧凑高度：状态带固定为单行并收紧内边距，诗词与来源行仍完整保留；未缩放有效宽度低于 880 DIP 时收起诗词/配重列（900 DIP 恢复，带回差）。`SettingsView.SetCompactHeight` 同步收紧页头、导航与卡片；两页页头使用同一最小高度、内边距和居中 420 DIP 诗词块，检测动作不再占用固定页头。
- 设置内容栈的宽度取 `Math.Min(SettingsScroll.ViewportWidth, 900)` 并保持 `MinWidth=0`、`HorizontalAlignment=Stretch`，内部表单使用 `MaxWidth=520/420`；窄窗口只换行或收缩，不裁切页头动作，也不产生横向滚动。断点使用扣除内容栈左右 Padding 后的未缩放有效宽度。紧凑布局的滚动复位在首次布局后排队一次，并在 250 ms 后再校正一次，避免二次测量把内容滚出视口。桌面通知卡监听自身 `SizeChanged` 并重算内容对齐；进入堆叠后清除内容宽度，避免保留旧的横向尺寸。
- 200% 文本缩放按未缩放 DIP 判断换行：`InlineStatusRow` 使用 `MinHeight` 和 `WrapWholeWords`，长按钮内容改为带 `*` 文本列的 `Grid` 并换行；工作台明细筛选栏在宽版固定 320 DIP 搜索框、等级/类型与“清除筛选”同排，尾部 filler 吸收剩余空白；有效宽度低于 720 DIP 或 200% 文本时搜索独占第一行，等级/类型/清除在第二行独立列排布且不重叠；明细卡片模式表头使用三列等宽并跨列填满。明细列表按区间组显示“时间范围 · 次数 · 最严重等级 · 异常值”；未缩放有效宽度低于 720 DIP 时使用分区卡片行，等级、设备、异常与建议列使用 `Auto` + `MinWidth`，异常值列在 `detail_output=false` 时整列折叠并切换为无值模板。纯图标按钮保留 32 DIP 点击区。关于页与设置页在 920×580 下只纵向滚动。
- 检测运行中，阈值编辑器、检测规则开关与导入/导出按钮绑定 `CanEditRunConfiguration` 禁用，自动保存计时器停止；页面顶部运行横幅只提示“检测运行中，阈值与规则暂不可编辑”。
- “导入检测设置”用 `FileOpenPicker` 选择 `.json`，校验后一次性替换当前编辑值并立即写入活动检测设置，不改 `ConfigPath`；活动路径为空时回退默认用户配置。当前有未保存修改时先确认“导入并替换/取消”，取消静默。错误只说明文件或字段问题，不显示路径/文件名。“导出检测设置”先 flush 当前自动保存，再用 `FileSavePicker` 把已保存值写成副本，不改活动路径，运行中禁用。普通界面不再显示“已载入/导入尚未应用/有未保存修改”或手动应用提示。
- 检测设置保存使用 `DetectionSettingsAutoSavePolicy`：首次编辑等待 450 ms，连续输入最多等待 2 s；失焦、Enter、开始检测、关闭窗口、隐藏到托盘、退出、会话结束、返回工作台、导出与切换设置分类前都会 flush。窗口/托盘/会话/页面边界先由 `SettingsView.CommitPendingDetectionEdits` 读取 NumberBox 内部编辑框的可见文本并写回 `Value`，因此未按 Enter 或未失焦的最后输入也不会丢失；`DetectionNumberBoxTextPolicy` 负责安全解析并拒绝空值、非有限值与越界值。普通 TextBox/PasswordBox（输入/报告目录、诗词来源、报告文件名模板、推送渠道）由 `TextEditCommitter` 在同一批边界遍历可见且已加载的绑定编辑器并调用 `UpdateSource()`；跳过 NumberBox 内部编辑器与折叠缓存面板，初始空值/占位符不会被写成默认路径。策略在取消/重置时递增代际，使飞行中的旧保存不能清除更新的编辑；退出时停止并解绑防抖计时器。文件写入沿用 `DetectionConfigService.Save` 的原子替换；校验或跨字段错误不会写文件，页面反馈显示具体字段错误并保留 dirty 状态。保存成功只更新“检测设置已自动保存”状态行，不写运行日志噪音。

### 设置分类与动效

- 设置 section 保持单一持久实例，分属 5 个缓存面板：检测（阈值/规则）、报告（报告/记录/数据与清理）、通用（窗口/外观）、通知、关于。“关于”只保留应用信息、系统与硬件、维护与安全三块；“重置设置”与“清除已保存的密钥”位于“关于 > 维护与安全”，报告历史清空只保留工作台“报告历史”标签入口。
- “关于”数据懒加载：`SystemInfoService` 只在首次显示该分类时读取 Windows 版本/UBR、CPU 名称、`GlobalMemoryStatusEx` 内存与 `RuntimeInformation` 架构；构建信息优先来自发布包的 `release-info.txt`（提交、配置、日期），开发构建回退到程序集元数据与本地 `.git`。任一项失败显示“未知”，首次加载失败后保留 `_hasAppliedData` 但不置 `_isLoaded`，下次进入“关于”会重试。首次加载显示占位骨架，避免文字从“读取中…”跳到实际值。主“应用信息”卡只显示应用版本与安装方式；“技术信息”是右列始终可见的普通区块，只显示提交、构建日期与运行时，不再折叠，也不显示构建配置或应用进程架构。状态与诊断卡（健康 InfoBar、健康网格、连接检测、刷新/复制诊断按钮）已删除，`DesktopHealthViewModel`、`DesktopHealthPolicy`、`DesktopHealthSnapshot`、`DesktopHealthService` 与 `ConnectivityProbeService` 不再存在；工作台失败面板只保留“检查状态”，不再重复复制诊断。页面不读取或显示用户名、设备名、IP、MAC 或序列号；安装路径与完整提交只放在“技术信息”区块。系统信息、处理器、内存与安装方式文本带 `IsTabStop/TabIndex=-1`，设置搜索可把键盘焦点落到这些只读目标或“技术信息”容器上；系统启用“减少动画”时加载圆环不再旋转，只保留静态“正在读取系统信息…”。
- “数据与清理”只保留清空运行记录；重置设置与清除已保存密钥位于“关于 > 维护与安全”，报告历史清空只在工作台“报告历史”标签，每项保留独立确认。独立“应用更新”页已删除：关于页只有一个“检查更新”按钮与 `UpdateCheckStatus` inline 状态，不再提供发布页面链接。手动检查发现新版本后先弹出确认对话框（当前版本、发布日期、安装包大小、更新内容摘要与提示，默认焦点“取消”）；只有点击“更新并重启”后才下载安装包。GitHub API 不可用时读取官方仓库的 `updates/latest.json`。安装前核验不可变发布标记、版本、官方地址、大小和 SHA-256。检测进行中或设置未能保存时停止安装。更新成功后安装器重启应用，失败时不跳转浏览器。
- 更新信任根固定为官方 GitHub Release 元数据：`api.github.com` 6 秒超时、ETag 条件请求与 15 秒总预算；API 不可达或 403/429 限流时只回退一次官方 `releases/latest` 302 与 Atom 源，不循环重试，也不用第三方元数据触发下载。官方元数据和 ETag 缓存在 `%LOCALAPPDATA%\E-Detection\Desktop\update-cache.json`，最多 24 小时。下载 URL 从官方 `browser_download_url` 派生到 `gh-proxy.com`、`gh-proxy.org/v4`、`ghfast.top`、`ghproxy.net` 等镜像；HEAD 健康检查 2 秒（2xx、非 HTML、Content-Length 与官方 size 一致），成功缓存 10 分钟、失败 2 分钟，镜像优先、官方最后。旧 `SelectedUpdateChannelIndex`、`UpdateFeedUrl` 只做一次重写清理，不再影响行为；旧 `EnableUpdateChecks=false` 会一次性映射为关闭新的自动检查。
- 下载只接受精确的 `E-Detection-Setup.exe`，`Content-Length` 必须等于官方 size，必须有官方 `digest` 或官方 `.sha256.txt`；手动 HTTPS 重定向最多 5 跳且禁止 userinfo，先写 `.download` 临时文件，SHA-256 通过后再原子移动。资产未标记 `immutable`、缺少摘要或未签名等细节只写入运行记录；用户状态只显示“发布信息缺少完整性信息”“更新下载失败”等通用结果，成功时动态显示“完整性通过，发布者未验证”并打开文件夹，不显示固定签名说明。`UpdateTrustPolicy.DescribePublisher` 预留 Authenticode 固定证书校验。
- 自动检查更新由设置页“常规 > 窗口与启动”控制，默认开启、默认 24 小时（可选 3/7 天）。`DispatcherQueueTimer` 每次 Tick 只跑一次检查并重算下一次延迟：启动后 60 秒首次、失败 1 小时重试、检测运行中或手动检查进行中推迟 15 分钟。自动检查只更新 `UpdateCheckStatus` 并在桌面通知开启且该版本未通知过时发送 `DesktopNotificationKind.Update` toast（ActionUrl=发布页），绝不自动下载；无更新静默、失败只写日志。`LastUpdateCheckUtc/Version` 与 `LastNotifiedUpdateVersion/Utc` 持久化，手动检查成功后会重排自动检查。
- 窗口背景使用单个下拉框选择官方英文名 `Mica` / `Mica Alt` / `Acrylic`，不标注推荐；`BackdropSupportPolicy` 根据 `MicaController.IsSupported()` / `DesktopAcrylicController.IsSupported()` 禁用不可用项并说明回退。`SelectedBackdropMaterial` 是主设置，`SelectedBackdropIndex` 只做旧版兼容读取（0→Mica、1→Acrylic、2→Mica）并双写（Mica/Mica Alt→0、Acrylic→1）；高对比度、关闭透明效果或节电模式时 MainWindow 回退纯色背景。
- 登录自启动在“常规”中只保留一个 ToggleSwitch；失败写入页面 FeedbackBar 与运行日志，不再显示系统设置按钮、状态文字或搜索项。`AutoStartOnSignIn` 仍持久化到 `settings.json` 并注册当前用户启动项。
- 图标资产为透明背景的多帧 ICO（16/20/24/30/32/36/40/48/60/64/72/80/96/128/256），只保留 `#242427` 波形与 `#D13438` 检测点；16/20/24 做光学校正并保留 1–2 px 内边距，并用细浅色 keyline 保证深色任务栏可辨认。`eng/Generate-DesktopIcons.py` 负责从同源几何重新生成 app.ico/running.ico；标题栏与关于页共用 `Controls/BrandMark` 的 256 几何，主题画刷负责深浅色与高对比度，不依赖白色底板。
- `SettingsView.xaml` 用 `ContentControl`（`SettingsCategoryHost`）承载当前面板，其余面板留在 `SettingsCategoryPanelCache`。切换只把面板移入宿主，不重建 section，因此设置搜索、滚动位置、展开器状态和 UI Automation peer 均保留。
- 分类切换使用平台 `EntranceThemeTransition`（10 DIP 垂直入场、关闭 stagger）。系统启用“减少动画”时清除 `ContentTransitions` 并立即切换。工作台与设置页切换只对标题/诗词以下的页面主体做 10 DIP 垂直入场、6 DIP 退出与 250/167 ms 的透明度交叉淡化；页头与诗词保持同一位置不位移，工作台标签使用 8 DIP/167 ms 的同类轻量入场，避免直接闪现或先消失再出现的空白帧。
- `SettingsView` 的宽/高响应式更新只调整间距、字号、页头、内容宽度、阈值网格与页面级反馈的覆盖位置，不改变 section 实例或数据绑定。

### 诗词状态

- 顶部诗词是可选的装饰功能。启动后延迟约 2 秒预取；首次激活不重复预取，此后每次窗口激活或停用都尝试一次。失败、成功或节流都不会显示错误、刷新按钮或“已刷新”提示。
- `PoetryRefreshPolicy` 维护 `Applied` 与 `Pending`：窗口真正隐藏（最小化、托盘）或托盘恢复前才准备/应用队列；页面切换与运行中保留诗词不再依赖隐藏。设置页/服务地址/语言/体裁驱动的变更在当前可见表面（工作台或设置页头）通过一次 90/90 ms 交叉淡入淡出替换（减少动画时立即替换）。运行中诗词保持显示，宽版由诗词占据状态带并折叠 `StatusTextPanel`，compact 布局保留状态文本；进入设置页或返回工作台时在表面可见且启动落定后主动轮换下一首并后台预取/补足缓存（`MaxEntries=10`、`PrefetchTarget=5`，`TryBeginCacheRefill/RecordCacheRefill` 独立于 15 分钟刷新节流，失败退避继续保留）。
- `PoetryStatusView` 以 `IsPresented` 表示请求的显示状态，`SetPresent(bool, bool)` 先取消交叉淡化：显示时先 Visible + Opacity 0 再淡入，隐藏时淡出 90 ms 后才 Collapsed 并复原 Opacity；减少动画时直接设置 Visibility/Opacity。shell 的“运行中/宽度不足”和设置页头共用该方法，旧 `EntranceThemeTransition` 已删除。`SetPresent`/`CrossFade` 的延迟回调都会复核 `IsLoaded`、`Visibility` 与展示代际，页面切换、折叠或卸载不会被旧计时器覆盖。
- shell 通过 `SetPoetrySurfaceVisible` 把“表面是否显示”同步给视图模型，仅记录显示状态，不推进队列；托盘/窗口隐藏仍由 `SetPoetryPanelVisibility` 负责并在真正隐藏时才准备下一首。`IsPoetryPanelEffectivelyVisible` 要求窗口未隐藏、表面可见、已启用且启动落定（`_poetryStartupSettled`），但运行中也保持诗词可见；窄宽度/200% 折叠时切页不消费队列，隐藏期间不发起交叉淡化，`ApplyPendingPoetryStatusForCrossFade` 也会拒绝应用待更新诗句。
- 共享阈值按未缩放有效宽度 900 DIP 显示、880 DIP 隐藏（20 DIP 回差），避免窗口拖动在阈值附近反复折叠；文本缩放烟测仍按 `effectiveWidth >= 900` 断言。状态带诗词显示时 `StatusPoetryColumn=Auto`、`StatusBalanceColumn=1*`，诗词隐藏/紧凑布局时两列都为 `0`，使诗词居中且状态文本保有足够宽度；宽版运行中 `StatusTextPanel` 折叠、诗词占据状态带，compact 布局保留状态文本。
- 成功请求后 15 分钟内不再请求网络刷新；页面切换补足本地缓存使用独立的 `TryBeginCacheRefill/RecordCacheRefill` 记录，不绕过 403、429、5xx 的 5/15/60 分钟退避与其他传输失败的 5 分钟退避；成功后退避与失败计数清零。失败不覆盖已有诗句，只有空面板才显示回退句。
- `SelectedPoetryGenre` 为空表示随机；非空值必须匹配 `PoetryGenreCatalog` 的 13 个内置体裁，未知值在加载时清空。“唐诗”展开为 7 个具体唐诗类型，作为多个 `type` 查询参数发送；服务端新增但未收录的体裁仍回落到随机，扩展需更新目录。
- 请求先访问 `/api/poems/random`，仅当响应为 404 时改用 `/api/v1/poems/random`；某个 base URL 的 v1 成功后，该 URL 后续直接使用 v1，403/429/5xx 不触发第二次请求。
- 缓存键由服务地址、语言与体裁组成；地址变化、语言或体裁变化会丢弃旧 pending 并立即按新身份请求。

## 组合根与 DI

`AppHost.Build()` 用 `Microsoft.Extensions.Hosting` 创建 Host，清空默认日志提供程序，按以下顺序注册：

```csharp
services.AddSingleton<SecureCredentialService>();
services.AddSingleton<IAppCredentialStore>(
    provider => provider.GetRequiredService<SecureCredentialService>());
services.AddSingleton<IStartupIntegrationProvider>(
    _ => new FallbackStartupIntegrationProvider(
        new TaskSchedulerStartupIntegrationProvider(),
        new RegistryRunStartupIntegrationProvider()));
services.AddDesktopCore();
services.AddInfrastructure();
services.AddSingleton<MainViewModel>();
services.AddSingleton<MainWindow>();
```

`AddDesktopCore()` 注册设置、报告、运行状态与可选网络服务；`AddInfrastructure()` 注册 `IDetectionBackendService` 的原生实现。`AppHost` 另外注册凭据存储、启动集成与 UI 对象。

桌面组合根向 `MainViewModel` 注入 `IDetectionBackendService`。每次启动都会创建独立的事件队列，工厂仅保留给兼容调用方。

## 启动与单实例

```text
App.OnLaunched
  ├─ AppInstance.FindOrRegisterForKey("EDetection.Desktop.MainInstance")
  │    ├─ 已有实例：RedirectActivationToAsync（静默启动除外）→ Exit(0)
  │    └─ 当前实例：注册 Activated，继续
  ├─ AppHost.Build()
  ├─ SettingsService.Load()
  ├─ MainWindow（构造 MainViewModel、托盘、通知、窗口消息）
  ├─ 仅登录启动且开启“自动启动时隐藏到托盘”时隐藏
  └─ MainWindow.Activate()
```

`App.xaml.cs` 捕获 WinUI 与 AppDomain 未处理异常并写入启动诊断。`MainWindow` 关闭时可取消并隐藏到托盘；`ShellClosePolicy` 统一决定提示、退出或隐藏：运行中/阈值未保存在未确认时先提示，确认后的第二次 Closing 由 `_isExitRequested` 直接退出，不会回落到托盘；取消、隐藏与 `ShowFromTray` 清除确认/退出标记，隐藏继续运行时恢复 `_isShellShutdownRequested`。托盘左键恢复工作台，右键直接请求退出。仅在检测进行中或编辑未保存时恢复窗口确认。登录启动通过 `--background-startup` 与手动启动区分，托盘不可用时回退到可见窗口。

输入目录由 `InputDirectoryMonitor` 递归监听，批量事件合并后异步复查。切换目录会废弃旧结果，窗口重新激活和归档结束后主动刷新。归档目录随用户设置保存，移动文件仍需确认。

桌面通知开关只控制本机 toast；远程消息由 `PushChannels` 中的每个渠道独立启用，并由 `PushPolicy` 决定全部并发、首个成功后停止或首个失败后停止，关闭桌面通知不会阻断远程转发。ntfy 的非 ASCII 标题按它的文档编码为 RFC 2047 头，避免 `HttpClient` 在发送前拒绝中文标题。

## 运行生命周期

```text
MainWindow / RunSetupView
  └─ MainViewModel.StartCommand
      ├─ FlushDetectionConfig()
      ├─ EnsureReadyToStartAsync()
      ├─ TryValidateReportFileNameTemplateForRun()
      ├─ ResetRunState()
      └─ DetectionRunSession.ExecuteAsync(_backend, request, HandleBackendEvent, token)
          └─ DetectionExecutionService.RunAsync
              └─ NativeDetectionBackendService.RunDetectionAsync
```

每个会话独立接收事件。消费者按顺序应用进度，等待后台任务成功返回后才提交首个完成事件。发生错误或取消时丢弃待提交的完成事件。缺少完成事件时不能显示成功。成功后缓存汇报文本，释放本次完整明细，保留界面预览。报告写入事件更新路径，完成时才写入历史。

`RunDetectionAsync` 的顺序：

1. 校验 `InputDirectory` 非空且存在，解析输入/输出根目录。
2. 未指定 `ConfigPath` 时使用默认值。已指定路径不存在、JSON 无效或阈值倒置时发出 `error` 并返回 1。
3. 枚举 `*.csv`（递归、忽略不可访问目录、跳过 reparse point、按 `OrdinalIgnoreCase` 排序）。
4. 发出 `run_started`。
5. 逐文件分析，每个文件发出 `file_result` 与 `file_progress`。
6. 存在异常、传感器状态行或跳过行时构建 `report_summary`（高风险设备、问题类型 Top 8、明细预览前 100 条）。
7. `WriteReport=true` 且 `report_summary` 存在时生成工作簿（六张基础表和按需生成的高压回路趋势表），发出 `report_written`；全部文件被跳过时仍生成概览/配置与跳过行，零 CSV 时不写报告。
8. 发出 `run_completed`（总数、正常/异常文件、异常记录、跳过文件、报告路径、耗时）。

### 事件契约

| 事件 | 发出时机 | 关键字段 |
| --- | --- | --- |
| `run_started` | 输入/配置校验并完成文件枚举后 | `input_dir`、`output_dir`、`total_files`、`write_report`、`generated_at` |
| `file_result` | 每个文件处理结束 | `source_file`、`relative_path`、`building`、`transformer`、`status`、`message`、`anomaly_count`、`anomaly_types`、`native_parity_trace` |
| `file_progress` | 每个文件处理结束，紧随 `file_result` | `processed_files`、`total_files`、`percent` |
| `report_summary` | 存在异常、非空传感器状态行或跳过行 | `normal_files`、`anomaly_files`、`anomaly_records`、`skipped_files`、`device_count`、`high_risk_devices`、`top_issue_types`、`sensor_overview`、`detail_preview_count`、`detail_preview` |
| `report_written` | 工作簿成功发布后 | `report_path`、`anomaly_records` |
| `run_completed` | 正常运行结束（无论是否写报告） | 汇总计数、`report_path`、`duration_seconds`、`generated_at` |
| `error` | 输入/配置无效或报告写入失败 | `error_type`、`message`；返回退出码 1，不再发 `run_completed` |

`RunEventService` 把事件映射为 `RunEventAction`：更新计数、百分比、当前文件、状态文本、任务栏进度、日志、通知、摘要与最近报告。`stderr` 分支仅用于 UI 兼容，原生后端当前不发出该事件。

## 线程、取消与进度

- 运行中的“运行详情”和完成后的“运行性能”共用一个固定 2×2 遥测网格：进度、速度、已用各占一格，第四格为百分比文本加拉伸进度条；不确定阶段显示占位 `—`，完成/正在完成时进度值只显示“已处理 N/N”，100% 只由第四格承担。顶部状态带不再重复进度条、百分比或运行上下文行，工作台卡片标题也不再带第二个百分比。

- `DetectionExecutionService.RunAsync` 用 `Task.Run` 把 CPU 密集的同步检测移出 UI 线程；`NativeDetectionBackendService.RunDetectionAsync` 先 `Task.Yield()`，主体仍为同步循环。
- `Progress<DetectionBackendEvent>` 在 UI 线程创建，捕获 WinUI 同步上下文；`HandleBackendEvent` 在 UI 线程更新 `ObservableCollection`、属性与任务栏，工作线程不直接改动 UI 集合。
- `CancellationToken` 在文件枚举、编码探测、逐行读取与分析、规则编排、冻结检测、明细排序和工作簿行生成中检查；单个大文件也可取消。
- `MainViewModel.CancelCommand` 采用两步确认：第一次点击或按 Esc 进入“再次确认取消”，5 秒内第二次才调用 `_runCts.Cancel()`；超时自动恢复运行状态。
- 取消时抛出 `OperationCanceledException`，UI 记录“检测已取消”，任务栏暂停，不再发完成通知；失败时任务栏报错，并发出一次失败通知。
- `IsRunning` 同时限制“开始检测”和托盘开始命令；`finally` 中释放 CTS 并恢复命令可用性。

## 报告生成与 OpenXML 工作簿

```text
FullDetails（按严重等级排序的全部明细）
sensorStatusRows + skippedStatusRows（每个文件的传感器/跳过状态）
  ├─ BuildDeviceGroups        → 完整规范化业务位置 + 设备身份分组（工作台与本表共用）
  ├─ BuildOverviewRows        → 检测概览
  ├─ BuildDetailRows          → 异常明细（23 列）
  ├─ BuildDeviceRows          → 设备汇总（P1/P2/P3 + 异常数）
  ├─ BuildIssueRows           → 异常分类统计（类型/建筑/变压器）
  ├─ BuildSensorRows          → 传感器状态（含跳过行）
  └─ BuildConfigRows          → 检测配置 + 运行信息
        └─ 六表 writer
              ├─ 检测概览 / 异常明细 / 设备汇总 / 异常分类统计 / 传感器状态 / 检测配置
              ├─ 首行冻结 A2、数据表启用 autoFilter、列宽按内容截断到 42
              ├─ 表头深蓝底白字；高/中/低明细分别着色
              └─ ZipArchive 临时文件
                    ├─ [Content_Types].xml
                    ├─ _rels/.rels
                    ├─ xl/workbook.xml
                    ├─ xl/_rels/workbook.xml.rels
                    ├─ xl/styles.xml
                    └─ xl/worksheets/sheet1.xml … sheet6.xml
                          └─ ValidateWorkbookArchive（11 个条目、XML 可解析、六表名称与顺序）
                                └─ File.Move → ReportFileNamePolicy 解析的模板文件名（默认 电气异常报告_yyyyMMdd_HHmmss.xlsx）
```

- 报告文件名由 `ReportFileNameTemplate`（`AppSettings`，默认 `电气异常报告_{date}_{time}`）经 `ReportFileNamePolicy` 展开为本地时间 `{date}`/`{time}`/`{datetime}` 等；不放进检测阈值配置。空白模板按默认处理；非法模板在检测开始前（`WriteReport=true`）即按最大 `{duration}` 与输出目录最长路径预检返回错误，写入阶段再次 fail-closed；展开结果禁止路径/控制字符/保留设备名/公式前缀等，同名时追加 `_1` 到 `_99`，仍冲突则追加 GUID。
- 工作簿先写入同目录的短临时文件 `.ed-tmp-{guid}.tmp`（路径过长时 `.t{guid}.tmp`），校验后 `File.Move` 到最终名，并发冲突时重新选择唯一路径；异常时删除临时文件，避免留下半成品 `.xlsx`。
- 概览、明细、汇总与分类统计的“建筑”统一使用业务位置（`LocationDisplayFormatter.FormatBusinessLocation`），空回退 `根目录`；设备路径使用相对子目录，不重复业务位置，也不输出盘符/UNC；设备分组身份使用完整规范化业务位置与 `DeviceIdentity`，不截断深层目录；概览与配置表中的输入/输出目录只写叶名。
- 明细“时间”统一走 `TimeDisplayFormatter.Format`；设备汇总首次/末次时间支持多日期格式，取组内明细 `Date + Time` 的最早/最晚，未知日期或时间不伪造。
- 工作表首行冻结（`A2`），数据表启用自动筛选（概览与检测配置不启用）；表头使用深蓝底白字。
- 明细表按严重等级着色：高/中/低分别使用不同底色；与异常类型对应的测点值使用强调色；数据恒定按实际 `ConstantColumns` 高亮。
- 单元格以 `inlineStr` 写入；不添加可见前导撇号，保留公式字符原样；XML 1.0 不允许的控制字符丢弃，合法代理对保留。
- 零 CSV 时不产生 `report_summary`，也不写报告；全部文件被跳过时仍生成概览、配置与跳过行。
- 工作簿列定义、工作表名和逐列含义见 [`data-model.md`](data-model.md#报告工作簿)。

## 发布与打包模型

桌面端用 `dotnet publish` 自包含发布，由 Inno Setup 7 生成按用户安装器。关键属性：

- `WindowsPackageType=None`：未打包 WinUI 3 应用。
- `WindowsAppSDKSelfContained=true`：发布包包含 Windows App SDK 运行时。
- `PublishSingleFile=false`、`PublishTrimmed=false`：保留 WinUI 资源和依赖文件。
- 安装器为简体中文单语言，使用现代动态 Windows 11 向导与中文软件特色页；检测到已安装版本时提供修复/卸载维护页，卸载默认保留用户设置。
- Windows CI 验证构建、测试、包健康与安装器；交互式 UI 烟测默认跳过。

详细命令、产物路径和故障处理见 [桌面开发指南](../desktop/README.md)。签名状态以对应 Release 为准；SHA-256 仅验证文件完整性，不能验证发布者身份。

## 架构门禁与已知约束

`EDetection.Tests` 与 CI 检查模块依赖、中央包管理、源文件行数上限与旧构建产物。规则、设置迁移或发布流程变更后应执行回归测试；当前限制见 [状态](status.md)。

## 跨次运行的设备历史

领域层定义 IDeviceHistory、DeviceDay 和 DeviceTimeline。NativeCore 仅通过请求中可选的历史接口读写设备摘要，按日期合并当前批次和本地历史。桌面端在 Desktop.Core 的 SqliteDeviceHistory 实现持久化，以目录隔离输入来源，按生效配置区分规则。设备历史页面与报告文件列表独立。历史库不可用时，检测与 Excel 输出仍可独立完成。

### 高压回路与阈值

在「设置 → 设备档案」选择「高压默认阈值」，设置当前输入目录下所有高压回路的默认值。切换到「高压回路」可单独调整。每个字段优先使用回路值，清空后恢复继承，两处都为空时不做该项越限判断。电压单位与额定电压由各回路单独维护。「已保存」按输入目录列出档案，保留未在当前日报中找到的设备。界面省略设备名末尾的「运行日报」，存储键保持不变。

含有效高压回路的工作簿追加「高压回路趋势」。每个回路按日报统计，异常小时按整点去重，占比的分母为该日报实际采样小时数。比较列以百分点表示相对上一份可比日报的变化。日期不明、同日重复或阈值不同的记录不计算变化。空白阈值代表该项未启用，零异常不代表全部检查均已启用。

### OTA 发布验收

正式安装包发布后，发布任务对照最新不可变 Release 校验唯一安装包的名称、地址、大小和 SHA-256。任务使用当前文件的 Git 对象 ID 更新 `main` 上的 `updates/latest.json`，遇到并发修改或更高版本时停止。随后回读客户端使用的原始地址，等待缓存刷新，并模拟 HTTP 403 和 429，验证旧客户端发现新版本、当前版本不重复提示。

仅在上述检查和实际覆盖升级验收均通过后清理旧版。若发布已成功但同步失败，保留旧版，使用已发布安装包的 SHA-256 运行 `dotnet run --project desktop/EDetection.Build -- manifest TAG SHA256`，只提交生成的清单。回读线上文件并设置 `OTA_EXPECTED_TAG` 为正式标签，重新运行更新检查测试。不要重复创建发布或替换安装包。
