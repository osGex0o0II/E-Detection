<p align="center">
  <img src="docs/images/e-detection-logo.svg" alt="E-Detection 标志" width="104" height="104" />
</p>

<h1 align="center">E-Detection</h1>
<p align="center">Windows 电力数据异常检测工具</p>
<p align="center">
  <img src="https://img.shields.io/badge/.NET-11-555555?style=flat-square&amp;labelColor=333333" alt=".NET 11" />
  <img src="https://img.shields.io/badge/WinUI-3-555555?style=flat-square&amp;labelColor=333333" alt="WinUI 3" />
  <img src="https://img.shields.io/badge/Windows-x64-555555?style=flat-square&amp;labelColor=333333" alt="Windows x64" />
</p>
<p align="center">
  <a href="https://github.com/osGex0o0II/E-Detection/releases/latest">下载</a> ·
  <a href="#快速开始">快速开始</a> ·
  <a href="docs/README.md">开发文档</a>
</p>

批量检测电力监控与 SCADA CSV 日报，生成 Excel 检测报告。

## 功能

- **电气异常**：电压、电流、功率、功率因数、温度，CT 极性及 PT 接线异常。
- **设备状态**：离线、传感器故障/未配置、数据冻结/恒定。
- **CSV 处理**：递归扫描，支持 UTF-8、GB18030、GBK 等编码与常见测点列名。
- **结果查看**：异常明细、设备汇总、报告历史、Excel 导出。

Windows 10（1809+）/ 11 · x64 · 本地运行。

## 快速开始

1. 从 [Releases](https://github.com/osGex0o0II/E-Detection/releases/latest) 下载并运行 Windows x64 安装包。
2. 选择 CSV 输入、报告输出目录，按需调整阈值。
3. 导出时开启“生成 Excel 报告”，点击“开始检测”。

检测只读 CSV。设备档案可在「设置 → 设备档案」直接编辑，修改后点击「保存档案」。点击「已保存」查看当前输入目录的档案，日报移走后仍可查看。检测完成后可复制简短摘要。

报告中的「文件清单」列出本次所有输入，「设备状态」按设备和回路汇总。正常仅指已检测项目未发现异常。高压回路未设置阈值时标为未检测，采样不足时单独标注。

「设置 → 数据归档」可修改归档目录，预览并复制档案。建议先整理日报再迁移档案。迁移优先使用相对路径，其次匹配唯一同名设备或回路。空目录保留原路径，已有设置不覆盖。

如需整理日报，选择归档目录，点击「归档数据」。程序按历史文件名去除日期后匹配子目录，确认预览后才移动原文件。无匹配、重名或去向不唯一的文件留在原处。空目录首次归档仅按带日期的「设备名运行日报」建立子目录，确认前不写入。输入和归档目录相同时只整理根目录散放的 CSV。

## 开发

构建需 .NET SDK 11.0.100；仓库根的 `EDetection.slnx` 是统一解决方案入口，持续集成使用 `desktop/EDetection.Desktop.slnx`。命令见 [桌面开发指南](desktop/README.md)，设计与数据见 [技术文档](docs/README.md)，版本变更见 [更新日志](docs/CHANGELOG.md)。参与开发前请阅读 [贡献指南](.github/CONTRIBUTING.md)。

## 发布与许可

签名状态见 [Releases](https://github.com/osGex0o0II/E-Detection/releases/latest)；未签名安装包可能触发安全提示。SHA-256 仅验证文件完整性，不能验证发布者身份。

本修订中的项目自有代码和文档采用 [MIT + NO CLAUDE (MITNC-1.0)](LICENSE)。该许可证允许商业使用，排除 Anthropic 及第 2 条定义的其他主体。独立用户可为自身与 Anthropic 无关的目的选择工具。再分发须遵守第 1、2 条。

已按 MIT 发布的版本沿用原许可。[第三方组件](docs/THIRD-PARTY-NOTICES.md) 保留各自许可。v2.0.3 及更早版本的二进制发布包在 MIT 许可证引入仓库之前构建，未随包附带 `LICENSE`；从 2.0.4 起，安装器附带 `LICENSE` 和 `THIRD-PARTY-NOTICES.md`。安全漏洞请按 [安全策略](.github/SECURITY.md) 私下报告，不要公开 Issue。参与与支持见 [贡献指南](.github/CONTRIBUTING.md)、[行为准则](.github/CODE_OF_CONDUCT.md) 与 [支持](.github/SUPPORT.md)。
