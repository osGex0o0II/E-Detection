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
        └─ NativeSensorStatusRow（文件级传感器状态，含跳过行）
              └─ ReportSensorOverview（传感器总览）
                    └─ DetectionBackendEvent（事件流）
                          └─ .xlsx 工作簿（六张基础表和按需生成的高压回路趋势表）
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
- 文件名含“高压”的文件单独解析回路，计入 `skipped_files` 表示跳过变压器规则。高压数据核对结果进入检测概览。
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
- 按引号状态拼接完整逻辑记录。引号未闭合、非统计行列数不匹配或无采样记录时跳过该文件。
- 时间列取第一个包含“时间”“时刻”“Date”或“Time”的表头；找不到时使用第 0 列仅作行标签，但不会启用统计尾行检测。
- 统计尾行只匹配整个时间单元格等于以下标签之一（忽略大小写，允许末尾冒号）：`最大值`、`最小值`、`平均值`、`合计`、`总计`、`Total`、`Max`、`Min`、`Maximum`、`Minimum`、`Average`、`Avg`、`Sum`。仅丢弃该行，不截断后续数据。

### 表头归一化

`NormalizeColumnName` 先剥离末尾单位注释，再匹配相别 token 或中文列名：

| 归一化列 | 识别来源（示例） |
| --- | --- |
| `Uab` | `Uab`、`A相电压`、`电压A相` |
| `Ubc` | `Ubc`、`B相电压`、`电压B相` |
| `Uca` | `Uca`、`C相电压`、`电压C相` |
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
- 两个物理列映射到同一规则测点时跳过文件，完全同名也按歧义处理。需要单位换算的已识别列先跳过。
- `FREEZE_CONSTANT_SCOPE` 的 1/3 线电压范围不复用 `Ua/Ub/Uc`、`A相电压` 等别名：只有原始表头明确包含 `Uab/Ubc/Uca` 的列才进入严格线电压字典，220V 相电压不会被当成 380V 线电压参与恒定。

### 无效值

电压、电流和温度按以下约定处理无效测量。

- 数值 `-1`（容差 `1e-6`）。
- 三组线电压和三相电流按幅值处理，负数不计入有效采样。温度仍允许非占位符的负值。
- 数值 `2867.2`（容差 `1e-6`）。
- 空白、缺失、无法解析、`NaN`、`+Infinity`、`-Infinity`。

`TryParseDouble` 要求 `double.IsFinite`。有功、无功按有符号值读取，功率因数保留 [-1, 1]。温度 2867.2 另记故障。

设备离线判定：

```text
无效观测数 / (数据行数 × 关键列组数) > 0.5
  → 设备离线
```

关键列组仅含电压与电流（`Uab/Ubc/Uca`、`Ia/Ib/Ic`）。离线文件追加一条高等级“设备离线(列名...)”明细，文件异常计数取最终明细条数，包含有效采样产生的异常。

### 位置与日期

| 字段 | 规则 |
| --- | --- |
| `Building` | 相对路径的第一段；文件直接在输入根目录时使用 `根目录`。 |
| `Transformer` | 文件名中第一个匹配 `(\d+TM[a-zA-Z]*\d*\|充电桩)` 的值；没有匹配时使用文件名去掉扩展名。 |
| `DevicePath` | 相对路径去掉文件名后的目录部分；没有目录、绝对路径、包含 `..` 或只有文件名时使用 `根目录`。 |
| `Date` | 文件名中最后一个合法日期（支持 `yyyyMMdd`、`yyyy-MM-dd`、`yyyy_MM_dd`、`yyyy/M/d`、`yyyy.MM.dd`、`yyyy年M月d日`，仅接受可解析的合法日期，8 位非法序列号不剥离）；文件名没有时取输入根目录路径中的最后一个合法日期；仍没有则为 `日期未知`。日报按此日期聚合，文件内跨午夜不拆分。 |
| `Time` | 每行时间列；用于异常明细展示与区间分组，经 `TimeDisplayFormatter` 归一化（纯小时、`H:mm[:ss]`、`8时`/`8点`/`8时30分`、完整日期时间等）；无法解析时保留原始文本。设备日报不按时间拆分设备日。 |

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
| `ReportFileNameTemplate` | `string?` | 否 | 报告文件名模板；为空或空白时使用默认 `电气异常报告_{date}_{time}`；支持 `{date}`/`{time}`/`{datetime}`/`{duration}` 等占位符。`WriteReport=true` 时按最大 `{duration}` 与输出目录最长路径预检，非法模板在开始前返回错误；写入使用短临时文件并处理并发重名。 |

## 运行事件

`DetectionBackendEvent` 是检测核心与 UI 的唯一事件契约，JSON 属性名使用 snake_case。

### 上下文与状态字段

