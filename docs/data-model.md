# E-Detection 数据模型

本文件定义 CSV 输入、检测规则、事件、报告与设置的数据契约；模块与线程模型见 [架构](architecture.md)。

## 数据流总览

```text
CSV 文件
  ├─ 编码探测
  ├─ 行/列解析
  ├─ 列名归一化
  └─ 逐行规则检测
        ├─ DetectionRowContext（本行可用测点）
        ├─ DetectionRowRulePipeline.Evaluate（电压 → 电流 → 有功 → 功率因数 → 温度）
        ├─ FreezeRowDetector.Detect（整列冻结/恒定）
        ├─ NativeRowAnalysis（行级中间结果）
        ├─ ReportDetailPreview（可报告异常明细）
        │     └─ ReportDeviceSummary / ReportIssueType（设备与问题汇总）
        ├─ NativeReportFileRow（每个已处理 CSV 的标识/状态/指标）
        │     └─ DailyReportComposer（按设备 + 日期聚合）
        └─ NativeSensorStatusRow（文件级传感器状态）
              └─ ReportSensorOverview（传感器总览）
                    └─ DetectionBackendEvent（事件流）
                          └─ .xlsx 专业检测报告（6 个工作表）
```

## CSV 输入

### 文件发现

`NativeDetectionBackendService` 的枚举策略：

```csharp
new EnumerationOptions
{
    RecurseSubdirectories = true,
    IgnoreInaccessible = true,
    MatchCasing = MatchCasing.CaseInsensitive,
    AttributesToSkip = FileAttributes.ReparsePoint,
}
```

- 只发现 `.csv` 文件，递归子目录，忽略不可访问目录，跳过 reparse point（目录联接/符号链接），避免越出输入树。
- 结果按 `StringComparer.OrdinalIgnoreCase` 排序，保证顺序稳定。
- 文件名含“高压”（不区分大小写）的文件直接跳过，计入 `skipped_files`，不进入设备日报。
- 文件为空（不足 2 行）、读取失败、未匹配关键参数或列名歧义时记为 `skipped`，不中止运行。输入目录为空时，`run_started` 的 `total_files` 为 0，随后直接 `run_completed`。

### 编码

静态构造函数注册 `CodePagesEncodingProvider`，以支持代码页 936 与 54936。`ReadCsvLines` 依次尝试严格解码器；`DecoderFallbackException` 会转入下一候选。

| 优先级 | 编码 | 触发条件 |
| --- | --- | --- |
| 1 | UTF-8 BOM | 文件头为 `EF BB BF`。 |
| 2 | UTF-8（无 BOM） | 前 4096 字节可被严格 UTF-8 解码。 |
| 3 | GB18030（54936） | 非 UTF-8 且未识别 BOM 时的首选中文编码。 |
| 4 | GBK（936） | 后续固定候选的第一项。 |
| 5 | UTF-8 BOM | 后续固定候选。 |
| 6 | GB18030（54936） | 后续固定候选；若已作为首选尝试过则跳过。 |
| 7 | UTF-8（无 BOM） | 后续固定候选；若已作为首选尝试过则跳过。 |

候选按代码页去重，`StreamReader` 启用 `detectEncodingFromByteOrderMarks: true`。严格候选全部失败时，最后一次读取退回非严格 UTF-8；列名仍无法识别则按“未匹配到关键参数”跳过。

### CSV 行解析

- 分隔符为逗号；支持双引号包裹字段，字段内的 `""` 表示一个字面量引号；每个单元格去除首尾空白。
- 使用 `ReadLine()` 逐行读取，不支持字段内跨行换行；SCADA 日报按单行记录处理。
- 时间列取第一个包含“时间”“时刻”“Date”或“Time”的表头；找不到时使用第 0 列仅作行标签，但不会启用统计尾行检测。
- 统计尾行只匹配整个时间单元格等于以下标签之一（忽略大小写，允许末尾冒号）：`最大值`、`最小值`、`平均值`、`合计`、`总计`、`Total`、`Max`、`Min`、`Maximum`、`Minimum`、`Average`、`Avg`、`Sum`。仅丢弃该行，不截断后续数据。

### 表头归一化

`NormalizeColumnName` 先剥离末尾单位注释，再匹配相别 token 或中文列名：

| 归一化列 | 识别来源（示例） |
| --- | --- |
| `Uab` | `Uab`、`Ua`、`A相电压`、`电压A相` |
| `Ubc` | `Ubc`、`Ub`、`B相电压`、`电压B相` |
| `Uca` | `Uca`、`Uc`、`C相电压`、`电压C相` |
| `Ia` | `Ia`、`A相电流`、`电流A相` |
| `Ib` | `Ib`、`B相电流`、`电流B相` |
| `Ic` | `Ic`、`C相电流`、`电流C相` |
| `有功功率` | 包含“有功” |
| `无功功率` | 包含“无功” |
| `功率因数` | 包含“功率因数”或独立 token `PF` |
| `A相温度` / `B相温度` / `C相温度` | `Ta`/`Tb`/`Tc`、`A相温`/`温度A相` 等 |

规则：

- 末尾的 `(...)`、`[...]`、`（...）`、`【...】` 先被剥离；`B相电流(A)` 中的 `A` 是单位，不会误判为 A 相。
- Latin token 必须处于词边界。`Uab` 不会被 `Ua` 规则误吞，裸 `A` 也不会作为相别标记。
- 环境温度、油温、柜温不映射为绕组温度；只有明确带相别的温度列参与温度规则。
- 规则列包括 `Uab/Ubc/Uca`、`Ia/Ib/Ic`、`有功功率`、`无功功率`、`功率因数`、`A/B/C相温度`；其他自由文本列保留原样。
- 不同表头归一化到同一规则列时按“列名歧义”跳过；相同重复表头允许存在，组内数值取平均。

### 无效值

以下值视为无效测量：

- 数值 `-1`（容差 `1e-6`）。
- 数值 `2867.2`（容差 `1e-6`）。
- 空白、缺失、无法解析、`NaN`、`+Infinity`、`-Infinity`。

`TryParseDouble` 要求 `double.IsFinite`。每个列组先取可解析值的平均，再判断是否为 `-1` 或 `2867.2`；组内无可解析值时同样计为无效观测。

设备离线判定：

```text
无效观测数 / (数据行数 × 关键列组数) > 0.5
  → 设备离线
```

关键列组仅含电压与电流（`Uab/Ubc/Uca`、`Ia/Ib/Ic`）。离线文件追加一条高等级“设备离线(列名...)”明细，文件异常计数为 `1 + 传感器故障数`。

### 位置与日期

