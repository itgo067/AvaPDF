# Changelog

## [Unreleased]

尚未发布。这里只累积无需单独发版的改动（发布流程、文档等），待下一次有代码变动时并入新版本章节，不占用独立版本号。

### 文档

- 新增 `docs/WEB_HOST_RESEARCH.md`：Blazor Server 作为 Web 宿主的可行性调研。包含官方约束（SignalR 32 KB 消息上限、`OpenReadStream` 默认 500 KB、粘性会话、Blazor Server 不支持 Native AOT）、推荐架构（薄 UI + 上传/下载端点 + 有界工作队列）、按 OCR 实测数据算出的并发容量、需要改动的现有代码、风险清单与 1–2 天验证计划。
- 新增 `docs/WEB_DEPLOY_LAZYCAT.md`：部署到懒猫微服。微服上跑的是 LPK（lzcapp）容器而非裸 Docker；记录 manifest 字段（镜像、路由、`fix_websocket_header`、`cpus`/`mem_limit`、`/lzcapp/var` 持久化）、镜像设计要求（glibc、CJK 字体、JIT、组件不进镜像）、`X-HC-User-ID` 身份头可直接做任务隔离，以及必须实测的上传体积/WebSocket 稳定性/健康检测/CPU 架构。
- 新增 `docs/WEB_UI_LIBRARIES.md`：Blazor UI 库选型，附 2026-12-04 的 NuGet 版本、许可与下载量对比；推荐 MudBlazor（MIT、44 M 下载、月更），备选 Radzen（更轻）与 Fluent UI（与桌面观感一致），并列出 Server 模式下的交互/上传/本地化注意点。
- `docs/ARCHITECTURE.md` 的「后续 Web 宿主」改为已定方向与具体约束，`README` 与 `docs/LINUX_PACKAGING.md` 的 Linux 说明指向该调研。

## [0.4.3] - 2026-12-04

### 修复

- **完整版安装包自带的 OCR 组件之前根本没被安装。** `MainWindowViewModel` 手写构造工作区时漏了 `IPdfOcrComponentInstaller`，`_ocrComponent` 一直为 `null`：OCR 卡片显示「当前版本没有提供 OCR 组件」、没有任何安装按钮，而跑扫描件时却报「OCR 组件尚未下载」。现在依赖正常注入，**进入「提取文本」工具即静默安装安装包自带的组件**（不联网、不需点击），每次运行前再兜底检查一次。
- 文案纠正：完整版按钮是「安装 OCR 组件（安装包自带）」，精简版才是「下载 OCR 组件（约 120 MB）」；引擎错误从「尚未下载」改为「尚未安装」，与实际状态一致。

### 测试

- 新增 `OcrWorkspaceTests`：断言「提取文本」工作区确实拿到了组件安装器，其它工具不显示 OCR 卡片。`ViewModelFixtures` 改为与桌面应用一致的依赖接线，以后再加参数不会再“只在手工构造时漏传”。

## [0.4.2] - 2026-12-04

### 改变

- Linux 桌面 GUI 包（DEB/AppImage）**暂停自动发布**。Linux 方向转为 Web 宿主，复用 `AvaPDF.Application` 与 OfficeIMO 适配层。`linux-packages.yml`、`packaging/linux` 与打包脚本均保留，需要时手动运行并传入标签；`create-release.yml` 不再自动派发它。

### 修复

- Linux 打包任务在「Run unit tests」一步失败，导致 0.4.1 没有 Linux 包。原因是 0.4.1 新增的 OCR 组件安装测试默认了 Windows：组件本身只有 win-x64 版，`IPdfOcrComponentInstaller` 在其它平台上会直接报告“没有可用组件”，测试却把它当成失败。现在这类用例在非 Windows 平台会说明原因后跳过，Windows 上仍然全跑（这也为以后在 Linux 上跑 Web 宿主测试留好了路）。

## [0.4.1] - 2026-12-04

### 修复

