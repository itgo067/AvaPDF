# Blazor UI 库调研

记录日期：2026-12-04。目标：为 `AvaPDF.Web`（Blazor Server）选一套 UI 组件库。数据来自 NuGet 官方 API（版本与下载量为 2026-12-04 查询结果），其余为定性判断，标注了哪些需要在 spike 里验证。

## 一、这个产品到底需要什么

先按需求收窄，绝大多数「组件多」的卖点我们用不上：

| 需求 | 用到的组件 |
| --- | --- |
| 选文件、拖拽、多文件排序 | 上传组件（底层是 `InputFile`）+ 列表 |
| 工具参数（页码范围、角度、DPI、密码、证书路径） | 文本框、数字框、下拉、开关、密码框 |
| 执行与进度 | 进度条、按钮 loading、可取消 |
| 结果与警告 | 结果列表、下载链接、警告折叠面板、对话框 |
| 页面结构 | 侧边导航/搜索、卡片、主题切换（亮/暗）、响应式（手机客户端会访问） |
| 中文 | 组件内建文案的本地化能力（至少能覆盖日期、分页、上传提示） |

不需要：复杂数据网格（服务端分页/虚拟化/聚合）、图表、日程、富文本编辑器、报表。

## 二、候选对比

| 库 | 许可 | 最新稳定版（日期） | NuGet 下载量 | 目标框架 | 说明 |
| --- | --- | --- | ---: | --- | --- |
| **MudBlazor** | MIT | 9.14.0（2026-11-16） | 44.3 M | net8/9/10/11 | Material 风格；`MudFileUpload`、`MudProgressLinear`、`MudDataGrid`、`MudDialog`、`MudTheme`；社区最大，发版最勤 |
| **Radzen.Blazor** | MIT | 13.4.2（2026-12-02） | 23.9 M | net9/10/11 | 组件免费（Studio 收费不影响使用）；`RadzenFileInput`/`RadzenUpload`、`DialogService`、`NotificationService`，API 面小 |
| **Fluent UI Blazor** | MIT | 5.1.0（2026-11-16） | 5.0 M | net8/9/10/11 | 微软官方，Fluent 2 设计；`FluentInputFile`、`FluentProgressRing`、`FluentDataGrid`；与桌面版 Semi/Fluent 观感最接近 |
| **BootstrapBlazor** | Apache-2.0 | 11.2.0（2026-12-01） | 6.0 M | net6–11 | 中文文档与中文社区最好；组件极全，Bootstrap 5 风格，含 `Upload`/`Table`/`Dialog` |
| Ant Design Blazor | MIT | 1.6.2（2026-06-16） | 3.0 M | net5–10 | 观感精致、中文生态好，但近半年没发版，节奏偏慢 |
| Blazorise | 混合（核心 MIT，部分 provider/主题商业） | 2.4.4（2026-11-30） | 7.5 M | net8/9/10/11 | Bootstrap provider 免费够用，但「哪部分免费」需要逐个确认，决策成本高 |
| MASA.Blazor | MIT | 1.11.9（2026-01-21） | 1.3 M | net6–9 | Material 风格，近 10 个月无更新，且未列 net10 |
| Syncfusion Blazor | 商业（有社区免费许可） | 35.2.15（2026-11-30） | 4.4 M（Grid） | net8/9/10/11 | 组件最全、质量高；许可条款与「社区版」门槛需要法务确认 |
| Smart.Blazor | 商业 | 27.0.1（2026-08-22） | 0.4 M | net6–10 | 生态小，资料少 |
| DevExpress Blazor | 商业 | 26.1.6（2026-10-23） | 1.3 M | net8 | 只到 net8，且授权成本高 |

## 三、结论

**首选 MudBlazor**，理由按重要性排序：