| 字段 | 规则 |
| --- | --- |
| `Building` | 相对路径的第一段；文件直接在输入根目录时使用 `根目录`。 |
| `Transformer` | 文件名中第一个匹配 `(\d+TM[a-zA-Z]*\d*\|充电桩)` 的值；没有匹配时使用文件名去掉扩展名。 |
| `DevicePath` | 相对路径去掉文件名后的目录部分；没有目录、绝对路径、包含 `..` 或只有文件名时使用 `根目录`。 |
| `Date` | 文件名中最后一个合法日期（`yyyyMMdd`、`yyyy-MM-dd`、`yyyy_MM_dd`）；文件名没有时取输入根目录路径中的最后一个合法日期；仍没有则为 `日期未知`。日报按此日期聚合，文件内跨午夜不拆分。 |
| `Time` | 每行时间列原值；仅用于异常明细展示，设备日报不按时间拆分设备日。 |

## 检测请求

```csharp
public sealed class DetectionRequest
{
    public required string InputDirectory { get; init; }
    public string? OutputDirectory { get; init; }
    public string? ConfigPath { get; init; }
    public bool WriteReport { get; init; } = true;
}
```

| 字段 | 类型 | 必填 | 说明 |
| --- | --- | --- | --- |
| `InputDirectory` | `string` | 是 | CSV 根目录；为空或不存在返回退出码 1 和 `error` 事件。 |
| `OutputDirectory` | `string?` | 否 | 报告目录；为空时使用输入目录。不会自动创建输入目录。 |
| `ConfigPath` | `string?` | 否 | 阈值 JSON 路径；为空时使用内置默认值。 |
| `WriteReport` | `bool` | 否 | 默认 `true`；为 `false` 时仍检测并发出事件，但不写 `.xlsx`。 |

## 运行事件

`DetectionBackendEvent` 是检测核心与 UI 的唯一事件契约，JSON 属性名使用 snake_case。

### 上下文与状态字段

| 属性 | JSON 名 | 类型 | 说明 |
| --- | --- | --- | --- |
| `EventName` | `event` | `string` | `run_started`、`file_result`、`file_progress`、`report_summary`、`report_written`、`run_completed`、`error`。 |
| `GeneratedAt` | `generated_at` | `string?` | 本地时间 `yyyy-MM-dd HH:mm:ss`。 |
| `SourceFile` | `source_file` | `string?` | 文件名。 |
| `RelativePath` | `relative_path` | `string?` | 相对于输入根目录的路径。 |
| `Building` | `building` | `string?` | 建筑/第一级目录。 |
| `Transformer` | `transformer` | `string?` | 变压器或文件名主干。 |
| `Status` | `status` | `string?` | `normal`、`anomaly`、`skipped`。 |
| `Message` | `message` | `string?` | 文件结果、错误或日志文本。 |
| `ErrorType` | `error_type` | `string?` | 异常类型名或 `ValueError`。 |
| `InputDirectory` | `input_dir` | `string?` | 规范化输入根目录。 |
| `OutputDirectory` | `output_dir` | `string?` | 规范化输出根目录。 |
| `WriteReport` | `write_report` | `bool?` | 本次是否写报告。 |
| `ReportPath` | `report_path` | `string?` | 成功发布后的 `.xlsx` 路径。 |

### 计数与进度字段

| 属性 | JSON 名 | 类型 | 说明 |
| --- | --- | --- | --- |
| `TotalFiles` | `total_files` | `int?` | 发现的 CSV 总数。 |
| `ProcessedFiles` | `processed_files` | `int?` | 已处理数（含跳过）。 |
| `NormalFiles` | `normal_files` | `int?` | 正常文件数。 |
| `AnomalyFiles` | `anomaly_files` | `int?` | 至少一条可报告异常的文件数。 |
| `AnomalyRecords` | `anomaly_records` | `int?` | 文件级异常计数之和。 |
| `AnomalyCount` | `anomaly_count` | `int?` | 单文件异常计数。 |
| `AnomalyTypes` | `anomaly_types` | `string?` | 单文件异常类型摘要；离线文件为“设备离线”。 |
| `SkippedFiles` | `skipped_files` | `int?` | 高压、空文件、读取失败、列名歧义等跳过数。 |
| `Percent` | `percent` | `double?` | `0.0`–`1.0` 的文件进度。 |
| `DurationSeconds` | `duration_seconds` | `double?` | 运行耗时。 |
| `DeviceCount` | `device_count` | `int?` | 有异常明细的设备数。 |

### 汇总与嵌套字段

| 属性 | JSON 名 | 类型 | 说明 |
| --- | --- | --- | --- |
| `HighRiskDevices` | `high_risk_devices` | `List<ReportDeviceSummary>?` | 最高等级为“高”的设备，最多 10 个。 |
| `TopIssueTypes` | `top_issue_types` | `List<ReportIssueType>?` | 问题类型计数前 8。 |
| `SensorOverview` | `sensor_overview` | `ReportSensorOverview?` | 离线、传感器故障、未配置、跳过统计。 |
| `DetailPreviewCount` | `detail_preview_count` | `int?` | 可报告明细总数（不限于预览 100 条）。 |
| `DetailPreview` | `detail_preview` | `List<ReportDetailPreview>?` | 按严重等级排序后的前 100 条。 |
| `NativeParityTrace` | `native_parity_trace` | `NativeParityTrace?` | 仅诊断模式；为 `null` 时不写入 JSON。 |

### 事件发出条件

| 事件 | 条件 |
| --- | --- |
| `run_started` | 输入/配置校验通过且文件枚举完成后；`total_files=0` 也会发出。 |
| `file_result` | 每个文件处理结束后。 |
| `file_progress` | 每个文件处理结束后，紧随 `file_result`。 |
| `report_summary` | `anomaly_records > 0`、存在非空传感器状态行、存在跳过行或存在已处理文件。 |
| `report_written` | `WriteReport=true` 且至少处理了一个有效 CSV（至少一个设备日），工作簿成功发布后。 |
| `run_completed` | 正常运行结束时；即使 `total_files=0` 或 `WriteReport=false` 也会发出。 |
| `error` | 输入为空/不存在、配置无效、阈值倒置、报告写入失败；返回 1，不再发 `run_completed`。 |

## 诊断追踪：`NativeParityTrace`

`NativeParityTrace` 是可选的结构对等追踪，用于比较两套实现的行级与汇总输出。它只含计数与 HMAC-SHA-256 十六进制摘要，不含源路径、文件名、遥测值或规则标签。