| 属性 | JSON 名 | 类型 | 说明 |
| --- | --- | --- | --- |
| `EventName` | `event` | `string` | `run_started`、`file_result`、`file_progress`、`report_summary`、`report_written`、`run_completed`、`error`。 |
| `GeneratedAt` | `generated_at` | `string?` | 后端在枚举 CSV 后、分析前捕获的本地时间 `yyyy-MM-dd HH:mm:ss`；用于运行事件与工作簿生成时间，UI 完成时间与 `RecentReport.CompletedAt` 由 UI 收到 `run_completed` 时单独捕获。 |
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
| `AnomalyRecords` | `anomaly_records` | `int?` | 异常记录数；`detail_output=true` 时按展开后的明细条数计数，与 `report_summary`、设备汇总和分类统计口径一致。 |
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
| `Date` | `date` | `string?` | 文件名中最后一个合法日期（`yyyyMMdd`、`yyyy-MM-dd`、`yyyy_MM_dd`、`yyyy/M/d`、`yyyy.MM.dd`、`yyyy年M月d日`），其次输入根目录日期；仅接受可解析的合法日期；仍无则为 `日期未知`。 |
| `Time` | `time` | `string?` | 原始时间列（经 `TimeDisplayFormatter` 归一显示，如 `8时`、`8时30分`、`8:30`；数字由 `FlexibleStringJsonConverter` 转成字符串；未知日期但可解析时间仍显示时间，无法解析保留原文）。 |
| `Severity` | `severity` | `string?` | `高`、`中`、`低`。 |
| `IssueType` | `issue_type` | `string?` | 归一化异常类型。 |
| `IssueDetail` | `issue_detail` | `string?` | 详细描述；可能包含相别、数值或偏差。 |
| `IssueValue` | `issue_value` | `string?` | 关联测点值文本。 |
| `RecommendedAction` | `recommended_action` | `string?` | 建议处置。 |
| `ReportValues` | —（`JsonIgnore`） | `Dictionary<string,double>` | 报告用测点值，不进入事件 JSON。 |
| `ConstantColumns` | —（`JsonIgnore`） | `IReadOnlyList<string>` | 该行 `数据恒定` 实际命中的测点列（线电压/无功/功率因数），供报告高亮按 scope 适配。 |

只读属性：`LocationText`（完整规范化业务位置 `-` 设备 rawId，如 `数据中心 - 1TM4`；旧数据 `BusinessLocation` 为空时回退非 `根目录` 的 `Building`，否则只显示设备）、`TimeText`（日期+归一化时间或来源文件）、`IssueText`（去重合并后的类型 · 详情，保留相别/数值/测点，不改分组/次数）、`ValueText`（空值显示 `-`）；`Matches(query, severity, issueType)` 用于 UI 搜索与筛选，`ToClipboardText()` 生成多行文本。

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
| `Building` | `building` | 业务位置；`根目录` 文件回退为 `根目录`。 |
| `DevicePath` | `device_path` | 相对子目录；顶层文件为 `根目录`，不重复业务位置。 |
| `Transformer` | `transformer` | 变压器 rawId（文件无编号时为文件名主干）。 |
| `BusinessLocation` | `business_location` | 工作台与报告共用的业务位置文本。 |
| `AnomalyRecords` | `anomaly_records` | 该设备明细条数。 |
| `MainIssueTypes` | `main_issue_types` | 前 5 个问题类型及计数，`；` 分隔。 |
| `HighestSeverity` | `highest_severity` | `高`、`中`、`低`。 |
| `Priority` | `priority` | `P1`（高）、`P2`（中）、`P3`（低）。 |

设备按 `P1 → P2 → P3` 排序，同优先级按异常数降序。`Title` 为业务位置与设备 rawId（如 `数据中心 - 1TM4`），`Subtitle` 为 `优先级 · 最高等级 · 条数`；不再显示原生 `根目录` 或完整路径。工作台设备列表与工作簿 `设备汇总` 共用完整规范化业务位置 + 设备身份（`DeviceIdentity`：编号变压器保留完整相对目录/文件名前缀，未知设备为去日期 stem + 完整目录；旧 JSON 的 `BusinessLocation` 为空时回退非 `根目录` 的 `Building`，否则只显示 rawId），设备数、汇总行与首末时间是同一份数据。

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
- `RecentReport` 保存报告历史：路径与时间（`Path`、`CreatedAt`、`CompletedAt`，后者优先取自 UI 收到 `run_completed` 时捕获的一次本地完成时间；输入与输出目录）、统计结果（文件、异常、跳过计数、耗时、设备数、高风险设备与主要异常类型）、展示数据（传感器总览、明细预览、`DetailPreviewCount`）及计算属性（`IsLatest`、文件名、`DetectionTimeText`（`CompletedAt` 合法时优先，否则回退合法 `CreatedAt`，非法值显示“检测时间未知”，格式 `yyyy-MM-dd HH:mm`）、`RunMetaText`（复用 `RunDurationFormatter`：小于 1 秒显示毫秒，如 `800毫秒`；`<=0`/非有限值省略；≥1 秒按秒/分/时规则显示）与状态文本）。
- `ReportHistoryService` 按路径去重、插入到最前、按最近报告上限裁剪，并重新标记 `IsLatest`。

## 设置模型

### `AppSettings`

默认路径 `%LOCALAPPDATA%\E-Detection\Desktop\settings.json`，可用 `EDETECTION_DESKTOP_SETTINGS_DIR` 覆盖目录。设置经临时文件 + `File.Replace`/`File.Move` 原子写入；当前 `SettingsVersion = 10`。

