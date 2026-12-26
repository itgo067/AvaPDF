# 架构说明

## 设计目标

1. PDF 用例不依赖 Avalonia、Windows 路径或桌面文件对话框。
2. OfficeIMO 仅出现在基础设施适配项目中，业务协议不泄露第三方类型。
3. 每项操作独立注册、独立测试，后续可继续按业务模块拆成程序集。
4. 桌面端与未来 Web 端共享同一套请求、校验、调度和 PDF 处理器。

## 各层职责

### Domain

包含稳定的 `PdfOperationKind`、工具元数据、操作结果和进度模型。无第三方依赖，不执行 I/O。

### Application

`PdfJobService` 是统一应用入口，根据操作标识分派到 `IPdfOperationHandler`。请求对象携带该操作需要的全部参数。

输入输出通过以下抽象解耦宿主：

- `IPdfSource`：按需提供只读流，可来自本地文件、HTTP 上传、对象存储。
- `IPdfOutputTarget`：按文件名创建输出流，宿主决定覆盖、临时文件、下载或存储策略。

`PageRangeExpression` 在引擎外完成基础格式、页码边界、空范围和重复页策略校验。

### PDF / OfficeIMO

每个 Handler 只负责一项 PDF 操作。`OfficePdf` 集中处理流加载、保存、进度和通用文件名逻辑。依赖注入通过 `AddOfficeImoPdf()` 一次注册。

OfficeIMO 的加载方法会快照输入，因此输入流在加载后即可释放；输出流由 Handler 和宿主共同确定生命周期。

### Document converters / OfficeIMO

`AvaPDF.Converters.OfficeIMO` 独立承载 Word、Excel、PowerPoint、Markdown、HTML、RTF 和 TXT 转 PDF，避免这些格式依赖进入 PDF 页面处理模块。每个 Handler 使用统一的流式转换管线，返回输出文件及结构化警告，并通过 `AddOfficeImoDocumentConverters()` 注册。

`DocumentToPdfRequest.ResourceBaseDirectory` 是宿主明确授权的资源根目录。桌面端只传入所选 Markdown/HTML 文件所在目录，用于解析相对图片和资源；Web 宿主需要自行设置隔离目录，不能直接信任上传路径。远程资源解析默认不开启。

### OCR / PaddleSharp

`AvaPDF.Ocr.PaddleSharp` 实现 `IPdfOcrEngine`，通过 `AddPaddleSharpPdfOcr()` 注册。应用只引用托管绑定（约 1 MB），Paddle 推理原生库与 PP-OCRv5 模型由 `eng/build-ocr-component.ps1` 打成 `AvaPDF-ocr-win-x64-v<版本>.zip`：Windows 安装包把它放在 `current\ocr` 里随包分发，Web 和 Linux 作为 Release 资产使用；`IPdfOcrComponentInstaller` 按清单逐个文件校验 SHA-256 后解包到用户目录。

- 引擎与模型懒加载：不遇到扫描页就不会碰原生库，启动耗时不受影响。
- 安装包内置组件压缩包，`PdfOcrOptions.BundledArchivePath` 指向它；`InstallAsync` 优先用本地副本，不先联网。绿色版没有副本时才退回下载，用户也可以用「从文件安装」手动导入。
- 解包后的原生库目录通过 `SetDllDirectory` + `PATH` 加入搜索路径；已用 Native AOT 发布物验证过可加载。
- 组件版本号写在 `PdfOcrComponent`，改原生库或模型必须一起升版本，安装器会拒绝版本不符的包。
- `ExtractTextPdfHandler` 用 `ReadForInspection` 按页读取：字体映射无法解码的页不会让整份文档失败，而是按扫描页处理；OCR 不可用时降级为逐页警告，不影响文字层提取。渲染器画不出这类页时，直接从整页扫描图取像素交给 OCR。

### Desktop

- `MainWindowViewModel`：工具目录和当前工具。
- `ToolWorkspaceViewModel`：文件列表、参数、任务生命周期和结果。
- `FileDialogService`：Avalonia StorageProvider 对话框。
- `LocalPdfSource` / `LocalPdfOutputTarget`：Application 流抽象的本地文件实现。
- `SingleInstanceService`：命名互斥量 + 命名管道，保证同一次安装只有一个进程。后启动的实例把命令行交接给运行中的实例（由它把窗口提到前台并应用 `StartupOptions`）后自己退出；名字由安装目录派生，绿色版与安装版、开发构建与已安装版本可以并存。`--self-test` 不参与单实例，发布验证依赖它的退出码。
- `App`：唯一的依赖注入组合根。

PDF 工作通过 `Task.Run` 移出 UI 线程，并传递取消令牌与进度。ViewModel 不引用 OfficeIMO 类型。转换结果中的警告单独展示，避免把成功生成文件等同于完全无损转换。

## 后续 Web 宿主

已选定方向：**Blazor Server（ASP.NET Core + Interactive Server）**，形态是「薄 UI + 独立上传/下载端点 + 有界后台工作队列」。完整的可行性调研、官方约束（SignalR 消息上限、文件上传默认 500 KB 上限、粘性会话、Native AOT 不支持）、容量估算与验证计划见 [WEB_HOST_RESEARCH.md](WEB_HOST_RESEARCH.md)；UI 库对比与选型见 [WEB_UI_LIBRARIES.md](WEB_UI_LIBRARIES.md)。

建议新增 `AvaPDF.Web`，只引用 Application 与 OfficeIMO 适配项目：

1. 上传端点将 `IBrowserFile.OpenReadStream(maxAllowedSize)` 或 `IFormFile.OpenReadStream()` 包成 `IPdfSource`，直接落盘，不读进内存；
2. 输出用 `JobOutputTarget` 写到 `jobs/{id}/out/`，由下载端点按令牌返回，不把字节穿过电路；
3. UI 组件只选参数与看进度，任务进有界队列由 worker 调 `PdfJobService`，断线不杀任务；
4. 任务、进度、结果拆成 `IJobQueue` / `IJobStore` / `IResultStore` 三个接口，先做进程内实现，以后换成 Redis/共享存储不动应用层。

Web 边界还应增加身份认证、上传配额、临时文件清理、并发限制、病毒扫描和可观测性，这些不属于桌面 MVP。OCR 在服务端需要 linux-x64 组件与 CJK 字体，并发按内存而不是在线人数估算。

## 大型文件与后续优化

当前抽象避免核心层依赖路径，但 OfficeIMO 的部分操作会缓冲文档，图片转 PDF 也会暂存单张图片编码数据。首个版本对单张图片设置 128 MiB 限制。处理超大文档时，应增加统一的输入/输出预算、临时文件策略和后台任务队列，而不是在 UI 中自行绕过引擎限制。