| 属性 | JSON 名 | 说明 |
| --- | --- | --- |
| `SchemaVersion` | `schema_version` | 当前为 `1`。 |
| `AnalysisState` | `analysis_state` | `analyzed` 或 `not_analyzed`。 |
| `DataRowCount` | `data_row_count` | 数据行数（跳过空行与统计尾行后）。 |
| `RawRowLabelCount` | `raw_row_label_count` | 原始行级标签总数。 |
| `ReportableRowLabelCount` | `reportable_row_label_count` | 可报告行级标签总数。 |
| `StructuredDetailCount` | `structured_detail_count` | 结构化明细条数。 |
| `RawRowLabelHashes` | `raw_row_label_hashes` | 原始行标签 HMAC 列表。 |
| `ReportableRowLabelHashes` | `reportable_row_label_hashes` | 可报告行标签 HMAC 列表。 |
| `StructuredDetailHashes` | `structured_detail_hashes` | 结构化明细 HMAC 列表。 |
| `FinalAnomalyTypesHash` | `final_anomaly_types_hash` | 最终 `anomaly_types` 的 HMAC。 |

启用方式：

```powershell
$env:EDETECTION_NATIVE_PARITY_TRACE = "<本地随机密钥>"
```

变量值为空、`0`、`false` 或 `off` 时关闭；非空值即 HMAC 密钥，两套实现须使用同一密钥才能比较摘要。该对象仅在设置变量时填充，发布输出不包含。

## 报告明细 DTO

### `ReportDetailPreview`

| 属性 | JSON 名 | 类型 | 说明 |
| --- | --- | --- | --- |
| `Building` | `building` | `string?` | 建筑/第一级目录。 |
| `Transformer` | `transformer` | `string?` | 变压器或文件名主干。 |
| `RelativePath` | `relative_path` | `string?` | 相对路径；为空时由外层补入。 |
| `SourceFile` | `source_file` | `string?` | 来源文件名。 |
| `Date` | `date` | `string?` | 文件名日期，其次输入根目录日期；仍无则为 `日期未知`。 |
| `Time` | `time` | `string?` | 时间列原文；数字会通过 `FlexibleStringJsonConverter` 转成字符串。 |
| `Severity` | `severity` | `string?` | `高`、`中`、`低`。 |
| `IssueType` | `issue_type` | `string?` | 归一化异常类型。 |
| `IssueDetail` | `issue_detail` | `string?` | 详细描述；可能包含相别、数值或偏差。 |
| `IssueValue` | `issue_value` | `string?` | 关联测点值文本。 |
| `RecommendedAction` | `recommended_action` | `string?` | 建议处置。 |
| `ReportValues` | —（`JsonIgnore`） | `Dictionary<string,double>` | 报告用测点值，不进入事件 JSON。 |

只读属性：`LocationText`（相对子目录 · 设备 rawId，不含原生 `根目录` 或绝对路径）、`TimeText`（日期+时间或来源文件）、`IssueText`（类型·详情）、`ValueText`（空值显示 `-`）；`Matches(query, severity, issueType)` 用于 UI 搜索与筛选，`ToClipboardText()` 生成多行文本。

### `DetailRangeGroup`

工作台按“设备身份 + 问题族/相别 + 日期”聚合的区间组，不修改原始明细。

| 属性 | 说明 |
| --- | --- |
| `DeviceKey` / `IssueKey` | 合并键；不同设备或问题不合并。 |
| `Device` / `LocationText` | 设备 rawId 与“输入目录叶名（顶层/相对子目录） · 设备 rawId”。 |
| `DateText` / `Start` / `End` / `ClockRangeText` | 日期与区间，如 `2026-11-16`、`08:00–13:00`。 |
| `TimeRangeText` / `TimeAndCountText` | `日期 · 区间` 与 `日期 · 区间 · N 次`。 |
| `OccurrenceCount` / `MaxSeverity` | 组内条数与最高等级。 |
| `ValueText` / `RecommendedAction` | 代表性异常值与建议。 |
| `SourceFiles` / `SourceFileText` | 去重来源文件名（显示最多 3 个，其余“等 N 个文件”）。 |
| `Details` / `FirstRowIndex` | 原始明细引用与原始顺序。 |

同一设备/问题/日期内，连续小时或同小时多条合并；下一段与当前段间隔 ≥ 2 小时切组；未知日期或未知时间不合并。

### `ReportDeviceSummary`

| 属性 | JSON 名 | 说明 |
| --- | --- | --- |
| `Building` | `building` | 建筑。 |
| `DevicePath` | `device_path` | 相对目录；根目录为 `根目录`。 |
| `Transformer` | `transformer` | 变压器。 |
| `AnomalyRecords` | `anomaly_records` | 该设备明细条数。 |
| `MainIssueTypes` | `main_issue_types` | 前 5 个问题类型及计数，`；` 分隔。 |
| `HighestSeverity` | `highest_severity` | `高`、`中`、`低`。 |
| `Priority` | `priority` | `P1`（高）、`P2`（中）、`P3`（低）。 |

设备按 `P1 → P2 → P3` 排序，同优先级按异常数降序。`Title` 为设备 rawId（如 `1TM4`），`Subtitle` 为 `优先级 · 最高等级 · 条数`；不再显示原生 `根目录` 或完整路径。

### `ReportIssueType`

| 属性 | JSON 名 | 说明 |
| --- | --- | --- |
| `Name` | `name` | 异常类型。 |
| `Count` | `count` | 出现次数。 |

`IssueType` 经 `;`、`；`、`|` 拆分后计数；事件取前 8，工作簿写入全部。

### `ReportSensorOverview`

| 属性 | JSON 名 | 说明 |
| --- | --- | --- |
| `TotalRows` | `total_rows` | 传感器状态行数 + 跳过文件数。 |
| `OfflineDevices` | `offline_devices` | 离线状态行数。 |
| `SensorFaultRows` | `sensor_fault_rows` | 含传感器故障的状态行数。 |
| `SensorMissingRows` | `sensor_missing_rows` | 含未配置传感器的状态行数。 |
| `SkippedRows` | `skipped_rows` | 跳过文件数。 |

### 报告文本与历史 DTO

- `ReportSummaryContext` 是 `ReportSummaryComposer` 的无状态输入，包含目录、明细、高风险设备、Top 问题、文件/异常/跳过计数、设备数、传感器计数、耗时与报告路径。
- `RecentReport` 保存报告历史：路径与时间（`Path`、`CreatedAt`、`CompletedAt`、输入与输出目录）、统计结果（文件、异常、跳过计数、耗时、设备数、高风险设备与主要异常类型）、展示数据（传感器总览、明细预览、`DetailPreviewCount`）及计算属性（`IsLatest`、文件名与状态文本）。
- `ReportHistoryService` 按路径去重、插入到最前、按最近报告上限裁剪，并重新标记 `IsLatest`。