| 分组 | 字段 |
| --- | --- |
| 运行 | `InputDirectory`、`OutputDirectory`、`ConfigPath`、`WriteReport`、`ReportFileNameTemplate`（默认 `电气异常报告_{date}_{time}`；支持 `{report_type}`/`{date}`/`{time}`/`{datetime}`/`{duration}` 与 `{{`/`}}` 转义；加载时空/非法回退默认并重写） |
| 窗口/托盘 | `CloseToTrayOnClose`、`StartMinimizedToTray`、`AutoStartOnSignIn`、`WindowLeft`、`WindowTop`、`WindowWidth`、`WindowHeight`、`WindowPlacementVersion`（2=物理位置+DIP 尺寸+DPI，1=旧 DIP，0=旧物理像素）、`WindowPlacementDpi`、`IsWindowMaximized` |
| 更新 | `AutomaticUpdateChecksEnabled`、`SelectedUpdateCheckIntervalIndex`（0=24h、1=3 天、2=7 天）、`LastUpdateCheckUtc`、`LastUpdateCheckVersion`、`LastNotifiedUpdateVersion`、`LastNotifiedUpdateUtc` |
| 通知 | `EnableDesktopNotifications` |
| 外部推送 | `PushChannels`（最多 12 个渠道：Id、Provider、Name、Enabled、ServerUrl、Topic、PriorityIndex、Group、CredentialSlot）、`PushPolicy`（`all` / `stopOnSuccess` / `stopOnFailure`） |
| 旧版推送兼容 | `EnableNtfyNotifications`、`NtfyServerUrl`、`NtfyTopic`、`SelectedNtfyPriorityIndex`（0–4）、`EnableBarkNotifications`、`BarkServerUrl`、`BarkGroup`；仅在 `PushChannels` 缺失时迁移为 `legacy-ntfy` / `legacy-bark` |
| 日志/历史 | `SelectedLogRetentionIndex`（0–3）、`SelectedRecentReportLimitIndex`、`RecentReports` |
| 外观 | `SelectedThemeIndex`（0–2）、`SelectedBackdropMaterial`（`Mica` / `Mica Alt` / `Acrylic`）、`SelectedBackdropIndex`（0–2，旧版兼容并双写） |
| 诗词状态 | `EnablePoetryStatus`、`PoetryServiceUrl`、`SelectedPoetryLanguageIndex`（0–1）、`SelectedPoetryGenre`（空=随机，非空为内置体裁名，见下） |

设置 JSON 仅保存非敏感值与 UI 选项索引；ntfy Token、Bark 设备 Key 与推送渠道密钥不在其中。`PushChannels` 缺失时由旧 ntfy/Bark 字段生成 `legacy-ntfy` / `legacy-bark`，显式空数组表示用户已删除全部渠道；未知 provider 保留但禁用，非法条目跳过。`PushPolicy` 控制渠道之间的并发/顺序停止语义。`WriteReport` 只有一个用户入口（主页运行准备区），仍保存在本文件中并随 `DetectionRequest` 传给检测核心；设置页不再重复该开关。旧文件中的 `SelectedUpdateChannelIndex`、`UpdateFeedUrl` 与 `EnableUpdateChecks` 不再声明为设置属性；加载时检测到任一旧成员会请求一次重写，旧 `EnableUpdateChecks=false` 会映射到新的 `AutomaticUpdateChecksEnabled=false`，其余旧值不再影响检查或下载，下一次保存即删除旧成员，`SettingsVersion` 仍为 10。旧文件中的 `EnableLlmAssistant`、`LlmEndpoint`、`LlmModel` 也不再声明，加载时按未知成员忽略，下一次保存即丢弃；旧密钥库中的 `E-Detection.Desktop.LLM.ApiKey*` 遗留资源在 `FileSecretVault` 加载时清理，旧 Credential Locker 中的 LLM 条目由 `LegacyCredentialMigrator` 重新枚举后删除且不导入，推送渠道的 ntfy/Bark/PushChannel 凭据与迁移 marker 完整保留。`SettingsVersion` 仍为 10。新增 `AutomaticUpdateChecksEnabled`、`SelectedUpdateCheckIntervalIndex`、`LastUpdateCheckUtc/Version`、`LastNotifiedUpdateVersion/Utc` 与 `WindowPlacementVersion`；窗口版本 2 保存物理位置、DIP 尺寸与 `WindowPlacementDpi`（96=100%），1 表示旧 DIP，0 表示旧物理像素。更新缓存位于同目录的 `update-cache.json`，只保存官方 API 元数据、发布说明摘要和 ETag，最多 24 小时；镜像 URL、凭据和密钥不会写入该文件。

