# 视觉规范

[文档索引](README.md)

## 标志

Logo 使用深灰色数据波形和红色检测点，透明背景，不采用白色底板、渐变与装饰性图形。README 中以 104 × 104 px 居中显示。

- [SVG 标志](images/e-detection-logo.svg)：`viewBox` 为 256 × 256，路径和检测点坐标与 `app-icon.svg` 完全一致。
- Windows 图标：[app.ico](../desktop/EDetection.Desktop/Assets/Icons/app.ico) 和 [running.ico](../desktop/EDetection.Desktop/Assets/Icons/running.ico)
- 图标源文件：`desktop/EDetection.Desktop/Assets/Icons/app-icon.svg`；多帧 ICO 由 `eng/Generate-DesktopIcons.py` 生成，包含 16/20/24/30/32/36/40/48/60/64/72/80/96/128/256 帧。16/20/24 做光学校正并保留 1–2 px 内边距，避免任务栏和托盘裁切；所有帧带一圈细浅色 keyline 以便在深色任务栏上仍可辨认（仍无白色底板）。
- 标题栏与“关于”共用 `Controls/BrandMark` 的 256 几何（标题栏 28 DIP，关于 48 DIP），线条和检测点颜色由主题画刷提供：浅色 `#242427` / 深色 `#F3F3F3`，高对比度使用系统文字色；检测点在浅色/深色为 `#D13438`，高对比度使用系统高亮色。exe、任务栏、托盘、安装器与通知共用同一透明图标。

### 标题栏品牌

- 标题栏高度 48 DIP，`BrandMark` Logo 28 × 28 DIP，距窗口左缘 16 DIP；关于页使用同一控件，尺寸 48 × 48 DIP。
- 品牌文字「E-Detection」为 14 DIP SemiBold，与 Logo 间距 8 DIP，垂直居中，单行省略。
- `TitleBar.Title` 保持为空，避免系统标题与品牌文字重复；窗口标题仍为 `E-Detection`，供任务栏、Alt+Tab 与讲述人使用。
- Logo 对 UI Automation 暴露为 Raw，品牌容器不设置 AutomationName，避免重复的 Group 名称。
- 设置按钮保持右侧图标布局，并与系统标题按钮顶边对齐；打开设置后同一 46 × 32 槽位切换为返回按钮，返回箭头为 14 DIP 以匹配齿轮视觉大小，返回工作台后恢复齿轮并聚焦；标题栏空白区域保持可拖动。

## 布局