### 设备日报 DTO

`NativeReportFileRow(SourceFile, RelativePath, Building, Transformer, Date, Status, DeviceId, Location, AnomalyCount, AnomalyTypes, DataRowCount, Metrics)` 记录每个**已处理** CSV：`Status` 为 `normal` 或 `anomaly`。跳过文件（高压、空文件、读取失败、列名歧义等）不进入该序列，因此不会产生日报行。`DeviceId` 是报告用的原始设备标识；`Location` 复用 `LocationDisplayFormatter`；`Metrics` 是 `AnalyzeFile` 末尾从 `rowAnalyses[i].ReportValues` 聚合的 `ReportMetricSummary`（min/avg/max/样本/无效/缺失/超限/时间范围/阈值/单位/来源），不重新读取 CSV。

`DailyReportRow` 保留五参数构造 `(Device, Date, Conclusion, Summary, Severity)`，并新增 init 属性：

| 属性 | 说明 |
| --- | --- |
| `Device` | A 列设备显示名，优先生成 rawId（如 `1TM4`）；只有显式别名才写 `4号变压器（1TM4）`。 |
| `Date` | `DateTime?`；真实日期用于 Excel 日期序列，`null` 表示 `日期未知`。 |
| `Conclusion` | `故障` 或 `正常`。 |
| `Summary` | 正常为 `—`；故障为 `等级｜异常类型（测点）；...`。 |
| `Severity` | 该设备日最高等级 `高`、`中`、`低`；正常为空。 |
| `DeviceId` / `Location` | E/F 列：原始设备标识与业务位置。 |
| `AnomalyCount` / `AnomalyTimeRange` | H/I 列：异常项数与异常时间范围。 |
| `DataQuality` | J 列：`正常`、`异常` 或 `数据不完整`。 |
| `KeyMetrics` / `SourceFiles` | K/L 列：关键指标 min/avg/max 摘要与来源文件。 |
| `Metrics` / `SourceFilePaths` / `SourceFileNames` | 供设备汇总与运行数据长表使用的聚合输入。 |
| `FriendlyDevice` / `DeviceKey` | 设备汇总名称与稳定聚合键。 |

`DailyReportComposer.Compose` 是纯聚合器（不做文件 IO），保留三参数旧重载，并接受可选输入根目录用于位置文本：

- 聚合键为“稳定设备身份 + 日期”，不是显示名：数字变压器保留原始编号（`1TM1` 与 `1TM2` 不同），其他文件使用去掉日期的文件名作为源身份（两个充电桩、两个未知设备不会互相合并）；同一设备同日多个 CSV 仍合并为一行。
- 只从已处理文件产生行，不做“全设备 × 全日期”的笛卡尔积。
- 日期按文件名最后一个合法日期、输入根目录日期、`日期未知` 依次回退；不按行内时间拆分跨午夜文件。
- 任一文件为异常或存在异常明细即结论 `故障`。
- 异常摘要按异常类型与测点去重，同名条目保留最高等级；类型排序为
  `设备离线 → 电压接线（PT）→ 电压 → 电流 → 功率极性（CT）→ 有功功率 → 功率因数 → 温度 → 传感器 → 数据冻结/恒定`。
- 摘要只输出中文类型、相别/测点与等级；不保留数值、单位、阈值、建议、路径、文件名、`CT`、`PT`、`Uab`、`P1/P2/P3` 等工程语义。
- 排序：日期升序，`日期未知` 最后；同日故障在前、正常在后；故障内高→中→低；同等级按设备标识。
- 正常且全部指标有效为 `正常`；存在缺失/无效测点为 `数据不完整`；异常设备日为 `异常`。

## 设置模型

### `AppSettings`

默认路径 `%LOCALAPPDATA%\E-Detection\Desktop\settings.json`，可用 `EDETECTION_DESKTOP_SETTINGS_DIR` 覆盖目录。设置经临时文件 + `File.Replace`/`File.Move` 原子写入；当前 `SettingsVersion = 10`。

| 分组 | 字段 |
| --- | --- |
| 运行 | `InputDirectory`、`OutputDirectory`、`ConfigPath`、`WriteReport` |
| 窗口/托盘 | `CloseToTrayOnClose`、`StartMinimizedToTray`、`AutoStartOnSignIn`、`WindowLeft`、`WindowTop`、`WindowWidth`、`WindowHeight`、`WindowPlacementVersion`（2=物理位置+DIP 尺寸+DPI，1=旧 DIP，0=旧物理像素）、`WindowPlacementDpi`、`IsWindowMaximized` |
| 更新 | `AutomaticUpdateChecksEnabled`、`SelectedUpdateCheckIntervalIndex`（0=24h、1=3 天、2=7 天）、`LastUpdateCheckUtc`、`LastUpdateCheckVersion`、`LastNotifiedUpdateVersion`、`LastNotifiedUpdateUtc` |
| 通知 | `EnableDesktopNotifications` |
| LLM | `EnableLlmAssistant`、`LlmEndpoint`、`LlmModel` |
| 外部推送 | `PushChannels`（最多 12 个渠道：Id、Provider、Name、Enabled、ServerUrl、Topic、PriorityIndex、Group、CredentialSlot）、`PushPolicy`（`all` / `stopOnSuccess` / `stopOnFailure`） |
| 旧版推送兼容 | `EnableNtfyNotifications`、`NtfyServerUrl`、`NtfyTopic`、`SelectedNtfyPriorityIndex`（0–4）、`EnableBarkNotifications`、`BarkServerUrl`、`BarkGroup`；仅在 `PushChannels` 缺失时迁移为 `legacy-ntfy` / `legacy-bark` |
| 日志/历史 | `SelectedLogRetentionIndex`（0–3）、`SelectedRecentReportLimitIndex`、`RecentReports` |
| 外观 | `SelectedThemeIndex`（0–2）、`SelectedBackdropMaterial`（`Mica` / `Mica Alt` / `Acrylic`）、`SelectedBackdropIndex`（0–2，旧版兼容并双写） |
| 诗词状态 | `EnablePoetryStatus`、`PoetryServiceUrl`、`SelectedPoetryLanguageIndex`（0–1）、`SelectedPoetryGenre`（空=随机，非空为内置体裁名，见下） |