```json
{
  "SettingsVersion": 10,
  "InputDirectory": "D:\\data\\2026-11-16",
  "OutputDirectory": "D:\\reports",
  "WriteReport": true,
  "ReportFileNameTemplate": "电气异常报告_{date}_{time}",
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
| ntfy Token（旧版兼容） | `E-Detection.Desktop.Ntfy.Token` | `GetNtfyToken` / `SaveNtfyToken` / `ClearNtfyToken` |
| Bark 设备 Key（旧版兼容） | `E-Detection.Desktop.Bark.DeviceKey` | `GetBarkDeviceKey` / `SaveBarkDeviceKey` / `ClearBarkDeviceKey` |
| 推送渠道密钥 | `E-Detection.Desktop.PushChannel.<channelId>` | `GetPushChannelSecret` / `SavePushChannelSecret` / `ClearPushChannelSecret` |

`legacy-ntfy` / `legacy-bark` 渠道直接读写原 ntfy/Bark 资源，升级后无需复制密钥。删除渠道时凭据维护会清除并复查 `HasPushChannelSecret`。空字符串不保存；读取失败返回空字符串；UI 仅显示“已保存在本应用”或“尚未保存”。密钥不写入 `settings.json`、日志或诊断快照，日志只记录资源名与错误码。

写入使用临时文件 `secrets.dat.<guid>.tmp`、`Flush(true)` 与 `File.Replace`/`File.Move` 原子替换，读写锁保护进程内访问；文件上限 256 KiB、单密钥上限 16 KiB。损坏的 JSON/版本/长度会重命名为 `secrets.dat.corrupt-*` 并按空存储继续；DPAPI 不可用或跨用户解密失败抛可读错误且保留原文件。

首次启动若既无 `secrets.dat` 也无 `secrets.migrated`，会枚举旧 `PasswordVault` 中的推送渠道、ntfy 与 Bark 资源，批量写入并读回校验后逐条删除旧资源并写 marker；失败时保留旧资源且不写 marker，下次重试。marker 存在但文件不存在时绝不重新导入。`清除已保存的密钥` 删除整个 `secrets.dat`（保留 marker）；Inno `[UninstallDelete]` 删除 `secrets.dat`、临时/损坏文件与 marker，但保留 `settings.json`、报告和日志。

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
| `FreezeConstantScope` | `FREEZE_CONSTANT_SCOPE` | `1` | 0–3 整数：0 关闭、1 仅线电压 `Uab/Ubc/Uca`、2 仅无功功率/功率因数、3 全部；缺键回退 1，检测执行及严格导入均拒绝越界或非整数。 |
| `CurrentOverloadEnabled` | `current_overload` | `true` | 电流过载规则开关。 |
| `CurrentUnbalanceEnabled` | `current_unbalance` | `false` | 电流不平衡规则开关。 |
| `PowerFactorEnabled` | `power_factor` | `false` | 功率因数规则开关。 |
| `DetailOutputEnabled` | `detail_output` | `false` | 详细异常文本开关。 |

兼容旧键 `current`：布尔值会同时设置 `CurrentOverloadEnabled` 与 `CurrentUnbalanceEnabled`。非有限数值、无法解析的值或缺失键回退默认值；下限高于上限时发出 `error`，不静默交换。迁移（`<6`、`<8`）补全 ntfy、更新源与诗词默认值，但不主动开启诗词状态。

## 报告工作簿

生成器直接写 OpenXML 包（ZIP + XML），不依赖第三方 Excel 库。工作表名称固定，顺序不可交换：

| 序号 | 工作表 | 用途 |
| --- | --- | --- |
| 1 | `检测概览` | 运行指标与高风险设备。 |
| 2 | `异常明细` | 全部可报告异常及测点值。 |
| 3 | `设备汇总` | 按完整规范化业务位置 + 设备身份（`DeviceIdentity`）聚合设备。 |
| 4 | `异常分类统计` | 按问题类型、建筑、变压器计数。 |
| 5 | `传感器状态` | 每个文件的离线、故障、未配置、跳过状态。 |
| 6 | `检测配置` | 实际阈值、规则开关与运行信息。 |
| 7 | 高压回路趋势 | 有可用回路时追加，按日期统计异常小时占比及变化。 |

### `检测概览`

两列表头 `指标` / `值`，依次写入：

`输入目录`、`输出目录`、`文件总数`、`已处理文件`、`正常文件`、`异常文件`、`异常记录`、`跳过文件`、`生成时间`，随后空行，再写 `高风险设备` / `异常记录数`，每个设备一行为 `建筑 / 变压器 (设备路径)` 与异常记录数。目录只写输入/输出目录的叶名，不写盘符或 UNC 路径。

### `异常明细`

固定 23 列：

| 序号 | 列 | 来源 |
| --- | --- | --- |
| 1 | `建筑` | `LocationDisplayFormatter.FormatBusinessLocation`，空回退 `根目录` |
| 2 | `相对路径` | `LocationDisplayFormatter.FormatRelativeDirectory`，空回退 `根目录` |
| 3 | `变压器` | `Transformer` |
| 4 | `来源文件` | `SourceFile` |
| 5 | `日期` | `Date` |
| 6 | `时间` | `TimeDisplayFormatter.Format(Time)`，如 `07:00` |
| 7 | `严重等级` | `Severity` |
| 8 | `异常类型` | `IssueType` |
| 9 | `异常详情` | `IssueDetail` |
| 10 | `异常值` | `IssueValue` |
| 11 | `Uab` | `ReportValues["Uab"]` |
| 12 | `Ubc` | `ReportValues["Ubc"]` |
| 13 | `Uca` | `ReportValues["Uca"]` |
| 14 | `Ia` | `ReportValues["Ia"]` |
| 15 | `Ib` | `ReportValues["Ib"]` |
| 16 | `Ic` | `ReportValues["Ic"]` |
| 17 | `有功功率` | `ReportValues["有功功率"]` |
| 18 | `无功功率` | `ReportValues["无功功率"]` |
| 19 | `功率因数` | `ReportValues["功率因数"]` |
| 20 | `A相温度` | `ReportValues["A相温度"]` |
| 21 | `B相温度` | `ReportValues["B相温度"]` |
| 22 | `C相温度` | `ReportValues["C相温度"]` |
| 23 | `建议处置` | `RecommendedAction` |

行按严重等级排序（高→中→低）。高/中/低分别使用不同底色；与异常类型相关的测点值使用强调色。

### `设备汇总`

列：`建筑`、`设备路径`、`变压器`、`异常记录数`、`主要异常类型`、`首次异常时间`、`末次异常时间`、`最高严重等级`、`建议优先级`。分组键为完整规范化业务位置 + 设备身份（`DeviceIdentity`），与工作台设备列表同一份数据。首次/末次异常时间取组内明细 `Date + Time` 解析后的最早/最晚；`日期未知`、空时间或不可解析时间不参与比较，也不会用裸小时或当前时间伪造，全部不可解析时留空。

### `异常分类统计`

列：`统计维度`、`名称`、`数量`。依次写入：

1. `异常类型` 的完整问题类型计数。
2. `建筑` 的明细条数（业务位置，空回退 `根目录`）。
3. `变压器` 的明细条数。

### `传感器状态`

列：`来源文件`、`建筑`、`相对路径`、`变压器`、`是否离线`、`传感器故障`、`读数缺失或全零`、`状态`、`原因`。

- `建筑` 由来源文件与相对路径还原业务位置，空回退 `根目录`。
- `是否离线` 写 `是`/`否`。
- 故障与未配置列表用 `；` 连接。
- `状态` 为 `正常`、`异常`、`离线`、`跳过`；高压、空文件、读取失败、列名歧义等跳过文件保留一行。
- `原因` 由离线比例、故障传感器计数和未配置列名组成。

### `检测配置`

工作表包含 `配置项` 和 `值` 两列，依次写入以下内容：

```text
backend_mode=native
report_backend=NativeDetectionBackendService
V_MIN_THRESHOLD
V_MAX_THRESHOLD
V_IMBALANCE_THRESHOLD
I_MAX_THRESHOLD
I_UNBALANCE_MAX_THRESHOLD
I_MIN_ACTIVE_THRESHOLD
P_ACTIVE_MIN_THRESHOLD
PF_MIN_THRESHOLD
T_MIN_THRESHOLD
T_MAX_THRESHOLD
current_overload
current_unbalance
power_factor
detail_output
FREEZE_COUNT_THRESHOLD
FREEZE_STD_THRESHOLD
FREEZE_CONSTANT_SCOPE
```

空行之后依次写入运行信息：

```text
input_dir
output_dir
total_files
processed_files
normal_files
anomaly_files
anomaly_records
skipped_files
generated_at
```

`input_dir` / `output_dir` 只写叶名，不写完整盘符路径。

### 发布安全

- 临时文件名：`.ed-tmp-{guid}.tmp`（路径过长时使用 `.t{guid}.tmp`）；成功校验后 `File.Move` 到最终名，并发目标被占用时重新选择唯一路径。
- 校验 11 个必需 ZIP 条目存在（`[Content_Types].xml`、`_rels/.rels`、`xl/workbook.xml`、`xl/_rels/workbook.xml.rels`、`xl/styles.xml`、`xl/worksheets/sheet1.xml`…`sheet6.xml`），用 `XmlReader` 逐个读至末尾验证 XML 格式，再读取工作簿索引核对工作表的名称和顺序。有高压回路时还校验 sheet7.xml。
- 失败时删除临时文件；不会留下最终名半成品。
- 文本单元格使用 `inlineStr` 并做 XML 转义；不添加可见前导撇号，保留公式字符原样；XML 1.0 非法控制字符丢弃，合法代理对保留。
- 首行冻结（`A2`）、数据表启用自动筛选（概览与检测配置不启用）、列宽按内容截断到 42；各表均无合并单元格。

## 规则管线数据模型

行级规则在 `EDetection.NativeCore/Detection/` 内完成，输入为后端解析的行上下文，输出为异常类型字符串列表；`TransformerFileAnalyzer` 与明细、报告模块把结果转为 `NativeRowAnalysis`、`ReportDetailPreview` 和报告行。

### `DetectionRowContext`

| 属性 | 类型 | 说明 |
| --- | --- | --- |
| `VoltageValues` | `IReadOnlyDictionary<string,double>` | 键为 `Uab` / `Ubc` / `Uca`。 |
| `CurrentValues` | `IReadOnlyDictionary<string,double>` | 键为 `Ia` / `Ib` / `Ic`。 |
| `ActivePowerValues` | `IReadOnlyDictionary<string,double>` | 键为 `有功功率`。 |
| `PowerFactorValues` | `IReadOnlyDictionary<string,double>` | 键为 `功率因数`。 |
| `TemperatureValues` | `IReadOnlyDictionary<string,double>` | 键为 `A相温度` / `B相温度` / `C相温度`。 |
| `VoltageColumnCount` | `int` | 文件发现的电压列组数，含空单元格；判断全零行时要求 `VoltageValues.Count == VoltageColumnCount`。 |

- 字典仅含本行存在、可解析且未被 `-1` / `2867.2` 规则剔除的测点；有符号功率按测点类型处理，重复测点跳过整个文件。
- 缺失相不进入字典，不会误判为全零行；全零行要求至少 2 个电压列，且所有已发现电压 `< 1.0`。
- 行规则彼此独立；仅冻结/恒定检测读取整列序列。

### `DetectionRuleOptions`

`DetectionSettingsReader` 校验配置并生成 `DetectionRuleOptions`。检测、报告与设备历史共用该记录，历史策略标识由其 JSON 序列化结果计算。管线不重新校验或交换上下限。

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
| `FreezeConstantScope` | `1` | 数据恒定检测范围：0 关闭、1 仅线电压 `Uab/Ubc/Uca`、2 仅无功功率/功率因数、3 全部。 |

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
| 反向有功功率 | 电流活跃且有功功率 `< 0` | `反向有功功率` | 仅描述方向，不推定 CT 故障。 |
| 有功功率异常 | 有功功率存在、电流活跃、有功功率 `< P_ACTIVE_MIN_THRESHOLD` 且非负 | `有功功率异常` | 同左。 |
| 功率因数过低 | `PowerFactorEnabled`、电流活跃、功率因数绝对值 `< PF_MIN_THRESHOLD` | `功率因数过低` | 同左。 |
| 温度异常 | 相温度 `< T_MIN_THRESHOLD` 或 `> T_MAX_THRESHOLD` | `A相温度过高` / `A相温度过低`（逐相） | `温度异常`（每个超限相一条）。 |
| 数据冻结 | 核心列中至少 2 列连续平坦，且不是待机行 | `数据冻结` | 同左。 |
| 数据恒定 | `FREEZE_CONSTANT_SCOPE` 为 1/3 时线电压 `Uab/Ubc/Uca` 三列齐全且整窗平坦，或为 2/3 时无功功率/功率因数出现完整平坦段；电压恒定要求电流活跃并抑制待机行，窗口内缺失不报 | `数据恒定` | 同左。 |

“电流活跃”指任一相电流 `>= CurrentActiveMinThreshold`。待机行要求至少一个电流列、所有电流列 `< CurrentActiveMinThreshold`、所有电压列在 `[VoltageMinThreshold, VoltageMaxThreshold]` 内；无电流列不按待机处理。`数据冻结` 与非电压核心列（`Ia/Ib/Ic`/`有功功率`）同时平坦时优先于 `数据恒定`；仅由三条线电压平坦形成的行按下述纯恒定策略输出 `数据恒定`，同一行不会同时出现两种标签。

### `FreezeDetectionRow` 与 `FreezeRowDetector`

| 成员 | 说明 |
| --- | --- |
| `FreezeDetectionRow.CoreValues` | 冻结检测的核心测点：`Uab` / `Ubc` / `Uca` / `Ia` / `Ib` / `Ic` / `有功功率`。 |
| `FreezeDetectionRow.LineVoltageValues` | 仅用于电压恒定的严格线电压字典；后端只把原始表头明确含 `Uab/Ubc/Uca` 的列放进来，避免把 `Ua/Ub/Uc` 或 `A相电压` 的 220V 相电压当成 380V 线电压。为空时回退 `CoreValues`（供纯检测器测试）。 |
| `FreezeDetectionRow.AuxValues` | 辅助测点：`无功功率` / `功率因数`；`FREEZE_CONSTANT_SCOPE` 为 2/3 时参与恒定检测。 |
| `FreezeRowDetector.Detect(rows, options, cancellationToken)` | 返回与输入行等长的逐行标签列表，兼容原有调用方。 |
| `FreezeRowDetector.DetectDetailed(rows, options, cancellationToken)` | 返回 `FreezeDetectionResult`：`Labels`、`VoltageConstant`、`ConstantColumns`（该行实际命中的测点列），供“纯电压恒定放开上报”和报告高亮复用。 |
| `FreezeRowDetector.ConstantScopeColumns(scope)` | 返回该范围实际检查的测点列，报告层可直接用它映射“数据恒定”摘要测点。 |
| `FreezeRowDetector.ConstantScopeMeasurementText(scope)` | 该范围的中文测点描述（`已关闭` / `线电压 Uab/Ubc/Uca` / `无功功率、功率因数` / 全部）。 |

- 先按 `FREEZE_CONSTANT_SCOPE` 检查恒定：全零列跳过；线电压要求 `Uab/Ubc/Uca` 三列齐全、窗口内每个样本都存在且相邻差 `< FreezeStdThreshold`，任一缺失即不报；辅助列保持原有平坦段语义。同一行多个恒定列只输出一条。
- 电压恒定额外要求存在电流列且至少一相 `>= CurrentActiveMinThreshold`，并复用待机行抑制；无电流列的旧导出不会被误报为线电压恒定。
- 再检查核心列：至少 2 个核心列同处平坦段，且该行不是待机行，才追加 `数据冻结`。若同时存在非电压核心列（`Ia/Ib/Ic`/`有功功率`）平坦，冻结优先；若只有三条线电压平坦，则按纯电压恒定输出 `数据恒定`，避免三相电压整齐不变时用户只看到冻结而看不到新范围。
- `数据冻结` 保留缺失样本按平坦处理的 pandas 语义；全零列不触发冻结。`数据恒定` 的缺失策略更保守，窗口内任一缺失即不报。
- 纯恒定行策略：仅命中电压 `数据恒定`、没有其他异常时仍生成 `ReportDetailPreview`；仅辅助 `数据恒定` 或仅 `数据冻结` 的纯行沿用历史跳过行为（混合异常行不受影响）。

### 进入报告输出

```text
DetectionRowRulePipeline.Evaluate → rowTypes
  └─ FreezeRowDetector.Detect 追加冻结/恒定
      ├─ 仅数据冻结或仅辅助恒定 → 整行跳过，不生成 ReportDetailPreview
      ├─ 仅线电压恒定 → 仍生成 ReportDetailPreview（新默认范围可见）
      └─ OrderBy(IssueRuleOrder)
          ├─ detail_output=false：紧凑类型/详情/异常值 → 1 条 ReportDetailPreview
          └─ detail_output=true：按类型展开多条 ReportDetailPreview
                └─ ReportValues（同一行测点）→ 异常明细与设备汇总