- 宽度低于 900 DIP 时，设置栏与工作台上下堆叠。
- 900 DIP 及以上保持左右两列：设置栏宽为 `clamp(31% 客户区宽度, 300, 340)` DIP；920/960 DIP 时约 300 DIP，1080 DIP 时约 335 DIP，1100 DIP 及以上为 340 DIP，剩余宽度归工作台。
- 最小窗口为 920×580 DIP（比例约 1.59:1，接近默认 1120×720 的 1.56:1），避免最小状态横向过长、整体显得窄扁。该外框在 100%/200% DPI 下客户区约 912–915 × 572–577.5 DIP，右侧工作台约 576–584 DIP、内容宽约 556–564 DIP；960×700 时右侧约 612 DIP、内容宽约 592 DIP。右侧工作台使用 2×2 指标卡、上下排列的风险区，以及换行的明细筛选；允许纵向滚动，不允许横向滚动。
- 输入/报告路径为单行 `[TextBox *][32 DIP 浏览按钮]`：按钮与 TextBox 同高、同一垂直带，无第二行；TextBox 使用 `CornerRadius="4,0,0,4"` 和 `TextWrapping="NoWrap"`，按钮使用 `0,4,4,0` 外角，完整路径保留在 ToolTip 与 HelpText 中。200% 文本缩放时 TextBox 增高，按钮通过 `VerticalAlignment="Stretch"` 随同增高，14 DIP 图标不参与文本缩放，避免裁切。
- 明细筛选的等级列与类型列、明细表的等级/设备/异常/建议列、运行记录的时间/类型列与报告历史状态列均按内容自适应并保留最小宽度；等级列最小 56 DIP，异常值列在 `detail_output=false` 时整列折叠并切换无值模板，时间/类型列最小 76/72 DIP，避免 200% 文本缩放下裁切或留下空白列。
- 200% 文本缩放时，内联状态行使用 `MinHeight` 并换行，长按钮的图标与文字改为 `Grid` 布局让文字换行；明细操作行在有效宽度不足时纵向堆叠，密集列表不启用横向滚动。纯图标按钮保持 32 DIP 点击区。
- “关于”页与设置页共用 `SettingsGroupStyle` 卡片表面；“应用信息”主卡在 100% 文本、920 DIP 及以上窗口保持两列：左侧应用身份/版本/安装方式，右侧技术信息（构建提交、构建日期、运行时），项目地址与检查更新在下方等宽并排。未缩放有效内容宽度低于 560 DIP（约 200% 文本或更窄的窗口）时，技术信息、系统/硬件改为单列，项目按钮改为两行全宽；宽布局下运行时一行横跨两列，避免卡片右下留白。关于页不再有“状态与诊断”卡、健康网格或连接检测，顺序固定为应用信息 → 系统与硬件 → 维护与安全；通知设置卡使用独立的 600 DIP 断点，920/960 DIP 宽度仍保持一行四列，200% 文本才堆叠。所有值可换行，路径不出现在关于界面。
- 设置页固定在标题栏下方的页头左侧显示“设置”，右侧显示诗句与出处；工作台状态带与设置页头共用 `PoetryStatusView`（同一图标、SemiBold 诗句、12 DIP 次要色来源、90/110 ms 交叉淡化）和同一两行几何：宽屏内边距 24,8、紧凑高度 12,4，页头/状态带最小高度 56 DIP，诗词在页头中央列居中且 `MaxWidth=420`。两页统一在 `EnablePoetryStatus && !IsRunning && 未缩放有效宽度 >= 900 DIP` 时显示，设置页不再按 720 DIP 视口宽度把诗词下移；580 DIP 高度两处仍保留诗句与来源行，200% 文本两处同时隐藏。页面切换只改变可见表面，不推进诗词队列。`EnablePoetryStatus=false` 时整块隐藏，诗词不进入 LiveSetting。
- 页面与设置分类切换使用轻量 Fluent 动效：工作台/设置页主体 10 DIP 垂直入场、6 DIP 退出，透明度 250 ms 入场 / 167 ms 退出，两页交叉淡化，不出现空白帧；共享标题、诗词与页头完全不位移。设置分类使用 `EntranceThemeTransition`（`FromVerticalOffset=10`、`IsStaggeringEnabled=False`），工作台标签使用 8 DIP/167 ms 同类入场。动画使用平台 decelerate 曲线，不做弹跳/过冲；系统“减少动画”时移除过渡并直接进入终态。
- 检测设置不再有“应用”按钮或手动保存提示：编辑后 450 ms 防抖自动保存，连续输入最多 2 s；页面顶部状态行只显示“检测设置已自动保存”或“检测设置修改将在停止输入后自动保存”，失败错误进入页面 FeedbackBar。
- 设置页的状态反馈是右上浮层，不占页头/内容测量：`SettingsFeedbackLayer` 是零期望尺寸的 `Canvas`，`InfoBar` 锚定在页头下方的内容列右侧，避开导航栏、标题和诗词；信息 8 s、警告/错误 12 s 自动关闭，悬停或键盘焦点暂停，关闭按钮保留，`AutomationProperties.LiveSetting="Polite"` 只播报文本。导航/搜索切换和重新进入设置页会关闭旧消息，不再调用 `ReopenSettingsFeedback()`。这是对 WinUI 默认内联 InfoBar 的有意适配：Microsoft Learn 明确 InfoBar 默认参与布局且出现/消失会造成重排，因此这里用零测量浮层承载同一语义控件，并保留非阻塞、可关闭和自动消失行为（[InfoBar 指南](https://learn.microsoft.com/windows/apps/design/controls/infobar)）。测试连接、发送测试通知、发送测试推送这类已有 `InlineStatusRow` 的结果只在行内表达，不重复页级通知；导入/导出、重置、复制诊断、密钥保存/清除、推送渠道增删/自动改名、校验失败和外部打开失败等非显而易见结果才使用页级反馈。
- 推送渠道的“高级设置”按渠道拆成两个互斥的 `Expander`：ntfy 只显示优先级及说明，Bark 只显示分组及说明；标题、自动化名称和帮助文本由 `PushChannelItemViewModel` 按 provider 提供，首层仍保留必填的服务地址、主题/密钥。无效的高级字段会在发送测试前自动展开对应 expander 并聚焦字段；默认折叠，200% 文本下沿用单列布局（[Expander 指南](https://learn.microsoft.com/windows/apps/develop/ui/controls/expander)）。
- 内联状态行（`InlineStatusRow`）的进度环和成功/失败图标共用一个 16 × 16 DIP 容器并垂直居中，12 DIP 文本也垂直居中；`UseLayoutRounding` 避免半像素偏移，`MinHeight` 与自动换行保证 200% 文本和多行结果不裁切。图标只作为 Raw 视觉，状态文本保留 Polite 实时区域。
- 窗口背景提供 `Mica`、`Mica Alt`、`Acrylic` 单个下拉框，不标注“推荐”；不可用项禁用，可见小字只说明“不可用项会自动回退为纯色背景”，系统支持、透明效果、节电模式与高对比度的完整原因放在 HelpText。

## 颜色

| 元素 | 色值 |
| --- | --- |
| 波形（浅色） | `#242427` |
| 波形（深色） | `#F3F3F3` |
| 背景 | 透明（Alpha 0） |
| Keyline | `#F3F3F3` |
| 检测点（浅色/深色） | `#D13438` |

高对比度下波形使用系统窗口文字色，检测点使用系统高亮色；画刷定义在 `Styles/Common.xaml` 的 `BrandMarkStrokeBrush` 与 `BrandMarkDotBrush`。交互与告警使用 WinUI 对应的系统语义色。

## 截图

文档截图应来自实际运行的软件，并标明运行状态。当前文档未保留界面截图；新版真实截图须在 Windows 上重新采集，不得使用合成图替代检测结果。
