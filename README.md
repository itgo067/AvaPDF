# AvaPDF

基于 **.NET 10、Avalonia 12.1.5、Semi.Avalonia 12.1.0.1、Ursa 2.3.0、OfficeIMO.Pdf 3.5.3** 的本地 PDF 工具台。项目采用分层架构与按功能拆分的处理器，桌面界面不承载 PDF 业务逻辑，为后续 ASP.NET Core / Web 版本复用核心能力。

## 当前功能

| 分类 | 功能 |
| --- | --- |
| 页面工具 | 多文件合并、逐页/按页数/按范围/按书签（大纲）拆分、页面提取、页面删除、页面旋转（固定角度，或检测文字层与扫描件墨迹后逐页确认转正）、页面重排、页面裁剪（四边留白，可恢复；不删内容） |
| 优化与转换 | 无损优化、图片重采样压缩（图片版重建 / 原地替换图片）、图片转 PDF、原生文本提取为 UTF-8 TXT（扫描页可经 OCR 识别） |
| 导出 | PDF 转图片（PNG/JPEG，36–600 DPI，可限定页面）、提取内嵌图片（按原格式导出，重复引用只导一次） |
| 文档转换 | DOC/DOCX、XLS/XLSX、PPT/PPTX、Markdown、HTML、RTF、TXT 转 PDF，支持转换警告展示 |
| 安全与信息 | 文字/图片水印（居中倾斜、居中水平、整页平铺，五种预设颜色，可置于正文上方或下方）、AES-256 加密、所有者密码解密、标题/作者/主题/关键词编辑、涂黑脱敏（关键词/正则，写出前自动复核）、数字签名（PKCS#12 证书，可选可见签字框与印章图）、签名验证（数学有效性、摘要与证书链，输出报告） |
| 表单与书签 | 读取并填写表单字段（文本/勾选/选项，可扁平化后不再可编辑）、编辑书签（改标题与页码、按正文标题重建、一键清空） |
| 桌面体验 | Ursa NavMenu 分组导航（按名称、描述、分类与别名搜索；收藏与最近使用置顶并持久化到 tool-preferences.json）、Semi 亮色/暗色/跟随系统主题及配色、掩码密码框、文件拖入与排序、启动参数与右键菜单、系统托盘显示/隐藏与退出、GitHub Release 更新提醒、MinVer 版本化发布、后台执行、取消、进度反馈、结果文件打开 |

所有文件均在本机处理。输出文件遇到同名时自动添加序号，不覆盖已有文件。

每个工具怎么用、有哪些坑，见 [使用说明](docs/USAGE.md)；应用内左侧「帮助」页内容相同，支持搜索。

## 运行

要求安装 .NET SDK 10.0.403 或兼容的 .NET 10 SDK。

```bash
dotnet restore AvaPDF.slnx
dotnet run --project src/AvaPDF.Desktop/AvaPDF.Desktop.csproj
```

测试：

```bash
dotnet test AvaPDF.slnx
```

发布 Windows x64 版本（**Native AOT 优先，自包含 CoreCLR 兜底**）：

```powershell
powershell -File eng/publish-desktop.ps1
```

脚本会检测 MSVC 工具链，先运行全部 PDF 功能的 AOT 冒烟测试，再发布桌面程序，并记录体积和三次窗口启动耗时、生成 ZIP；条件不足或验证失败时明确提示并回退到 CoreCLR。强制要求 AOT 时使用 `-RequireAot`。详见 [docs/PUBLISHING.md](docs/PUBLISHING.md) 和 [docs/BENCHMARKS.md](docs/BENCHMARKS.md)。

Windows 安装包与右键菜单见 [docs/WINDOWS_INSTALLER.md](docs/WINDOWS_INSTALLER.md)（安装包有精简版与**自带 OCR 组件的完整版**两种），动态菜单与快速任务设计见 [docs/SHELL_MENU.md](docs/SHELL_MENU.md)。MSIX／商店版的独立打包边界见 [docs/MSIX_PACKAGING.md](docs/MSIX_PACKAGING.md)：**商店版不包含传统右键菜单，Inno Setup 版继续保留**。

Linux 桌面 GUI 包（DEB/AppImage）自 0.4.2 起暂停自动发布（做法与历史取舍见 [docs/LINUX_PACKAGING.md](docs/LINUX_PACKAGING.md)）；Linux 方向转向 **Blazor Server 的 Web 宿主**：可行性调研见 [docs/WEB_HOST_RESEARCH.md](docs/WEB_HOST_RESEARCH.md)，部署到懒猫微服（LPK 容器、持久目录、身份头）见 [docs/WEB_DEPLOY_LAZYCAT.md](docs/WEB_DEPLOY_LAZYCAT.md)，UI 库选型见 [docs/WEB_UI_LIBRARIES.md](docs/WEB_UI_LIBRARIES.md)。需要旧式桌面包时仍可手动运行 `linux-packages.yml`。

## 项目结构

```text
src/
  AvaPDF.Domain/          工具目录、操作标识、结果与进度模型
  AvaPDF.Application/     流抽象、操作请求、参数解析、统一任务入口
  AvaPDF.Pdf.OfficeIMO/   PDF 页面与内容处理器
  AvaPDF.Converters.OfficeIMO/ Word、Excel、PowerPoint 等文档转换适配器
  AvaPDF.Desktop/         Avalonia 12、MVVM、文件对话框、桌面组合根
tests/
  AvaPDF.Tests/           页码解析测试与真实 PDF 操作测试
```

依赖方向：

```text
AvaPDF.Desktop ───────> AvaPDF.Application ───────> AvaPDF.Domain
       │                          ▲
       ├── 仅组合根注册 ─> AvaPDF.Pdf.OfficeIMO ─────┤
       └── 仅组合根注册 ─> AvaPDF.Converters.OfficeIMO ┘
```

更详细的边界和 Web 复用方式见 [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md)，分支与提交规范见 [docs/GIT_WORKFLOW.md](docs/GIT_WORKFLOW.md)，MinVer 版本规则见 [docs/VERSIONING.md](docs/VERSIONING.md)。

## 扩展一个 PDF 工具

1. 在 `PdfOperationKind` 中增加稳定标识，并在 `PdfToolCatalog` 添加描述。
2. 在 Application 层定义请求模型。
3. 在对应 OfficeIMO 适配项目中新增 `PdfOperationHandler<TRequest>`。
4. 在对应模块的依赖注入扩展中注册处理器。
5. 添加真实 PDF 测试；桌面端按参数需求增加对应设置面板。

## 品牌资源

Logo 位于 `src/AvaPDF.Desktop/Assets/`：`Logo.svg` 为完整应用图标，`LogoMark.svg` 为透明图形标，同时提供 PNG 和多尺寸 ICO。修改 SVG 或生成脚本后，可运行 `eng/generate-logo.ps1` 重新生成桌面资源。

## 当前边界

- “优化 PDF”是 OfficeIMO 的**无损结构优化**，不是强制缩小文件或有损图片压缩；没有更小结果时保留原始内容。
- “提取文本”只提取 PDF 原生文本，扫描件需要后续接入 `OfficeIMO.Pdf.Ocr` 与 OCR Provider。
- 加密、签名或带特殊权限的 PDF 可能限制部分改写，错误会显示在界面中，不会绕过安全策略。
- 文档转换会展示 OfficeIMO 返回的字体、资源或版式警告，但不保证复杂文档与 Microsoft Office 导出结果逐页一致。
- 当前版本尚未包含 OCR、页码、PDF/A 转换和 Web 宿主。