```

- `IssueRuleOrder` 只影响结构化明细与摘要顺序：电压/PT → 电流过大 → 电流不平衡 → 冻结/恒定 → CT/有功 → 功率因数 → 温度。
- `ReportValues` 由同一行的电压、电流、有功、功率因数、温度与 `无功功率` 构建，供明细行、`ReportDetailPreview` 和工作簿使用。
- 设备离线与传感器故障在行规则后统一判定：离线文件追加高等级“设备离线(列名...)”，异常计数取最终明细条数，包含有效采样产生的异常。

## 异常、严重等级与传感器模型

### 规则

检测规则见[规则管线数据模型](#规则管线数据模型)；文件级规则如下：

| 规则族 | 触发条件 | 类型/状态 |
| --- | --- | --- |
| 设备离线 | 关键列无效观测比例 `> 0.5` | `设备离线(Uab,...)`。 |
| 传感器故障 | 相温度平均值为 `2867.2` | `传感器故障(A相温度:2867.2°C,共N点)`。 |
| 读数缺失或全零 | 在线设备的温度或功率因数列没有非零有效值，且没有故障码 | 提示核对采集能力。无功全零按批次提示。 |

### 严重等级与优先级

| 条件 | 严重等级 | 设备优先级 |
| --- | --- | --- |
| 类型包含 `设备离线`、`PT接线异常`、`CT`、`CT极性异常` | 高 | `P1` |
| 冻结/恒定/缺失类（`数据冻结`、`数据恒定`、`传感器缺失`、`恒定`、`缺失`） | 低 | `P3` |
| 其他（电压、电流、功率、功率因数、温度、传感器故障等） | 中 | `P2` |

设备最高等级取该设备所有明细的最高值，`P1` 优先展示。明细按高→中→低排序；`report_summary` 的高风险设备包含所有最高等级为“高”的设备。

### 传感器状态

每个处理过的文件产生一行 `NativeSensorStatusRow`：

| 字段 | 说明 |
| --- | --- |
| `SourceFile` / `RelativePath` / `Building` / `Transformer` | 文件与位置。 |
| `IsOffline` | 关键列无效观测比例 `> 0.5`。 |
| `SensorFaults` | 相温度平均值为 `2867.2` 的列名列表。 |
| `SensorMissing` | 有观测但无非零有效值的列名列表。 |
| `Status` | 离线 → `离线`；有故障/未配置 → `异常`；否则 `正常`。跳过文件保留跳过原因。 |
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


## 设备档案与数据核对

在工作台选择输入目录后，进入「设置 → 检测 → 设备档案」。单台编辑时，全部恢复未知且清空上游回路后保存可移除档案。批量编辑时先选择一个字段，再勾选目标设备。额定电压仅列出高压回路，光伏、反送许可、上游回路仅列出变压器。切换字段会重置选择。批量清除必须勾选清空，其他字段和未选设备保持不变。整批写入同一个临时文件并替换原档案。档案按输入目录绝对路径的哈希分开保存，目录改变时不会自动沿用。设备键保留相对目录，去掉扩展名及末尾有效日期。纯日期文件名保留，非法日期和连续长编号不会截断。报告优先使用文件名中的有效日期，其次取文件所在目录路径的最后一个有效日期。重复使用同一目录和文件名处理不同站点时，需要先核对档案。

上游名称来自高压 CSV 表头中 `-Uab` 前的完整文本，仅填写已确认的回路。上游匹配不区分大小写，同日同表或跨表重名均排除。高压文件首列为小时，后续按同一前缀的 Uab、Ubc、Uca、Ia、Ib、Ic、有功功率、无功功率八列一组解析。仅在双方同日各有 24 个唯一整点且上游唯一时统计下游有功为负时上游有功分别为负、正、零的次数。光伏标记和反送约定仅用于说明，不能据此自动消除原始记录。

在「设置 → 检测 → 设备档案」选择高压回路，填写确认过的额定电压（kV）。例如 12 kV 填 12，未知时留空，清空保存可删除登记。高压档案键由去日期的相对文件名、竖线和完整回路名组成。等级字段 `RatedVoltageKv` 只接受正数。同名回路分目录保存。系统不根据读数、进线名称或相邻列推断等级。

同表比较要求已登记相同电压等级。每个整点至少三个唯一回路各有三组有效正电压时，将各回路的均值与组内中位数比较。相对偏差达到 10% 的整点累计至少三个才提示，允许不连续。缺整点时仅使用实际存在的时点。重复整点或列宽不匹配时排除该回路。缺有功值不影响有效电压比较，缺电压也不影响有效有功的上下游核对。

概览会列出同级样本不足和电压等级未登记的情况。仅当 24 个唯一整点的三组电压全部为零时才列入全天全零提示，不推断停电或设备离线。以上核对不改变变压器异常统计。

完整采样中，若 Ubc/Uab、Uca/Uab 两项均值均偏离 1 至少 0.1，且各自极差不超过 0.005，则在概览提示固定比例偏差。该经验规则只供复核，不能认定设备故障。无功全零按文件和采样点汇总。以上提示均不增加正式异常数。

正式明细是计数依据。一个采样点命中多种规则时，类型命中总和可能超过明细总数。界面预览和历史快照仍限 100 条。本次检测复制汇报使用进程内完整明细和核对说明，不从预览推断全天异常。

## 核心字段完整率与负有功趋势

完整率的分母是通过解析的变压器日报份数乘以 24，分子是 Uab、Ubc、Uca、Ia、Ib、Ic 和有功七个字段均有效的唯一整点数。重复整点不计入分子，缺失列也会降低完整率。该指标描述数据覆盖，不代表设备在线率或健康程度。高压和跳过文件另行统计。

同次运行按相对目录和去日期后的文件名归组。对每台设备，取可识别日期中的最新一天，与之前 7 个自然日内至少 3 个可用日比较。参与的每一天必须恰有 24 个唯一整点，每个点均有有效有功和至少一相有效电流。同设备同日多份有效解析文件时排除该日。最新日不可用时不回退到更早日期。不同目录不会自动合并。

报告列出每日负有功整点数的历史中位数，并将当日负有功时段与历史逐小时对照，区分每个对照日都出现的时段及全部对照日均未出现的时段。上游重合数仅使用档案指定的、当日唯一且采样完整的回路。趋势不推断光伏出力，不改变异常记录。桌面检测优先使用本次日报，历史库只补充同一设备、同一规则配置的其他日期。未提供历史存储的检测调用仅使用本次输入。

## 本地设备历史

桌面端在输入目录对应的档案目录中维护 history.db。每条记录按生效的检测配置摘要、相对设备键和日期区分。同日复检覆盖原日记录。无日期、高压、跳过文件及同次运行同设备同日的重复日报不入库。需要导出报告时，报告发布成功后才提交数据库事务。历史读取失败时保留本次检测并给出提示，写入失败时在运行记录中提示。

数据库保存每日异常类别、字段名称、采样完整性、三组电压的日均值和负有功整点位图，不保存原始 CSV。设备历史与报告文件列表相互独立，移除报告记录不会清除设备历史。更换站点时请使用独立的输入目录。

在「报告历史 → 设备历史」按设备、日期或状态搜索，展示该目录最近一次成功写入的检测配置，按日期倒序分页，每页 25 条。可组合关键词和状态筛选。走势从左到右表示截至该日的 7 个自然日，● 表示有异常，△ 表示采样不完整，◇ 表示状态变化，○ 表示正常，– 表示无记录。异常与采样不完整可同时命中，走势优先显示异常。首次记录仅表示本库首次观察到。相邻日再次命中为持续，缺日后再见单独标明。无新命中时仅在本日 24 个唯一整点的核心和受检字段完整且仍覆盖先前字段时标为已恢复，否则为待核实。恢复后重现标为再次出现。状态按日期重算，补录顺序不影响结果。

电压基线取此前 30 个自然日内至少 7 个完整日的日均电压中位数，排除当日与未来日期。基线只作参考，不增加异常明细。运行概览仅汇报本次各设备最新日期的状态。

## 三相曲线

在异常明细中选择一行可查看对应日报的线电压、相电流和判定依据。横轴覆盖当天 0 至 23 时，包括未触发异常的时段。缺测、重复整点和非整点记录不参与连线，零值保留。悬停采样点可同时查看该时刻的三相读数。

曲线使用检测时的阈值。虚线表示当前纵轴内的限值，超出范围的限值只在标题标注。关闭过流检测后不绘制电流上限。纵轴随读数调整，两张图的刻度不同。

展开「逐时读数（24 小时）」可查看和复制各整点的三路线电压（V）与三路相电流（A）。读数与曲线共用同一份快照，缺失或排除的值显示为「缺测」，实测零值显示为 0。

每份有异常且能识别时间列的变压器日报只在内存中保留一份快照。历史摘要不保存逐点曲线。明细涉及多份快照时不将其拼接为同一天的读数。