- OCR 组件原来只能从 GitHub 下载，网络受限或根本连不上 GitHub 的用户等于拿不到扫描件识别。现在 Windows 安装包分两种：
  - **精简版** `AvaPDF-<版本>-win-x64-setup.exe`（约 39 MB）：与之前一致，首次用 OCR 时联网下载；
  - **完整版** `AvaPDF-<版本>-win-x64-full-setup.exe`（约 150 MB）：把 `AvaPDF-ocr-win-x64-v1.zip` 放在 `{app}\ocr`，首次用 OCR 时在本地校验并安装，**全程不联网**；转发给同事也只需要这一个文件。
- 组件下载失败（HTTP 404、超时、连不上）的提示不再只报底层错误，而是直接指向可用的替代路径：换完整版安装包，或用「从文件安装」。

### 新增

- 「提取文本」增加「从文件安装…」：导入任何渠道得到的组件压缩包，同样逐文件校验 SHA-256 后安装。宿主机没有配置下载地址时（内网、离线环境）也能开启 OCR。
- `eng/build-installer.ps1 -IncludeOcr` 生成完整版安装包；Release 流程同时构建两种安装包，并用 `test-installer.ps1 -ExpectRelativeFile 'ocr/AvaPDF-ocr-win-x64-v1.zip'` 在装完后确认组件真的落盘。

## [0.4.0] - 2026-12-03

### 新增

- 「提取文本」现在会处理扫描件：没有文字层的页以 200 DPI 渲染后交给 OCR，识别过的页在 TXT 里标为 `===== 第 N 页（OCR） =====`；已有文字层的页仍按原样提取，不渲染也不调用 OCR。
- OCR 识别用 PaddleOCR（PP-OCRv5 中英模型），在本机完成，不上传页面。一页密排 A4（约 24 行中英混排）实测 9–14 秒，首次识别还要 5 秒左右加载模型，之后在本次运行内复用；识别按批推理（batch 8），比逐行默认快约 4 倍。
- OCR 运行时改为按需下载：Paddle 推理原生库与模型解压后约 340 MB，内置会让 ZIP 从 48 MB 涨到 150 MB 以上，因此在「提取文本」里点一次「下载 OCR 组件」（约 120 MB），存到 `%LOCALAPPDATA%\AvaPDF\ocr`，按清单逐个文件校验 SHA-256 后解包。组件缺失或下载失败只会逐页警告，文字层提取照常完成。

### 改进

- OCR 引擎与模型懒加载：不遇到扫描页就不碰原生库，启动耗时和普通提取速度都没有变化。
- 识别改成 batch 8（Paddle 默认逐行）：一页 24 行 A4 从 39.7 秒降到 9.5 秒，结果字符数不变。渲染 DPI 保持 200，因为降到 120–150 既不省时间也换不来好处。
- 扫描页渲染加了单页像素预算（约 9 MP，相当于 A3@200 DPI）：A2 以上的页面自动降 DPI，避免一张大图把峰值内存抬高一个量级。
- 新增可选的性能测量（`OcrThroughputTests`，需要 `AVAPDF_OCR_COMPONENT`）与 `docs/BENCHMARKS.md` 的 OCR 章节：记录单页/多页耗时、工作集峰值与批处理对比，方便以后回归。
- 结果说明现在会如实报出扫描页数量：没装组件时说「未做 OCR」，装了则报识别页数与失败页，不再只给一句「扫描件需要 OCR」。
- Release 流程：当同名 Release 已存在时，改用 `gh release edit` 拿 `CHANGELOG.md` 覆盖标题与描述，而不是直接跳过。之前修正过的发布说明永远进不了页面（0.3.2 页面就仍带着已删除的旧句子）。资产上传本来就带 `--clobber`，重跑不会留下重复文件。
- `CHANGELOG.md` 各版本不再写「包含上一版本的全部功能」这类开头。那段文字会被原样拷到 GitHub Release，而页面上没有上一版本的锚点，链接是断的，信息也是冗余的。
- 清理 `MainWindow` 代码后置里两个已搬到设置页的处理方法（`OnAboutClick`、`OnSaveProxyClick`），它们已无对应控件引用。

### 文档

