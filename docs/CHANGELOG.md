# 更新日志

本文件记录项目变更；格式参考 [Keep a Changelog](https://keepachangelog.com/zh-CN/1.1.0/)，版本号遵循语义化版本。

## [Unreleased]

### 变更

- 检测设置改为自动保存：删除“应用”按钮/命令/`CanApply` 状态、手动应用提示、“已载入/导入尚未应用”状态、运行准备区“去保存”和搜索项；NumberBox/规则 CheckBox 变更使用 450 ms 防抖（连续输入最多 2 s），失焦、Enter、开始检测、关闭、托盘、导出与切页前 flush。保存复用 `DetectionConfigService.Save` 原子写入；校验/跨字段失败不写文件并在 FeedbackBar 显示具体字段错误，单飞+代际避免旧保存覆盖新编辑；运行中禁用编辑器并停止计时器；导入立即应用并保存，导出先 flush，重置取消计时器。窗口关闭/托盘/会话结束/返回工作台前先提交 NumberBox 已输入但未失焦的文本，代际在取消/重置时递增以拒绝旧保存，退出时停止并解绑防抖计时器。
- 返回按钮移到 `AppShellView.RightHeader` 原设置齿轮槽位（46×32，与齿轮互斥）：设置打开时显示返回并隐藏齿轮，返回时显示齿轮并聚焦；删除设置页头返回、`AnimatedIcon` 与指针动画；Esc、Alt+Left 与 UIA 标识保留，返回箭头校准为 14 DIP 以匹配齿轮视觉大小。设置页头与工作台状态带共用 `PoetryStatusView`（同一图标、SemiBold 诗句、12 DIP 次要色来源、90/110 ms 交叉淡化）和同一页头几何：宽屏内边距 24,8、紧凑高度 12,4，最小高度 56 DIP，诗词右对齐且最大宽度 420 DIP。两页统一在启用、空闲且未缩放有效宽度至少 900 DIP 时显示；删除设置页 720 DIP 下移，520 DIP 高度两处一致折叠来源行，200% 文本两处同时隐藏，`EnablePoetryStatus=false` 时隐藏，诗词始终不进入 LiveSetting。
- 设置导航顺序改为常规、检测、通知、报告与数据、智能助手，“关于”固定在 `FooterMenuItems` 左下角并仍为页面；`SelectCategoryBySection` 同时遍历主菜单与页脚；默认分类恢复为常规并保留上次分类；删除独立“应用更新”导航与缓存面板，旧 `UpdatesSection` 映射到“关于”。
- 关于页合并更新入口：删除独立更新页、自动启动检查、检查方式、自定义 feed、获取更新与下载/打开安装器控件；关于页高密度展示应用/版本/提交/构建/运行时/安装方式、仓库/Issues/Releases、系统硬件两列、诊断与技术信息 Expander、维护与安全；只保留一个“检查更新”按钮、inline 状态与发布链接。点击后检查官方 Release、选择镜像或官方下载源、下载并校验后打开所在文件夹，不自动运行安装器。200% 文本下关于页系统/硬件改单列、无固定宽高、全部换行、无横向滚动。
- 更新链路接入加速源与下载校验：官方 GitHub Release 元数据是唯一信任根；API 6 秒超时、ETag 条件请求、403/429 读取限额后只回退一次官方 `releases/latest` 302/Atom，15 秒总预算，官方元数据/ETag 缓存 24 小时。下载 URL 只从官方 `browser_download_url` 派生，`gh-proxy.com`、`gh-proxy.org/v4`、`ghfast.top`、`ghproxy.net` 仅做传输；HEAD 健康检查 2 秒并缓存成功 10 分钟/失败 2 分钟，镜像优先、官方最后。只接受 `EDetection-Setup-win-x64.exe`，校验 Content-Length、官方 digest/`.sha256.txt`，HTTPS 手动重定向最多 5 跳，先写 `.download` 再原子移动；无摘要只打开发布页，`immutable=false` 提示资产可能替换，未签名只显示“完整性通过，发布者未验证”。旧 `SelectedUpdateChannelIndex`/`UpdateFeedUrl`/`EnableUpdateChecks` 迁移后移除；`SettingsVersion` 保持 10。
- 窗口背景改为 `Mica` / `Mica Alt` / `Acrylic` 单个下拉框（官方英文名、无“推荐”）；按 `MicaController` / `DesktopAcrylicController.IsSupported()` 禁用不支持项并说明。新增 `SelectedBackdropMaterial`，`SettingsVersion` 保持 10；旧 `SelectedBackdropIndex` 兼容读取（0→Mica、1→Acrylic、2→Mica）并双写（Mica/Mica Alt→0、Acrylic→1）；高对比度、关闭透明效果或节电模式回退纯色。
- 登录自启动只保留一个 ToggleSwitch，删除系统设置按钮、状态文字与搜索项；失败写入 FeedbackBar 与日志，`AutoStartOnSignIn` 持久化/注册表行为保留。
- 图标透明化：app.ico/running.ico 改为透明背景多帧 ICO（16/20/24/30/32/36/40/48/60/64/72/80/96/128/256），只保留 `#242427` 波形与 `#D13438` 红点，16/20/24 光学校正；深色任务栏用一圈细浅色 keyline 保持可辨认（无白色底板）。exe、任务栏、托盘与安装器共用，关于页改用内联 Path+Ellipse。新增 `eng/Generate-DesktopIcons.py` 与图标帧/颜色校验测试。
- 设置/关于/自动保存/返回/材质/登录/图标契约、xUnit、settings/textscale/visual/layout smoke 与架构/视觉文档同步更新。
- 工作台新增第三个“报告历史”标签，报告历史从运行设置栏移出：保留搜索/筛选、空状态、打开/定位/复用目录/移除/清空，以及原有 UIA 名称与键盘入口；运行设置栏不再被 120–160 DIP 的历史列表占用。
- 200% 文本下工作台明细改为卡片式行，排序表头在窄有效宽度下重排为三列两行，异常值列关闭时不再预留空白；明细筛选改为搜索独占一行、等级/类型筛选换行，运行记录搜索独占一行、类型筛选与复制/清除换行，工作台不再出现横向滚动或列裁切。
- 状态带与设置页头按未缩放有效宽度 900 DIP 或运行状态同步折叠诗词列，状态文本与进度优先；打开/关闭设置页不再被视为隐藏期，不会轮换诗词队列，设置变更仍走共享交叉淡化。高对比度与减少动画行为不变；减少动画时页面直接进入终态，进出动画只改变透明度。顶部设置齿轮的 PointerOver AnimatedIcon 也受“减少动画”开关控制，关闭时立即回到 Normal 状态。
- 检测规则四个开关改为 CheckBox，修改后自动保存；200% 文本下阈值编辑器按未缩放有效宽度 640 DIP 改为单列，字段提示允许换行；运行准备区的就绪提示取消 `MaxLines=2` 截断，保留完整换行与 Tooltip。
- “生成 Excel 报告”只保留在主页运行准备区并补充说明与状态；设置页不再重复该开关。`WriteReport=false` 且输出目录为空时诊断显示“未使用（已关闭报告生成）”，不再写“将写入输入目录”。
- “关于”页占位加载系统信息，`复制诊断信息` 现在同时包含桌面健康、操作系统/CPU/内存/架构/安装方式与构建信息；工作台失败面板的 `复制状态详情` 只复制运行/报告诊断。开发版不再把缺少发布脚本误报为“应用文件不完整”，检测功能状态改为“检测功能可用/不可用”语义。去掉重复“关于”标题，版本只在“关于”保留主展示。`重置设置` 与 `清除已保存的密钥` 从“报告与数据”移到“关于 > 维护与安全”，设置页不再重复“清空报告历史”。
- 连接/推送/桌面通知测试只保留卡内 inline 状态，不再同时弹出页面级 InfoBar；搜索索引补齐窗口托盘、启动、桌面通知、智能助手、ntfy/Bark、检查更新、维护动作、诗词来源/语言、LLM 模型、ntfy 优先级与 Bark 分组等入口，“ntfy 主题”改为“ntfy 主题（Topic）”。设置页反馈 InfoBar 覆盖在内容顶部，不占布局行，也不会压缩内容或把页头标题/诗词推离指针。
- 旧 `settings.json` 中指向 `E-Detection-OSS` 仓库的更新 feed 一次性迁移到官方 `E-Detection` feed；用户自定义地址保持不变。
- Excel 报告改为单工作表 `设备日检`：A 设备、B 日期、C 结论、D 异常摘要；按“建筑+设备+日期”聚合每个已处理 CSV，同日同设备多文件合并，正常写“—”，故障摘要只保留“等级｜异常类型（测点）”，日期写真实 Excel 日期并冻结 B2、启用自动筛选。移除旧六表（检测概览/异常明细/设备汇总/异常分类统计/传感器状态/检测配置）与正常文件的空传感器行。
- 窗口隐藏到托盘时不再弹出“窗口已隐藏到系统托盘”气泡；检测完成/失败通知、桌面通知与 ntfy/Bark 推送保持不变。
- 检测设置脏状态改为逐项 `DetectionConfigSettingsComparer` 比较（16 项，NaN/NaN 与 -0/0 相等），不再依赖 JSON 序列化；设置内容宽度按滚动视口计算并禁止横向滚动。
- 完成“关于”页：显示版本 2.0.4、构建提交/配置/日期、Windows 名称/版本/UBR、CPU/逻辑处理器、内存、架构、安装方式与仓库/问题/发布链接；系统信息懒加载，失败显示“未知”，不读取用户名、设备名、IP、MAC 或序列号。路径与完整提交只放在“技术信息”折叠区，“诊断”折叠区可刷新应用状态。
- 检测设置导入/导出改为命令绑定：导入选择 `.json` 后校验并一次性替换当前编辑值，不改 `ConfigPath`（空路径回退默认），校验后立即保存，有未保存修改时先确认“导入并替换/取消”；导出先 flush 自动保存，再把已保存值写成副本，不改活动路径。取消静默，运行中禁用，错误与普通状态不显示路径/文件名。保留 `SettingsVersion = 10`、旧 `ConfigPath` 与 `current` 检测键兼容。
- 200% 文本缩放审计：`InlineStatusRow` 改为 `MinHeight` + 自动换行；长按钮改用 `Grid` + 文本换行；明细操作行在窄有效宽度下纵向堆叠；等级、异常值、时间、类型、筛选与状态列改为 `Auto` + `MinWidth`；图标按钮保留 32 DIP 点击区，密集列表禁用横向滚动。
- 收紧主界面设置栏：宽度改为客户区的 31%，限制在 300–340 DIP；960 DIP 时 300 DIP，1080 DIP 时约 335 DIP，1100 DIP 及以上 340 DIP。输入/报告路径改为单行 `[TextBox][32 DIP 浏览按钮]`，按钮与文本框同高、无第二行，200% 文本时随文本框增高，完整路径保留在 ToolTip/HelpText；保留原有自动化名称、文件夹选择器与输入目录联动。视觉烟测新增设置栏 300/335/340 DIP、右栏 595–630 DIP、路径行同带/32 DIP、200% 文本和 200% DPI 最小窗口外框 960×520/700（客户区约 947×513.5/693.5）断言。
- Windows 安装器改为简体中文单语言（`ShowLanguageDialog=no`），使用 `WizardStyle=modern dynamic windows11`、120% 向导尺寸与统一纵横比；新增中文软件特色页 `feature-highlights.zh-CN.txt`，补齐安装器 VersionInfo、`UninstallDisplayName=E-Detection` 与卸载注册信息。检测到已安装版本且非静默安装时显示 `CreateInputOptionPage` 维护页，可修复/重新安装或卸载；卸载默认保留 `%LOCALAPPDATA%\E-Detection\Desktop`，`Uninstall-Desktop.ps1 -RemoveSettings` 会真正删除。
- 设置烟测更新为 6 个导航项（关于固定在页脚）与“关于”页契约，移除旧“另存为检测设置/文件行”和手动应用检查；新增 960×520、960×700 页头自适应、检测设置防抖保存/跨字段错误/恢复、导入/导出选择器（有效/非法/取消/脏状态确认）、普通界面无路径/文件名、搜索新条目、非空报告历史 E2E 与 200% 文本缩放检查。安装器烟测扩展为中文语言、注册信息、修复、默认卸载保留设置、重装与 `-RemoveSettings` 清理。
- 外部消息推送改为多通道：新增 `PushChannels`（ntfy/Bark、独立名称/启用/地址/主题/优先级/分组/凭据槽，上限 12）与 `PushPolicy`（全部并发 / 首个成功后停止 / 首个失败后停止）。旧 ntfy/Bark 配置一次性迁移为 `legacy-ntfy`/`legacy-bark` 并继续使用原凭据资源，显式空列表不会回填；未知 provider 保留但禁用，非法条目跳过。`PushChannelDispatcher` 单渠道 8 秒、总预算 20 秒，支持并发隔离与顺序停止，仅在 DNS/连接失败或短 `Retry-After` 429 时重试一次；设置页新增空状态、添加菜单、展开编辑器、上移/下移、删除确认、渠道测试 inline 状态与 200% 文本纵向堆叠。`SettingsVersion` 保持 10。

### 修复

- 修复确认“终止并关闭”后仍按“关闭窗口时隐藏到托盘”处理的问题：确认路径在 `PrepareForShellShutdown(); Close();` 前同时置位 `_closeConfirmed` 与 `_isExitRequested`，第二次 Closing 直接退出；取消、隐藏到托盘与 `ShowFromTray` 会清除确认/退出标记，隐藏继续运行时恢复 `_isShellShutdownRequested` 并重建自动保存计时器。托盘退出在窗口隐藏时先 `ShowFromTray()`/激活再 `Close()`，确保确认框可见可交互；关闭/重开状态机抽为 `ShellClosePolicy` 并补决策矩阵、取消后再次提示与隐藏后再显示的探针。
- 修复普通 TextBox/PasswordBox 在焦点未离开时关闭、隐藏、开始检测、导入/导出或离开设置页会丢失最后输入的问题：新增 `TextEditCommitter`，遍历当前可见且已加载的绑定编辑器调用 `UpdateSource()`，跳过 NumberBox 内部编辑器与折叠的缓存面板；输入/报告目录、诗词来源、LLM 地址/模型/密钥与推送渠道字段统一覆盖，并补齐关闭/托盘隐藏的保存烟测。
- 修复设备日检可能把两个未知设备、两个充电桩或 `1TM1`/`1TM2` 合并成一行的问题：聚合键改用稳定设备身份（数字变压器保留原始编号，其他设备使用去掉日期的文件名）加日期，显示名仍为 `1号变压器`/`充电桩`/`未命名设备`；同设备多文件仍合并。补 `DailyReportComposerTests` 与 `daily-device-report-device-identity` 原生回归。

## [v2.0.4] - 2026-12-05

### 变更

- 仓库布局整理：社区健康文件移至 `.github/`，`CHANGELOG.md` 与 `THIRD-PARTY-NOTICES.md` 移至 `docs/`；发布说明继续从 `docs/CHANGELOG.md` 提取，发布包仍包含 `LICENSE` 与 `THIRD-PARTY-NOTICES.md`。
- 移除应用内置的网络代理功能（设置页“网络连接”分区、代理地址/认证/密码、LLM/ntfy/更新代理开关与相关服务）；旧 `settings.json` 中的代理字段会在下次保存时丢弃，不影响加载。Windows 系统代理设置不受影响。
- 升级桌面构建依赖：Windows App SDK 2.6.5 → 2.7.0、CommunityToolkit WinUI SettingsControls 8.2 → 8.3、Windows SDK BuildTools 10.0.28000.3231、xunit.v3 4.0.4；`EDetection.Desktop` 目标框架改为 `net11.0-windows10.0.26100.0`，`TargetPlatformMinVersion` 保持 `10.0.17763.0`。
- 新增 Bark 推送（服务地址、分组、测试推送；设备 Key 保存在 Windows 凭据）；顶部设置按钮只保留齿轮图标；界面中的“Native/后端/包完整性/安装形态”等工程术语改为用户语言。
- ntfy 与 Bark 改为并行发送并复用 HTTP 连接；两路都超时时的最坏等待从约 16 秒降至约 8 秒。
- 顶部诗词改为静默预取：移除刷新按钮和“已刷新”提示；新诗句先进入待应用状态，仅在面板不可见或设置变更后的短暂淡入淡出时替换。成功请求后 15 分钟内不重复拉取，403/429/5xx 依次退避 5/15/60 分钟，其他失败退避 5 分钟。
- 新增诗词体裁选择（默认随机，内置 13 个体裁；“唐诗”展开为具体唐诗体裁）；旧 `/api/poems/random` 返回 404 时自动回退到 `/api/v1/poems/random`，并按服务地址缓存 v1 路径，403/429/5xx 不触发回退。
- 设置分类改为 7 个缓存面板（覆盖 11 个 section）由 `ContentControl` 切换，使用平台 `ContentThemeTransition`；工作台 Tab、状态栏进度/诗词面板与紧凑搜索宿主保留轻量透明度或入场过渡，均遵循系统“减少动画”设置；列表增量同步避免全量重置。
- 最小窗口调整为 960×520 DIP（默认 1240×760）；高度低于 620 DIP 或扣除标题栏后低于 560 DIP 时启用紧凑高度布局，状态带收为单行、设置页收紧间距并保持主要动作可达。设置内容与表单改用 `MaxWidth` + `Stretch`，窄窗口不再挤压主要控件。

### 许可

- 安装器与便携 ZIP 开始附带 `LICENSE` 和 `THIRD-PARTY-NOTICES.md`，安装向导显示 MIT 许可页；发布工作流会校验便携包确实包含这些文件。
- v2.0.3 及更早版本的二进制发布包早于 MIT 许可证引入，未包含许可证文件；从 2.0.4 起的发布包适用 MIT 许可证并附带第三方声明。

### 修复

- 修复发布工作流中中文引号导致 PowerShell 解析失败的问题，发布说明中的提示改用「」；发布流程不再依赖草稿资产的标签更新，避免 GitHub Actions 令牌的 404 限制。
- ntfy 更新通知正文只包含固定提示和下载链接，不再转发本地自由文本，避免异常详情进入远程推送；点击跳转保持不变。
- 修复设置页“更新操作”卡片在窄布局下两个内联状态行与按钮重叠的问题；紧凑工作台改为按比例分配高度，保证高 DPI 小工作区下两个滚动面板仍然可达。
- 补齐维护详情、运行日志与设置搜索中残留的“包完整性/安装形态/Native 检测核心”等工程术语；设置页“阈值配置/阈值文件”统一为“检测设置”，加载按钮的自动化名称改为“载入检测设置”，Bark 自建地址会正确拼接 `/push`，并忽略地址中的查询串和片段。
- 修复 960 至 1000 DIP 紧凑布局下工作台不可达的问题；设置区与工作台可独立滚动。
- 为设置分类补充 UI Automation 名称，返回按钮移至左上角，支持 Esc 关闭设置并恢复焦点。
- 对齐开关状态文本、紧凑报告筛选、标题栏设置按钮与设置项的 UI Automation 名称，使自动化名称与可见文案使用同一用户语言；路径字段在界面只显示文件名，完整路径保留在提示、错误信息与诊断中。
- 调整更新说明与版本哈希显示，普通界面只显示产品版本，构建元数据保留在关于对话框技术信息与诊断中；补充版本格式单元测试。

## [v2.0.3] - 2026-11-16

### 变更

- 重新组织设置导航、Windows 标题栏和工作台操作。
- 检测阈值改为显式加载，增加未保存状态检查，并使用带滚动备份的原子写入。
- 扩展配置校验、设置页与桌面 UI 自动化回归检查。

### 修复

- 修正异常明细排序，补充可访问的导航标识和焦点恢复。

更早版本见 [GitHub Releases](https://github.com/osGex0o0II/E-Detection/releases)。

[Unreleased]: https://github.com/osGex0o0II/E-Detection/compare/v2.0.4...main
[v2.0.4]: https://github.com/osGex0o0II/E-Detection/releases/tag/v2.0.4
[v2.0.3]: https://github.com/osGex0o0II/E-Detection/releases/tag/v2.0.3