设置 JSON 仅保存非敏感值与 UI 选项索引；LLM API Key、ntfy Token、Bark 设备 Key 与推送渠道密钥不在其中。`PushChannels` 缺失时由旧 ntfy/Bark 字段生成 `legacy-ntfy` / `legacy-bark`，显式空数组表示用户已删除全部渠道；未知 provider 保留但禁用，非法条目跳过。`PushPolicy` 控制渠道之间的并发/顺序停止语义。`WriteReport` 只有一个用户入口（主页运行准备区），仍保存在本文件中并随 `DetectionRequest` 传给检测核心；设置页不再重复该开关。旧文件中的 `SelectedUpdateChannelIndex`、`UpdateFeedUrl` 与 `EnableUpdateChecks` 不再声明为设置属性；加载时检测到任一旧成员会请求一次重写，旧 `EnableUpdateChecks=false` 会映射到新的 `AutomaticUpdateChecksEnabled=false`，其余旧值不再影响检查或下载，下一次保存即删除旧成员，`SettingsVersion` 仍为 10。新增 `AutomaticUpdateChecksEnabled`、`SelectedUpdateCheckIntervalIndex`、`LastUpdateCheckUtc/Version`、`LastNotifiedUpdateVersion/Utc` 与 `WindowPlacementVersion`；窗口版本 2 保存物理位置、DIP 尺寸与 `WindowPlacementDpi`（96=100%），1 表示旧 DIP，0 表示旧物理像素。更新缓存位于同目录的 `update-cache.json`，只保存官方 API 元数据、发布说明摘要和 ETag，最多 24 小时；镜像 URL、凭据和密钥不会写入该文件。

```json
{
  "SettingsVersion": 10,
  "InputDirectory": "D:\\data\\2026-11-16",
  "OutputDirectory": "D:\\reports",
  "WriteReport": true,
  "EnableDesktopNotifications": true,
  "PushPolicy": "all",
  "PushChannels": [
    {
      "Id": "legacy-ntfy",
      "Provider": "ntfy",
      "Name": "ntfy",
      "Enabled": true,
      "ServerUrl": "https://ntfy.sh",
      "Topic": "edetection",
      "PriorityIndex": 2,
      "Group": "",
      "CredentialSlot": 0
    }
  ],
  "SelectedThemeIndex": 0,
  "SelectedBackdropMaterial": "Mica",
  "EnablePoetryStatus": false
}
```

### 诗词设置与状态

`SelectedPoetryGenre` 为空字符串时随机推荐；非空值必须是 `PoetryGenreCatalog.Genres` 中的 13 个体裁之一：`唐诗`、`五言绝句`、`七言绝句`、`五言律诗`、`七言律诗`、`乐府诗`、`宋词`、`五代词`、`元曲`、`诗经`、`论语`、`楚辞`、`四书五经`。加载与赋值时会归一化，未知值清空为随机；该属性在旧设置中缺失时使用默认空字符串，因此 `SettingsVersion` 仍为 10。

`PoetryStatusSnapshot(Text, Source, IsFallback)` 是显示快照；`PoetryFetchOutcome(Snapshot, Succeeded, StatusCode)` 供服务层区分成功、HTTP 失败与解析失败。成功快照先进入 `PoetryRefreshPolicy.Pending`，面板隐藏或设置变更后才成为 `Applied`；去重键是正文 `Text`，作者/出处不同但正文相同不会触发替换。

请求地址：

```text
{base}/api/poems/random?lang=zh-Hans|zh-Hant[&type=...]
```

- `type` 为空时省略；`唐诗` 展开为 7 个具体类型（五言/七言绝句、五言/七言律诗、五言/七言古诗、乐府诗），以多个 `type` 参数发送。
- 仅当旧路径返回 404 时，才改用 `{base}/api/v1/poems/random`；403、429、5xx 与其他错误不重试第二路径。某个 base URL 的 v1 请求成功后，服务实例会缓存该 URL，后续直接使用 v1。
- 旧路径与 v1 各有一个独立的 8 秒请求预算；最终 URL 仍必须为 HTTPS 或本机地址。

### 密钥：应用内 DPAPI 文件

`SecureCredentialService` 使用 `FileSecretVault`，文件固定在 `%LOCALAPPDATA%\E-Detection\Desktop\secrets.dat`（与 `settings.json` 同一目录，遵循 `EDETECTION_DESKTOP_SETTINGS_DIR` 覆盖）。外层 JSON 为 `{ "v": 1, "alg": "dpapi-currentuser", "data": "BASE64..." }`，`data` 是 DPAPI `CurrentUser` 加密后的资源字典；资源名如下：

| 敏感项 | 资源名 | 读取/保存 |
| --- | --- | --- |
| LLM API Key | `E-Detection.Desktop.LLM.ApiKey` 或 `.LLM.ApiKey.<slot>` | `GetLlmApiKey` / `SaveLlmApiKey` / `ClearLlmApiKey` |
| ntfy Token（旧版兼容） | `E-Detection.Desktop.Ntfy.Token` | `GetNtfyToken` / `SaveNtfyToken` / `ClearNtfyToken` |
| Bark 设备 Key（旧版兼容） | `E-Detection.Desktop.Bark.DeviceKey` | `GetBarkDeviceKey` / `SaveBarkDeviceKey` / `ClearBarkDeviceKey` |
| 推送渠道密钥 | `E-Detection.Desktop.PushChannel.<channelId>` | `GetPushChannelSecret` / `SavePushChannelSecret` / `ClearPushChannelSecret` |

`legacy-ntfy` / `legacy-bark` 渠道直接读写原 ntfy/Bark 资源，升级后无需复制密钥。删除渠道时凭据维护会清除并复查 `HasPushChannelSecret`。空字符串不保存；读取失败返回空字符串；UI 仅显示“已保存在本应用”或“尚未保存”。密钥不写入 `settings.json`、日志或诊断快照，日志只记录资源名与错误码。

写入使用临时文件 `secrets.dat.<guid>.tmp`、`Flush(true)` 与 `File.Replace`/`File.Move` 原子替换，读写锁保护进程内访问；文件上限 256 KiB、单密钥上限 16 KiB。损坏的 JSON/版本/长度会重命名为 `secrets.dat.corrupt-*` 并按空存储继续；DPAPI 不可用或跨用户解密失败抛可读错误且保留原文件。

首次启动若既无 `secrets.dat` 也无 `secrets.migrated`，会枚举旧 `PasswordVault` 中 `E-Detection.Desktop.*` 资源，批量写入并读回校验后逐条删除旧资源并写 marker；失败时保留旧资源且不写 marker，下次重试。marker 存在但文件不存在时绝不重新导入。`清除已保存的密钥` 删除整个 `secrets.dat`（保留 marker）；卸载脚本与 Inno `[UninstallDelete]` 删除 `secrets.dat`、临时/损坏文件与 marker，但保留 `settings.json`、报告和日志。

