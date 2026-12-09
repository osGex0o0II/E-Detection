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
- 960 DIP 宽度保持左右两列：设置栏约 340 DIP，右侧工作合约 584 DIP。
- 右侧工作台在 960 DIP 下使用 2×2 指标卡、上下排列的风险区，以及换行的明细筛选；允许纵向滚动，不允许横向滚动。
- 明细筛选的等级列与类型列按内容自适应，等级列最小 56 DIP，避免 200% 文本缩放下裁切。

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
