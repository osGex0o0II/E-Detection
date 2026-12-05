# 更新日志

本文件记录项目变更；格式参考 [Keep a Changelog](https://keepachangelog.com/zh-CN/1.1.0/)，版本号遵循语义化版本。

## [Unreleased]

### 变更

- 移除应用内置的网络代理功能（设置页“网络连接”分区、代理地址/认证/密码、LLM/ntfy/更新代理开关与相关服务）；旧 `settings.json` 中的代理字段会在下次保存时丢弃，不影响加载。Windows 系统代理设置不受影响。
- 升级桌面构建依赖：Windows App SDK 2.6.5 → 2.7.0、CommunityToolkit WinUI SettingsControls 8.2 → 8.3、Windows SDK BuildTools 10.0.28000.3231、xunit.v3 4.0.4；`EDetection.Desktop` 目标框架改为 `net11.0-windows10.0.26100.0`，`TargetPlatformMinVersion` 保持 `10.0.17763.0`。
- 新增 Bark 推送（服务地址、分组、测试推送；设备 Key 保存在 Windows 凭据）；顶部设置按钮只保留齿轮图标；界面中的“Native/后端/包完整性/安装形态”等工程术语改为用户语言。
- ntfy 与 Bark 改为并行发送并复用 HTTP 连接；两路都超时时的最坏等待从约 16 秒降至约 8 秒。
- 设置分类、工作台 Tab、状态栏进度/诗词面板与紧凑搜索宿主使用轻量透明度或入场过渡，并遵循系统“减少动画”设置；列表增量同步避免全量重置。

### 修复

- 修复设置页“更新操作”卡片在窄布局下两个内联状态行与按钮重叠的问题；紧凑工作台改为按比例分配高度，保证高 DPI 小工作区下两个滚动面板仍然可达。
- 补齐维护详情、运行日志与设置搜索中残留的“包完整性/安装形态/Native 检测核心”等工程术语；Bark 自建地址会正确拼接 `/push`，并忽略地址中的查询串和片段。
- 修复 960 至 1000 DIP 紧凑布局下工作台不可达的问题；设置区与工作台可独立滚动。
- 为设置分类补充 UI Automation 名称，返回按钮移至左上角，支持 Esc 关闭设置并恢复焦点。
- 对齐开关状态文本、紧凑报告筛选和标题栏设置按钮，补充路径字段的完整值提示。
- 调整更新说明与版本哈希显示，补充版本格式单元测试。

## [v2.0.3] - 2026-11-16

### 变更

- 重新组织设置导航、Windows 标题栏和工作台操作。
- 检测阈值改为显式加载，增加未保存状态检查，并使用带滚动备份的原子写入。
- 扩展配置校验、设置页与桌面 UI 自动化回归检查。

### 修复

- 修正异常明细排序，补充可访问的导航标识和焦点恢复。

更早版本见 [GitHub Releases](https://github.com/osGex0o0II/E-Detection/releases)。

[Unreleased]: https://github.com/osGex0o0II/E-Detection/compare/v2.0.3...main
[v2.0.3]: https://github.com/osGex0o0II/E-Detection/releases/tag/v2.0.3