### 检测阈值：`DetectionConfigSettings`

默认路径 `%LOCALAPPDATA%\E-Detection\Desktop\detection-config.json`。首次启动且用户配置不存在时，从发布目录的 `config.json` 复制；`ConfigPath` 指向捆绑的 `config.json` 时重定向到用户配置路径。保存使用原子替换并保留上一份有效文件为 `.bak`；主文件损坏或无法解析时，加载与导入校验会回退 `.bak`，成功读取后把备份原子恢复为主文件，避免阈值静默重置。导入/导出的 `.json` 使用同一检测设置格式：导入只替换当前编辑值，不改变 `ConfigPath`（空路径回退默认用户配置），校验后立即写入活动检测设置；导出先 flush 自动保存，再读取已保存值写副本，不改变活动路径。旧文件中的 `current` 布尔键仍会展开为电流过载/不平衡开关。检测设置文件本身不带 `SettingsVersion`；应用偏好的 `SettingsVersion` 保持 10。

| 属性 | 配置键 | 默认值 | 归一化范围/说明 |
| --- | --- | --- | --- |
| `VoltageMinThreshold` | `V_MIN_THRESHOLD` | `353.0` | 0–1000；不得高于上限。 |
| `VoltageMaxThreshold` | `V_MAX_THRESHOLD` | `430.0` | 0–1000；不得低于下限。 |
| `VoltageImbalanceThreshold` | `V_IMBALANCE_THRESHOLD` | `0.02` | 0.001–1。 |
| `CurrentMaxThreshold` | `I_MAX_THRESHOLD` | `1000.0` | 0–100000。 |
| `CurrentUnbalanceMaxThreshold` | `I_UNBALANCE_MAX_THRESHOLD` | `0.15` | 0–1。 |
| `CurrentActiveMinThreshold` | `I_MIN_ACTIVE_THRESHOLD` | `1.0` | 0.001–100000。 |
| `ActivePowerMinThreshold` | `P_ACTIVE_MIN_THRESHOLD` | `0.0` | 有限数值。 |
| `PowerFactorMinThreshold` | `PF_MIN_THRESHOLD` | `0.90` | 0–1。 |
| `TemperatureMinThreshold` | `T_MIN_THRESHOLD` | `0.0` | -50–200；不得高于上限。 |
| `TemperatureMaxThreshold` | `T_MAX_THRESHOLD` | `70.0` | -50–200；不得低于下限。 |
| `FreezeCountThreshold` | `FREEZE_COUNT_THRESHOLD` | `3` | 1–1000；保存时四舍五入为整数。 |
| `FreezeStdThreshold` | `FREEZE_STD_THRESHOLD` | `0.01` | 0–1。 |
| `CurrentOverloadEnabled` | `current_overload` | `true` | 电流过载规则开关。 |
| `CurrentUnbalanceEnabled` | `current_unbalance` | `false` | 电流不平衡规则开关。 |
| `PowerFactorEnabled` | `power_factor` | `false` | 功率因数规则开关。 |
| `DetailOutputEnabled` | `detail_output` | `false` | 详细异常文本开关。 |

兼容旧键 `current`：布尔值会同时设置 `CurrentOverloadEnabled` 与 `CurrentUnbalanceEnabled`。非有限数值、无法解析的值或缺失键回退默认值；下限高于上限时发出 `error`，不静默交换。迁移（`<6`、`<8`）补全 ntfy、更新源与诗词默认值，但不主动开启诗词状态。

## 报告工作簿

生成器直接写 OpenXML 包（ZIP + XML），不依赖第三方 Excel 库。工作簿固定包含 6 个工作表：`报告摘要`、`设备日检`、`异常明细`、`设备汇总`、`运行数据`、`检测说明`；没有合并单元格、空行、空列或整行红绿状态。

### `报告摘要`

两列表（项目 / 内容），包含：报告编号、报告文件名、生成时间、检测耗时、脱敏输入根目录、扫描/有效处理/正常/异常/跳过文件数、设备总数/设备日数、异常设备数、异常记录数、异常明细条数、日期范围、总体结论、方法/规则版本、阈值摘要、规则开关、声明与限制、编制/审核/批准空栏与报告结束标识。有效处理 = 正常文件 + 异常文件。

### `设备日检`

| 列 | 表头 | 值 |
| --- | --- | --- |
| A | `设备` | rawId 优先，显式别名才写 `4号变压器（1TM4）`。 |
| B | `日期` | 真实 Excel 日期序列，`numFmtId=164`（`yyyy-mm-dd`）；未知日期写 `日期未知`。 |
| C | `结论` | `故障` 或 `正常`。 |
| D | `异常摘要` | 正常固定 `—`；故障为 `等级｜异常类型（测点）；...`。 |
| E | `设备标识` | 原始设备标识，`1TM1` 与 `1TM2` 可区分。 |
| F | `业务位置` | `LocationDisplayFormatter` 生成的输入目录叶名/相对子目录/设备位置。 |
| G | `最高等级` | `▲ 高`、`◆ 中`、`○ 低` 或 `—`。 |
| H | `异常项数` | 设备日异常项数，正常为 0。 |
| I | `异常时间范围` | 如 `07:00–23:00`，无时间为 `—`。 |
| J | `数据质量` | `正常`、`异常` 或 `数据不完整`。 |
| K | `关键指标` | 各关键测点的 min/avg/max 与单位。 |
| L | `来源文件` | 合并到该设备日的相对路径。 |

冻结 `D2`（A–C 与首行），自动筛选 `A1:L{last}`，列宽 A 14 / B 12 / C 10 / D 60 / E 12 / F 30 / G 10 / H 9 / I 18 / J 12 / K 46 / L 42，表头 `#262626` 白字、斑马 `#F7F7F7`。

### `异常明细`

前六列与工作台一致：`等级`、`设备`、`时间`、`异常`、`异常值`、`建议`；追加 `设备标识`、`业务位置`、`问题类型`、`详情`、`实际值`、`阈值下限`、`阈值上限`、`单位`、`判定依据`、`来源文件`、`源行号`。异常值/实际值可映射时使用浅黄 `#FFF1CC`；判定依据写出 `超上限`/`超下限`。无法映射真实阈值/单位时写 `—` 或 `源单位`，不编造工程单位。

### `设备汇总`

列：`位置`、`设备标识`、`名称`、`状态`、`设备日数`、`异常/正常日数`、`异常记录数`、`主要异常类型`、`最高等级`、`首末异常时间`、`P1/P2/P3`、`来源`、`建议`。状态使用 `✓ 正常`、`▲ 异常·高`、`◆ 异常·中`、`○ 异常·低`，只给状态单元格着色。