- `docs/VERSIONING.md` 补上版本章节的写作约定，并说明重跑同一标签会刷新描述同时重打一次包。
- `docs/PUBLISHING.md` 的 Release 章节同步覆盖语义。
- `docs/USAGE.md` 与 `docs/BENCHMARKS.md` 补上扫描件 OCR 的用法边界与实测数据（耗时、工作集峰值、批处理对比）。

### 构建

- 新增 `eng/ocr-component` 打包工具与 `eng/build-ocr-component.ps1`，产出 `AvaPDF-ocr-win-x64-v1.zip`（原生库 + 模型 + SHA-256 清单），由 Windows Release 工作流随发布资产上传。改原生库或模型时必须同步调大 `PdfOcrComponent.Version`，否则安装器会拒绝旧清单。
- CI 现在会先打包 OCR 组件，再用它跑一遍真实 OCR 测试（`AVAPDF_OCR_COMPONENT` 环境变量），这样模型资源名、原生库集合和 PaddleSharp 调用出错会在 PR 阶段暴露。
- Native AOT 发布把 `IL3000` 加入 `WarningsNotAsErrors`。可选 OCR 组件引入的 OpenCvSharp 会被裁剪分析扫到，它的 `Assembly.Location` 探测在 AOT 下必然为空；我们按目录加载原生库，不依赖这个路径。

## [0.3.2] - 2026-11-30

### 修复

- 修复 Native AOT 版本一选工具就崩溃：侧边栏收藏与最近使用用反射方式读写 JSON，而 AOT 发布默认禁用反射序列化（`JsonSerializerIsReflectionEnabledByDefault=false`），`ToolPreferencesService.Save()` 会抛 `InvalidOperationException` 并且未被捕获。带 `--tool` 启动（右键菜单快速操作）和点击侧边栏任意工具都会触发，表现为进程直接退出（`0xc0000409`）。现改用源生成的 `ToolPreferencesJsonContext`，并把序列化异常降级为“本次不记录偏好”，不再影响启动。
- 发布流程新增 CLI 自检（`eng/test-desktop-cli.ps1`）：用**刚发布的那个可执行文件**把 29 个工具入口逐个拉起窗口，再用 `--auto` 真跑一遍「提取文本」与「TXT 转 PDF」并检查产物落盘，总计约一分钟。此前的 AOT 任务只测普通启动，因此没能拦住 0.3.0/0.3.1 的这个崩溃。

### 改进

- 新增内建自检 `--self-test=<目录>`：在**发布出来的那个可执行文件**里，用界面同款的 DI 处理器真跑 11 项操作——压缩（Skia 重编码）、PDF 转图片、裁剪、涂黑、水印、书签、提取文本、加密、解密、签名（Pkcs）、验签。结果写入目录下的 `self-test-report.txt`，失败返回退出码 1。
- 删除独立的 `tests/AvaPDF.AotSmoke` 工程：它编译要两三分钟，测的却是一个用户永远拿不到的程序，而本次崩溃正好发生在它碰不到的桌面层。改为验证已发布的二进制，耗时从分钟级降到秒级。`publish-desktop.ps1` 的 `-SkipAotSmoke` 开关相应改为 `-SkipCliCheck`。

## [0.3.1] - 2026-11-30

仅修复构建依赖问题，界面与行为无变化。

### 修复

- 升级 `System.Security.Cryptography.Pkcs` 由 9.0.0 到 10.0.15。旧版本命中了两个已知漏洞公告（GHSA-2fmv-rv2c-59x7 中危、GHSA-846f-f764-76mx 高危），CI 的 NuGet 审计把 `NU1902`/`NU1903` 当作错误，导致还原失败、发布流程中断：`0.3.0` 的 Release 因此没有产物。本地因包缓存未重新还原而没暴露这个问题。

## [0.3.0] - 2026-11-30

工具箱由 20 个工具增加到 29 个。

### 新增

