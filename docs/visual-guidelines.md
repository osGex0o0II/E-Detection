# 视觉规范

[文档索引](README.md)

## 标志

Logo 使用深灰色数据波形、浅色背景和一个红色检测点，不采用渐变与装饰性图形。README 中以 104 × 104 px 居中显示。

- [SVG 标志](images/e-detection-logo.svg)
- Windows 图标：[app.ico](../desktop/EDetection.Desktop/Assets/Icons/app.ico) 和 [running.ico](../desktop/EDetection.Desktop/Assets/Icons/running.ico)
- 标题栏使用同一波形，线条颜色随系统深浅色主题调整。

### 标题栏品牌

- 标题栏高度 48 DIP，Logo 28 × 28 DIP，距窗口左缘 16 DIP。
- 品牌文字「E-Detection」为 14 DIP SemiBold，与 Logo 间距 8 DIP，垂直居中，单行省略。
- `TitleBar.Title` 保持为空，避免系统标题与品牌文字重复；窗口标题仍为 `E-Detection`，供任务栏、Alt+Tab 与讲述人使用。
- Logo 对 UI Automation 暴露为 Raw，品牌容器不设置 AutomationName，避免重复的 Group 名称。
- 设置按钮保持右侧图标布局，并与系统标题按钮顶边对齐；标题栏空白区域保持可拖动。

## 布局

- 宽度低于 900 DIP 时，设置栏与工作台上下堆叠。
- 900 DIP 及以上保持左右两列：设置栏宽为 `clamp(31% 客户区宽度, 300, 340)` DIP；960 DIP 时约 300 DIP，1080 DIP 时约 335 DIP，1100 DIP 及以上为 340 DIP，剩余宽度归工作台。
- 960 DIP 宽度下右侧工作台约 612–624 DIP（520 高度为 624，700 高度为 612），内容宽至少 590 DIP；右侧工作台使用 2×2 指标卡、上下排列的风险区，以及换行的明细筛选；允许纵向滚动，不允许横向滚动。
- 输入/报告路径为单行 `[TextBox *][32 DIP 浏览按钮]`：按钮与 TextBox 同高、同一垂直带，无第二行；TextBox 使用 `CornerRadius="4,0,0,4"` 和 `TextWrapping="NoWrap"`，按钮使用 `0,4,4,0` 外角，完整路径保留在 ToolTip 与 HelpText 中。200% 文本缩放时 TextBox 增高，按钮通过 `VerticalAlignment="Stretch"` 随同增高，14 DIP 图标不参与文本缩放，避免裁切。
- 明细筛选的等级列与类型列、明细表的等级/设备/异常/建议列、运行记录的时间/类型列与报告历史状态列均按内容自适应并保留最小宽度；等级列最小 56 DIP，异常值列在 `detail_output=false` 时整列折叠并切换无值模板，时间/类型列最小 76/72 DIP，避免 200% 文本缩放下裁切或留下空白列。
- 200% 文本缩放时，内联状态行使用 `MinHeight` 并换行，长按钮的图标与文字改为 `Grid` 布局让文字换行；明细操作行在有效宽度不足时纵向堆叠，密集列表不启用横向滚动。纯图标按钮保持 32 DIP 点击区。
- “关于”页与设置页共用 `SettingsGroupStyle` 卡片表面；系统/硬件信息与构建信息使用可换行的纵向行，技术路径只出现在“技术信息”折叠区。

## 颜色

| 元素 | 色值 |
| --- | --- |
| 波形 | `#242427` |
| 背景 | `#F8F8F8` |
| 边框 | `#E4E4E7` |
| 检测点 | `#D13438` |

交互与告警使用 WinUI 对应的系统语义色。

## 截图

文档截图应来自实际运行的软件，并标明运行状态。当前文档未保留界面截图；新版真实截图须在 Windows 上重新采集，不得使用合成图替代检测结果。