### `运行数据`

长表：`设备`、`日期`、`指标`、`单位`、`最小值`、`平均值`、`最大值`、`样本数`、`无效数`、`缺失数`、`阈值下限`、`阈值上限`、`超限数`、`判定`、`来源文件`，来自设备日行已聚合的指标，不重新读取 CSV。

### 打印、样式与发布安全

- 正文 Microsoft YaHei 11pt；标题 20pt；章节 12pt；注释 9pt；正文 `#1A1A1A`；弱化 `#595959`。
- 摘要与检测说明 A4 纵向；设备日检 A4 横向；异常明细/设备汇总/运行数据 A3 横向；所有表 `pageSetUpPr fitToPage=1` 且 `fitToWidth=1 fitToHeight=0`。
- 页眉包含报告编号，页脚包含“第 &P 页 / 共 &N 页”；4 张数据表通过 `_xlnm.Print_Titles` 重复首行。
- 隐藏网格线；无公式、图片、宏或外链；`docProps/core.xml` 与 `docProps/app.xml` 写入标题、应用与工作表目录。
- 临时文件名为 `.{reportName}.{guid}.tmp`，校验后 `File.Move` 到最终名；失败删除临时文件。
- `ProfessionalReportArchiveValidator` 按数据集契约校验：6 张表名/表头/列数/行数、冻结/筛选、打印设置、definedNames、无合并/公式/外链、无空行空列、样式填充、文档属性与报告编号页眉。
- 文本单元格做 XML 转义；以 `= + - @` 开头的文本加前导单引号；XML 1.0 非法控制字符丢弃，合法代理对保留。

## 规则管线数据模型

行级规则在 `EDetection.NativeCore/Detection/` 内完成，输入为后端解析的行上下文，输出为异常类型字符串列表；`NativeDetectionBackendService` 仅把结果转为 `NativeRowAnalysis`、`ReportDetailPreview` 和报告行。

### `DetectionRowContext`

| 属性 | 类型 | 说明 |
| --- | --- | --- |
| `VoltageValues` | `IReadOnlyDictionary<string,double>` | 键为 `Uab` / `Ubc` / `Uca`。 |
| `CurrentValues` | `IReadOnlyDictionary<string,double>` | 键为 `Ia` / `Ib` / `Ic`。 |
| `ActivePowerValues` | `IReadOnlyDictionary<string,double>` | 键为 `有功功率`。 |
| `PowerFactorValues` | `IReadOnlyDictionary<string,double>` | 键为 `功率因数`。 |
| `TemperatureValues` | `IReadOnlyDictionary<string,double>` | 键为 `A相温度` / `B相温度` / `C相温度`。 |
| `VoltageColumnCount` | `int` | 文件发现的电压列组数，含空单元格；判断全零行时要求 `VoltageValues.Count == VoltageColumnCount`。 |

- 字典仅含本行存在、可解析且未被 `-1` / `2867.2` 规则剔除的测点；重复表头先按列组取平均。
- 缺失相不进入字典，不会误判为全零行；全零行要求至少 2 个电压列，且所有已发现电压 `< 1.0`。
- 行规则彼此独立；仅冻结/恒定检测读取整列序列。

### `DetectionRuleOptions`

`DetectionRuleOptions` 是运行期记录，不参与 JSON 序列化。`NativeDetectionBackendService.RuleOptions.cs` 的 `ToRuleOptions` 把已校验的 `NativeDetectionConfig` 逐字段映射；管线不重新校验或交换上下限。

| 属性 | 默认值 | 说明 |
| --- | --- | --- |
| `VoltageMinThreshold` | `353.0` | 相电压过低阈值。 |
| `VoltageMaxThreshold` | `430.0` | 相电压过高阈值。 |
| `VoltageImbalanceThreshold` | `0.02` | 相电压偏离均值的比例阈值。 |
| `CurrentMaxThreshold` | `1000.0` | 相电流过载阈值。 |
| `CurrentUnbalanceMaxThreshold` | `0.15` | 电流不平衡比例阈值。 |
| `CurrentActiveMinThreshold` | `1.0` | 判定“电流活跃”的最小相电流。 |
| `ActivePowerMinThreshold` | `0.0` | 有功功率下限。 |
| `PowerFactorMinThreshold` | `0.90` | 功率因数下限。 |
| `TemperatureMinThreshold` | `0.0` | 相温度下限。 |
| `TemperatureMaxThreshold` | `70.0` | 相温度上限。 |
| `CurrentOverloadEnabled` | `true` | 电流过载规则开关。 |
| `CurrentUnbalanceEnabled` | `false` | 电流不平衡规则开关。 |
| `PowerFactorEnabled` | `false` | 功率因数规则开关。 |
| `DetailOutputEnabled` | `false` | 输出相别/数值详情；关闭时使用通用标签。 |
| `FreezeCountThreshold` | `3` | 连续平坦点数量。 |
| `FreezeStdThreshold` | `0.01` | 相邻点差值小于该值视为平坦。 |

### 规则契约与输出字符串

`IDetectionRowRule.Evaluate(context, options, issueTypes)` 只追加异常类型字符串。`DetectionRowRulePipeline.Default` 固定按 **电压 → 电流 → 有功功率 → 功率因数 → 温度** 执行；构造器可注入自定义规则，但生产入口始终使用 `Default`。

| 规则 | 触发摘要 | `detail_output=true` | `detail_output=false` |
| --- | --- | --- | --- |
| 全零行 | 至少 2 个电压列，所有已发现电压列 `< 1.0` | 不产生电压类异常 | 同左。 |
| PT 接线异常 | 三相电压齐全、均值 `> 30`、中位数非 0；某相偏离中位数 `> 30%`，其余相最大偏离 `< 15%` | `A相电压疑似PT接线异常(偏差xx.x%)` | `疑似PT接线异常`。 |
| 相电压不平衡 | 至少 2 个电压值、均值 `> 30`、非全零、无 PT 异常；某相偏离均值 `> V_IMBALANCE_THRESHOLD` | `A相电压电压不平衡:380.0:偏差0.053` | `相电压不平衡`（整行一条）。 |
| 电压过低/过高 | 非全零行，任一相电压超出上下限 | `A相电压过低` / `A相电压过高`（逐相） | `电压异常`（每个超限值一条）。 |
| 电流过大 | `CurrentOverloadEnabled` 且任一相电流 `> I_MAX_THRESHOLD` | `A相电流过大`（逐相） | `电流过大`（每个超限相一条）。 |
| 电流不平衡 | `CurrentUnbalanceEnabled`、至少 2 个电流值且均值非 0；`(max-min)/mean > I_UNBALANCE_MAX_THRESHOLD` | `电流不平衡` | 同左。 |
| CT 极性异常 | 有功功率存在、电流活跃、有功功率 `< 0` | `CT极性异常` | 同左。 |
| 有功功率异常 | 有功功率存在、电流活跃、有功功率 `< P_ACTIVE_MIN_THRESHOLD` 且非负 | `有功功率异常` | 同左。 |
| 功率因数过低 | `PowerFactorEnabled`、电流活跃、功率因数 `< PF_MIN_THRESHOLD` | `功率因数过低` | 同左。 |
| 温度异常 | 相温度 `< T_MIN_THRESHOLD` 或 `> T_MAX_THRESHOLD` | `A相温度过高` / `A相温度过低`（逐相） | `温度异常`（每个超限相一条）。 |
| 数据冻结 | 核心列中至少 2 列连续平坦，且不是待机行 | `数据冻结` | 同左。 |
| 数据恒定 | 无功功率或功率因数列出现连续平坦段 | `数据恒定` | 同左。 |