- 新增「压缩 PDF」：按目标分辨率与质量重采样图片。提供两种引擎——「图片版重建」整份重画为图片，降幅最大但文字层不再可搜索；「原地替换图片」保留文字与书签，无法安全替换的图片会跳过并计数。压不下来时自动保留原文件。
- 新增「PDF 转图片」：按 36–600 DPI 把选中页面导出为 PNG 或 JPEG，文件名带页码。
- 新增「提取内嵌图片」：按原始格式导出文档里的图片，同一张图被多页引用只导一次，无法落盘的格式跳过并计数。
- 新增「裁剪页面」：按四边留白裁剪可见区域（毫米或点），可一键恢复完整页面。裁剪只改变可见区域，不删除页面内容。
- 新增「涂黑脱敏」：按关键词或正则搜索并涂黑，命中所在的整行会被涂掉以免残留半个字；写出前自动复核是否有残留，复核未通过会在结果中提示。
- 新增「填写表单」：读取可填写字段后逐项填值（文本、勾选、选项），可选扁平化使表单不再可编辑；签名域会被跳过并计数。
- 新增「编辑书签」：读取现有大纲后修改标题、级别与页码，也可按正文标题重建或一键清空。
- 新增「验证签名」：校验签名值、摘要与证书链，输出中文验证报告（签名人、时间、理由、地点、证书主题/颁发者/指纹与诊断信息）。不联网检查吊销状态，也不验证可信时间戳，报告中会明确标注。
- 新增「数字签名」：使用 PKCS#12（.pfx/.p12）证书签名，可选可见签字框（四角位置、页码、尺寸、框内文字）与印章图；签名后自动自检，并在结果里给出验证结论。证书过期、不含私钥或密码错误会直接拒绝并说明原因。
- 「旋转页面」新增「自动检测方向」：按文字层逐页给出建议角度；扫描件用墨迹分布判断是否侧躺。检测结果以列表呈现，可逐页确认后再应用，判断不了的页保留原样并列出页码。
- 「拆分 PDF」新增「按书签（大纲）拆分」：按指定级别的书签切分，文件名带上书签标题；第一个书签之前的页单独成为「前置页」，同一页上的多个书签合并为一份。
- 侧边栏新增搜索、收藏与最近使用：搜索支持工具名、描述、分类与别名（例如「去密码」「盖章」「白边」「抠图」）；收藏在点击 ☆ 时记录，最近使用保留 5 条，两者写入 `tool-preferences.json`，重启后自动恢复。
- 新增应用内「帮助」页：按分类列出全部工具的用法与注意事项，支持页内搜索，与「设置」互斥；同时新增仓库文档 `docs/USAGE.md`。

### 改进

- 水印：新增居中水平与整页平铺布局、五种预设颜色、可置于正文上方或下方、按页宽自动铺开；中文依赖系统字体，缺少字体时给出明确提示而不是生成空白框。
- 侧边栏：分组按固定顺序排列并显示条目数，条目名字前加图标字符；当前工具所在分组自动展开，搜索时全部分组展开；工具数量改为实时计数（此前固定显示 20）。
- 压缩：分批渲染以控制内存占用、强制保持原页面尺寸、JPEG 与无损 PNG 之间取较小者、灰度页面保持灰度编码。
- 图片编解码抽到独立的 `AvaPDF.Images.Skia` 项目，PDF 核心项目不再承载原生图片依赖；AOT 冒烟加入压缩场景。
- 签名与验签抽到独立的 `AvaPDF.Signing.OfficeIMO` 项目（`System.Security.Cryptography.Pkcs`），PDF 核心项目仍不依赖加密库。
- 桌面 Native AOT 发布在引入 SkiaSharp 与签名依赖后仍通过验证，未新增裁剪警告。
- 自动化测试由约 90 个增加到 302 个：新增渲染级断言（未改动页逐字节一致、页面尺寸、涂黑结果、签字框外观）以及搜索规则、偏好持久化、帮助内容的一致性守卫。

### 修复

- 处理完成后状态栏偶尔仍停留在中间进度文案：任务结束时不再接受晚到的进度回调，改为固定显示最终结果。

## [0.2.6] - 2026-11-06

### 修复

- Release 上传步骤同时扫描 `artifacts/publish` 和 `artifacts/velopack`，确保 Velopack 安装包、更新包和 `releases.win.json` 都进入 GitHub Release。

## [0.2.5] - 2026-11-06

### 新增