1. **活跃度与寿命**：44 M 下载、几乎每月发版、已跟到 net11，是这几个里最不可能半路停更的（MASA 和 AntDesign 的更新节奏已经能看出风险）。
2. **组件刚好覆盖我们的需求**：`MudFileUpload`（底层就是 `InputFile`，Server 模式下可用）、`MudProgressLinear`、`MudDialog`/`MudSnackbar`、`MudTheme` 亮暗切换、`MudNavMenu` 侧栏。
3. **MIT 没有许可陷阱**：不像 Blazorise/Syncfusion 要逐条确认「商用/免费额度」。
4. **样式可覆盖**：Material 观感和桌面版的 Semi/Fluent 不一样，但主题变量足够改出接近的观感；如果追求 1:1 观感，再考虑 Fluent UI。

备选：

- **Radzen.Blazor**：如果希望 UI 更「素」、组件 API 更少、并且自带 `DialogService`/`NotificationService`（命令式调用，适合「任务完成后弹通知」），它比 MudBlazor 更轻。
- **Fluent UI Blazor**：如果 Web 与 Windows 桌面版要保持同一套视觉语言（Fluent 2 / Semi），这是最短路径；代价是 v4→v5 的 API 变动历史，需要锁版本。
- **BootstrapBlazor**：如果团队更习惯看中文文档、并且需要中后台式的大量现成组件（它确实中文资料最好）。

不建议：MASA.Blazor（停更风险 + 无 net10）、AntDesign Blazor（节奏慢）、商业套件（我们不需要它们的杀手级能力，却要背许可与升级成本）。

## 四、Blazor Server 下的具体注意点

1. **交互模式**：这些库的交互组件都要求 `@rendermode InteractiveServer`。`MudDialogProvider` / `MudSnackbarProvider` / `RadzenDialog` 这类 provider 必须放在**已经进入交互模式**的布局里，放在 SSR 壳里会表现为「点了没反应」。
2. **文件上传**：MudBlazor/Radzen/Fluent 的上传组件都薄封装 `InputFile`，所以 `docs/WEB_HOST_RESEARCH.md` 里那几条约束照样适用——显式 `maxAllowedSize`、直接落盘、`MaximumParallelInvocationsPerClient` 保持 1。
3. **静态资源**：组件库通过 `_content/<package>/...` 提供 CSS/JS；微服给的是子域名根路径，所以不需要 `<base href>` 折腾。但如果以后要挂到子路径，记得同步 `UsePathBase`。
4. **体积**：MudBlazor 的 CSS + JS 约 1 MB 级别（压缩后小得多），走微服内网可忽略；不要为了省这点体积去上 CDN，内网设备可能没有外网。
5. **本地化**：MudBlazor 用 `MudLocalizer` 提供中文文案（社区有 zh-CN 资源，也可自己写一个 `IStringLocalizer`）；Radzen 的日期/分页文案也能替换。我们的业务文案本来就是中文为主，不要指望库帮我们翻译。
6. **可访问性与手机**：微服客户端覆盖手机，所以选型时要看组件的响应式行为（表格在窄屏会横滚、对话框在手机上是否全屏）。MudBlazor 的 `MudDialog` 支持 `FullWidth`，Radzen 的 `Dialog` 也支持，这一条在 spike 里用手机看一遍。

## 五、spike 里要验证的清单

1. 一个页面里同时放 `MudFileUpload` + `MudProgressLinear` + `MudDialog`，上传 100 MB 文件并取消，看内存与 UI 是否卡住；
2. 亮/暗主题切换是否影响 PDF 预览区域（将来要显示页面缩略图）；
3. 手机客户端（微服 App 内嵌浏览器）打开同一页面，检查上传按钮、对话框、侧边栏；
4. 中文文案：日期、分页、上传提示是否漏英文；
5. 首屏加载时间（Server 模式下 UI 库的 CSS/JS 走 `_content/`，确认没被 ingress 缓存策略坑）。

## 六、如果以后要换

UI 库只出现在 `AvaPDF.Web` 这一层，应用层（`AvaPDF.Application`、各 handler、OCR 引擎）完全不感知。所以「先用 MudBlazor 把功能跑通，视觉不满意再换 Fluent UI」的成本主要是重写 Razor 组件，不涉及业务代码——这也是建议先用最稳的库、而不是先纠结观感的原因。