“电流活跃”指任一相电流 `>= CurrentActiveMinThreshold`。待机行要求至少一个电流列、所有电流列 `< CurrentActiveMinThreshold`、所有电压列在 `[VoltageMinThreshold, VoltageMaxThreshold]` 内；无电流列不按待机处理。

### `FreezeDetectionRow` 与 `FreezeRowDetector`

| 成员 | 说明 |
| --- | --- |
| `FreezeDetectionRow.CoreValues` | 冻结检测的核心测点：`Uab` / `Ubc` / `Uca` / `Ia` / `Ib` / `Ic` / `有功功率`。 |
| `FreezeDetectionRow.AuxValues` | 恒定检测的辅助测点：`无功功率` / `功率因数`。 |
| `FreezeRowDetector.Detect(rows, options, cancellationToken)` | 返回与输入行等长的 `IReadOnlyList<IReadOnlyList<string>>`；每行只包含该行命中的 `数据冻结` / `数据恒定`。 |

- 先检查辅助列：全零列跳过；否则对连续差 `< FreezeStdThreshold`、长度达到 `FreezeCountThreshold` 的平坦段逐行标记 `数据恒定`。
- 再检查核心列：至少 2 个核心列同处平坦段，且该行不是待机行，才追加 `数据冻结`。
- 当前或前一样本缺失时按平坦处理，保持 pandas `fillna(0)` 语义；全零列不触发冻结。
- `Detect` 在辅助列、核心列、滑窗和输出行检查 `CancellationToken`；空输入返回空列表。

### 进入报告输出

```text
DetectionRowRulePipeline.Evaluate → rowTypes
  └─ FreezeRowDetector.Detect 追加冻结/恒定
      ├─ 仅冻结/恒定类型 → 整行跳过，不生成 ReportDetailPreview
      └─ OrderBy(IssueRuleOrder)
          ├─ detail_output=false：紧凑类型/详情/异常值 → 1 条 ReportDetailPreview
          └─ detail_output=true：按类型展开多条 ReportDetailPreview
                └─ ReportValues（同一行测点）→ 设备日报异常摘要与异常明细
```

- `IssueRuleOrder` 只影响结构化明细与摘要顺序：电压/PT → 电流过大 → 电流不平衡 → 冻结/恒定 → CT/有功 → 功率因数 → 温度。
- `ReportValues` 由同一行的电压、电流、有功、功率因数、温度与 `无功功率` 构建，供明细行、`ReportDetailPreview` 和工作簿使用。
- 设备离线与传感器故障在行规则后统一判定：离线文件追加高等级“设备离线(列名...)”，异常计数为 `1 + 传感器故障数`。

## 异常、严重等级与传感器模型

### 规则

检测规则见[规则管线数据模型](#规则管线数据模型)；文件级规则如下：

| 规则族 | 触发条件 | 类型/状态 |
| --- | --- | --- |
| 设备离线 | 关键列无效观测比例 `> 0.5` | `设备离线(Uab,...)`。 |
| 传感器故障 | 相温度平均值为 `2867.2` | `传感器故障(A相温度:2867.2°C,共N点)`。 |
| 传感器未配置 | 列存在且有观测单元格，但无任何非零有效值 | 传感器状态“未配置”；不单独生成异常明细。 |

### 严重等级与优先级

| 条件 | 严重等级 | 设备优先级 |
| --- | --- | --- |
| 类型包含 `设备离线`、`PT接线异常`、`CT`、`CT极性异常` | 高 | `P1` |
| 冻结/恒定/缺失类（`数据冻结`、`数据恒定`、`传感器缺失`、`恒定`、`缺失`） | 低 | `P3` |
| 其他（电压、电流、功率、功率因数、温度、传感器故障等） | 中 | `P2` |

设备最高等级取该设备所有明细的最高值，`P1` 优先展示。明细按高→中→低排序；`report_summary` 的高风险设备只取最高等级为“高”的前 10 个。

### 传感器状态

每个处理过的文件产生一行 `NativeSensorStatusRow`：

| 字段 | 说明 |
| --- | --- |
| `SourceFile` / `RelativePath` / `Building` / `Transformer` | 文件与位置。 |
| `IsOffline` | 关键列无效观测比例 `> 0.5`。 |
| `SensorFaults` | 相温度平均值为 `2867.2` 的列名列表。 |
| `SensorMissing` | 有观测但无非零有效值的列名列表。 |
| `Status` | 离线 → `离线`；有故障/未配置 → `异常`；否则 `正常`。跳过文件不生成传感器状态行。 |
| `Reason` | 离线比例、故障计数、未配置列名的中文说明。 |

## 运行状态与生命周期

| 状态 | 触发 | 表现 |
| --- | --- | --- |
| 空闲 | 启动/复位 | `IsRunning=false`，进度 0，可开始。 |
| 运行中 | `run_started` / `file_progress` | 状态文本、当前文件、进度、任务栏进度、遥测更新。 |
| 完成 | `run_completed` | 进度 100，摘要、日志、通知、最近报告。 |
| 失败 | `error` 或退出码非 0/未处理异常 | 状态“检测失败”，错误日志与通知，任务栏错误。 |
| 取消 | 二次确认后 `CancellationToken` | 状态“检测已取消”，任务栏暂停，不再发完成通知。 |

`RunStateService` 生成运行汇总与报告摘要，`RunTelemetryService` 维护耗时、当前文件、处理速率与运行阶段，`ReportHistoryService` 在 `report_written` 或汇总时更新最近报告，`RunEventService` 映射运行事件与 UI 动作。