- 更新横幅支持“下载并重启更新”，通过 Velopack 自动下载、校验、安装并重启到最新版本。
- Release 同时上传 Velopack 更新包和 `releases.win.json`，首次使用 Velopack Setup 安装后即可一键升级。
- 新增网络代理选项：跟随系统代理、不使用代理、自定义 HTTP 代理，应用于 Release 检查和更新下载。
- 自定义代理仅支持 HTTP/HTTPS，不保存账号或密码。

### 改进

- Velopack 安装和更新钩子同步维护右键 Shell 注册，使用 Restart Manager 处理被占用的 Shell DLL。

## [0.2.4] - 2026-11-06

### 新增

- 应用启动后仅检查一次 GitHub 最新 Release，发现更高版本时在窗口顶部显示更新提醒。
- 更新提醒显示当前版本和最新版本，可直接打开 Release 页面，也可忽略该版本，后续启动不再重复提醒。
- 版本比较支持正式版、alpha、beta、rc 和 MinVer 提交高度；离线、超时或 API 限流不会阻断应用启动。

### 修复

- 更新检查固定使用 `https://api.github.com/repos/itgo067/AvaPDF/releases/latest`，避免错误的仓库 API 地址。

## [0.2.3] - 2026-11-06

### 修复

- Windows 安装验证改用纳入版本控制的 `tests/Fixtures/StartupSample.pdf`，避免 CI 因缺少本地 `artifacts` 测试文件而失败。

## [0.2.2] - 2026-11-06

### 修复

- 为 Release 编排工作流补充 `actions: write` 权限，确保创建 Release 后能够调用 Windows 和 Linux 构建工作流上传产物。

## [0.2.1] - 2026-11-06

### 修复

- 修复由 `GITHUB_TOKEN` 创建 Release 时不会自动触发后续工作流的问题；创建 Release 后现在会显式调用 Windows 和 Linux 构建，并传入版本标签上传安装包。

## [0.2.0] - 2026-11-06

### 新增

- Windows Inno Setup 安装包，支持当前用户安装、旧版本卸载升级、开始菜单和桌面快捷方式。
- 原生 COM 右键菜单，支持 PDF、Word、Excel、PowerPoint、Markdown、HTML、RTF、TXT 和常见图片格式。
- 单个 PDF 可快速提取文本；多个 PDF 可进入合并工作区确认顺序；文档和图片可转换或批量转换为 PDF。
- 右键任务支持多选、中文路径、长路径和一次性 JSON 任务协议；所有输出均使用新文件，不覆盖源文件。
- Linux DEB 和 AppImage 发布，包含 KDE、GNOME、MATE、Cinnamon 和 XFCE 的任务入口。
- 系统托盘支持显示/隐藏主窗口、打开输出目录和退出；关闭主窗口时可隐藏到托盘并继续后台任务。
- 关于窗口显示 MinVer 版本和提交信息，并链接到 GitHub 仓库。

### 改进

- Linux 内置 CJK 字体回退，改善中文 PDF 创建和转换的兼容性。
- 安装、升级、卸载及 Shell 集成都加入自动化验证，覆盖真实 `InvokeCommand` 和中文路径输出。
- MSIX 原型明确商店版不包含传统 COM 右键扩展，避免未验证的 Shell 集成进入商店包。
- CI 支持推送 `v*` 标签后自动创建 GitHub Release，并上传 Windows、Linux 发布产物。
- 日常 CI 使用轻量 Desktop AOT 构建和启动验证，完整 AotSmoke 保留为 Release 必检项。
- 发布构建不再生成发布包不需要的原生调试符号，并缓存 NuGet、AppImageTool 和 Inno Setup，降低构建时间和网络依赖。

### 修复

- 修复旧版本卸载器查找、升级等待和卸载清理问题。
- 修复 Linux KDE 服务菜单校验及非 root 环境的 Python 缓存写入失败。
- 修复 Avalonia 启动文件载入时机，确保外部调用在窗口初始化后载入文件。
- 修复已知 Ursa AOT 警告的发布策略，仅允许指定警告，不错误屏蔽其他裁剪问题。
