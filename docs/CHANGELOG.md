# 更新日志

本文件记录项目变更；格式参考 [Keep a Changelog](https://keepachangelog.com/zh-CN/1.1.0/)，版本号遵循语义化版本。

## [Unreleased]

### 变更

- 设置页导航改为始终展开的左侧 `NavigationView`（216 DIP），搜索框固定在 pane header，“关于”移入 pane footer；页头只保留标题，页脚改为 `[返回][应用]` 两列。检测设置的“另存为…”移到检测分类标题行右侧；“应用”在检测设置变脏或有待提交编辑时启用，保存成功后反馈“检测设置已保存并应用。”。
- 检测设置脏状态改为逐项 `DetectionConfigSettingsComparer` 比较（16 项，NaN/NaN 与 -0/0 相等），不再依赖 JSON 序列化；设置内容宽度按滚动视口计算并禁止横向滚动。

## [v2.0.4] - 2026-12-05

### 变更

- 仓库布局整理：社区健康文件移至 `.github/`，`CHANGELOG.md` 与 `THIRD-PARTY-NOTICES.md` 移至 `docs/`；发布说明继续从 `docs/CHANGELOG.md` 提取，发布包仍包含 `LICENSE` 与 `THIRD-PARTY-NOTICES.md`。
- 移除应用内置的网络代理功能（设置页“网络连接”分区、代理地址/认证/密码、LLM/ntfy/更新代理开关与相关服务）；旧 `settings.json` 中的代理字段会在下次保存时丢弃，不影响加载。Windows 系统代理设置不受影响。
- 升级桌面构建依赖：Windows App SDK 2.6.5 → 2.7.0、CommunityToolkit WinUI SettingsControls 8.2 → 8.3、Windows SDK BuildTools 10.0.28000.3231、xunit.v3 4.0.4；`EDetection.Desktop` 目标框架改为 `net11.0-windows10.0.26100.0`，`TargetPlatformMinVersion` 保持 `10.0.17763.0`。
- 新增 Bark 推送（服务地址、分组、测试推送；设备 Key 保存在 Windows 凭据）；顶部设置按钮只保留齿轮图标；界面中的“Native/后端/包完整性/安装形态”等工程术语改为用户语言。
- ntfy 与 Bark 改为并行发送并复用 HTTP 连接；两路都超时时的最坏等待从约 16 秒降至约 8 秒。
- 顶部诗词改为静默预取：移除刷新按钮和“已刷新”提示；新诗句先进入待应用状态，仅在面板不可见或设置变更后的短暂淡入淡出时替换。成功请求后 15 分钟内不重复拉取，403/429/5xx 依次退避 5/15/60 分钟，其他失败退避 5 分钟。
- 新增诗词体裁选择（默认随机，内置 13 个体裁；“唐诗”展开为具体唐诗体裁）；旧 `/api/poems/random` 返回 404 时自动回退到 `/api/v1/poems/random`，并按服务地址缓存 v1 路径，403/429/5xx 不触发回退。
- 设置分类改为 6 个缓存面板（覆盖 11 个 section）由 `ContentControl` 切换，使用平台 `ContentThemeTransition`；工作台 Tab、状态栏进度/诗词面板与紧凑搜索宿主保留轻量透明度或入场过渡，均遵循系统“减少动画”设置；列表增量同步避免全量重置。
- 最小窗口调整为 960×520 DIP（默认 1240×760）；高度低于 620 DIP 或扣除标题栏后低于 560 DIP 时启用紧凑高度布局，状态带收为单行、设置页收紧间距并把页脚四个动作排成 2×2。设置内容与表单改用 `MaxWidth` + `Stretch`，窄窗口不再挤压主要控件。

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
