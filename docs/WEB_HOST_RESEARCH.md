# Web 宿主调研：Blazor Server

记录日期：2026-12-04。目标：评估用 **Blazor Server（ASP.NET Core + Interactive Server 组件）** 承载 AvaPDF 的 Web 版，给出可行性结论、必须遵守的约束、复用现有代码要改的地方，以及一个可在 1–2 天内跑完的验证方案。

## 结论先行

**可行，但不能把桌面版的写法直接搬过来。** 建议形态是「薄 UI + 独立上传/下载端点 + 有界后台工作队列」：

- Blazor Server 只负责表单、进度和结果列表，**不在电路（circuit）里跑 PDF/OCR 任务**；
- 上传/下载走普通 HTTP 端点（InputFile 只负责把文件落到磁盘），结果文件用 URL 下载；
- 任务交给进程内的有界队列 + N 个 worker，进度写入任务注册表，断线不杀任务；
- OCR 组件部署在服务器目录（不再有下载按钮），需要新增 linux-x64 组件；
- Web 端**不能 Native AOT 发布**（官方支持矩阵里 Blazor Server 与 SignalR 都属于不支持项），这点和桌面版相反。

按这个形态，现有 `AvaPDF.Application`（请求对象、`PdfJobService`、`IPdfSource`/`IPdfOutputTarget`、进度模型）可以原样复用，工作量主要在新 UI、任务编排和部署。

## 一、Blazor Server 的关键约束（已核对官方文档）

| 结论 | 依据与影响 |
| --- | --- |
| SignalR 入站消息默认上限 **32 KB**（`MaximumReceiveMessageSize`） | 只影响 JS 互操作一次性传大 payload。文件上传是**流式分块**，不靠单条消息；但不要图省事把 PDF 读成 byte[] 再传进程内结构 |
| 文件上传必须显式给上限 | `IBrowserFile.OpenReadStream` 默认只允许 **500 KB**；必须传 `maxAllowedSize`，并直接 `CopyToAsync(FileStream)` 落盘，不要先进 MemoryStream |
| `MaximumParallelInvocationsPerClient` 必须保持 **1** | 官方已知问题（dotnet/aspnetcore#53951）：调大会直接破坏文件上传 |
| 断线会丢组件状态，但**任务可以不丢** | 文档明确「重连成功后用户状态常常丢失」。所以任务与结果必须放在电路之外，组件只是视图 |
| 多实例必须粘性会话 | 电路状态只在它首次建立的服务器内存里；否则需要 Azure SignalR Service 或按任务亲和路由 |
| 下载不适合走组件 | 大文件用普通 URL（`NavigationManager.NavigateTo`）触发，文档建议 >250 MB 时避免任何流式转发 |
| **Blazor Server / SignalR 不支持 Native AOT** | 官方 ASP.NET Core Native AOT 支持矩阵明确列为不支持。Web 版本走 JIT（可 `PublishTrimmed=false`），镜像会大一些，但这是服务器的正常代价 |

默认 `CircuitOptions`（断线保留时长、保留数量）在官方参考源码里，随版本变化；实现时按目标 .NET 版本核对，不要照抄博客。

## 二、候选方案对比

| | Blazor Server | Blazor WebAssembly + Minimal API | Razor Pages / MVC + htmx |
| --- | --- | --- | --- |
| PDF 处理位置 | 服务端 | 服务端（API） | 服务端 |
| 每用户服务端状态 | 电路（几十 KB～几 MB，取决于组件树） | 无 | 无 |
| 长任务与进度 | SignalR 天然推送，但要绕开电路阻塞 | 需要 SignalR/SSE/轮询 | 需要 SSE/轮询 |
| 上传大文件 | InputFile 走 SignalR 流，或用端点 | 端点（最自然） | 端点 |
| 扩展性 | 粘性会话 | 最简单（无状态） | 最简单 |
| 前端体积 | 极小（`blazor.server.js`） | 2–5 MB 起 | 极小 |
| 对现有 C# 团队的效率 | 最高（组件化、无 JS） | 高，但跨进程边界要维护 DTO | 中 |

结论：AvaPDF 的界面是「选文件 → 填参数 → 等进度 → 下载」的表单流，且处理必须留在服务端，**Blazor Server 的开发效率优势最大**；它的代价（有状态、粘性会话、断线）都能靠「任务不在电路里」规避。若将来并发规模上去、需要无状态横向扩展，把 UI 换成 WASM / htmx 也不会动应用层与 worker。

## 三、推荐架构

```text
Browser ──HTTP 上传──► /api/uploads        （流式落盘、限额、防 CSRF）
   │                       │
   │   Blazor 电路（UI）    ▼
   └──SignalR──► 组件 ──► JobQueue(Channel, 有界) ──► Worker × N
                            │                           │
                            ├── JobRegistry(进度/状态/结果) ◄─ Progress
                            └── TempStore(jobId/*)
   ┌──HTTP 下载── /api/jobs/{id}/files/{name}（一次性签名令牌）
```

要点：

1. **两个入口都要**：`InputFile` 负责交互体验（拖拽、多选、即时校验），大文件（>20 MB）页面直接提示走 `/api/uploads`（普通 multipart），避开 SignalR 带宽争用，也方便以后给 CLI/第三方客户端用。
2. **任务与电路解耦**：worker 不持有 `ComponentBase`，只写 `JobRegistry`；组件订阅 `IJobNotifier`（进程内事件）并在 `InvokeAsync` 里更新 UI。断线期间任务继续跑，重连后按 `jobId` 重新附着。
3. **进度模型沿用**：`PdfOperationProgress(Percent, Message)` 已够用；`JobState` 增加 `Queued/Running/Succeeded/Failed/Canceled`、`OwnerUserId`、`CreatedAt`、`ExpiresAt`。
4. **取消**：取消只置标志并 `CancellationTokenSource.Cancel()`，由 worker 抛出 `OperationCanceledException` 收尾；不要在组件里 `Dispose` 时取消，否则页面刷走就白跑。
5. **扩展路径**：`IJobQueue`/`IJobStore`/`IResultStore` 三个接口，先做进程内实现；要横向扩展时换成 Redis/数据库 + 共享存储，UI 与 worker 都不用改。

## 四、容量与并发（本项目已有实测数据）

桌面端实测（12 核、PP-OCRv5 mobile）：单页密集 A4 OCR **9–14 秒**，单页峰值工作集 **0.7 GB**，8 页约 **1.3 GB**。Web 端要按「并发 OCR 页数」而不是「在线人数」估算：

| 规格 | 能同时跑的 OCR 页 | 说明 |
| --- | --- | --- |
| 2 vCPU / 4 GB | 1 | 只适合演示与低频使用 |
| 4 vCPU / 8 GB | 2 | 建议作为起步配置，其余任务排队 |
| 8 vCPU / 16 GB | 3–4 | 再往上收益递减，识别是逐行串行的 |

非 OCR 的 PDF 操作（合并、拆分、加密、转换）成本低一个数量级，可以和 OCR 共用 worker，但要给 OCR 单独的信号量，避免一个扫描件占满全部并发。

单文档上限建议（可配置）：PDF ≤ 200 MB、≤ 2000 页；OCR 单次 ≤ 100 页；单用户并发 1 个重任务；排队超时 30 分钟；结果与临时文件 TTL 1 小时，由 `BackgroundService` 定期清理。

## 五、复用现有代码：需要改的地方

| 现状 | Web 端需要 |
| --- | --- |
| `PdfJobService` / 请求对象 / 进度模型 | 直接复用，不改 |
| `IPdfSource` | 新增 `UploadedFileSource`（临时文件 + 清理钩子）；现有 `LocalPdfSource` 也能用 |
| `IPdfOutputTarget` | 新增 `JobOutputTarget`（写入 `jobs/{id}/out/`，文件名沿用现有规则，防穿越） |
| `IPdfOcrEngine` | 复用；但组件要预装在服务器目录，`PdfOcrOptions.DownloadUrl` 置空 |
| `PdfOcrComponent.Runtime` 固定 `win-x64` | 改为按当前 RID 解析，清单校验跟着走 |
| `PdfOcrComponentInstaller.IsSupportedPlatform()` 只认 Windows | Web 端需要 linux-x64；建议改成「目标 RID 有组件即支持」，把平台判断收敛到打包脚本 |
| `PaddleNativeEnvironment.Prepare` 用 `SetDllDirectory`（kernel32） | Linux 分支需要设置 `LD_LIBRARY_PATH`（在首次加载 Paddle 之前），macOS 另说 |
| 组件打包 `eng/build-ocr-component.ps1` | 加 `-Runtime linux-x64`：`Sdcb.PaddleInference.runtime.linux-x64.mkl` + `Sdcb.OpenCvSharp4.mini.runtime.ubuntu.22.04-x64 4.11.0.35`（与托管 `OpenCvSharp4 4.11.0` 对齐） |
| 字体 | 容器装 `fonts-noto-cjk`（桌面版还额外嵌了 DroidSansFallback），否则中文渲染与 PDF 输出会缺字 |
| 桌面壳（托盘、右键菜单、Velopack、AOT 发布） | Web 不需要，别把 Desktop 项目引用进来 |

## 六、部署注意

- **反向代理**：Nginx 需要 WebSocket 升级头、`proxy_buffering off`、`proxy_read_timeout` 覆盖电路空闲期（默认 60s 会掐断），上传与下载分别放行更大的 `client_max_body_size`。
- **Kestrel**：`MaxRequestBodySize` 默认 30 MB，上传端点必须显式调大（或按端点设置）。
- **发布方式**：普通框架依赖或自包含 JIT，**不要开 `PublishAot`**；`PublishTrimmed` 初期也建议关掉，Razor 组件的裁剪风险大于收益。
- **数据目录**：临时文件、OCR 组件、日志分三个目录，容器里挂卷；不要把临时文件写到容器可写层。
- **可观测性**：每任务记录 `jobId`、耗时、页数、OCR 页数、峰值内存；这些正是我们桌面端已经量化过的指标，可以并到同一套报表口径。

## 七、安全清单

- 必须登录（Cookie 或 OIDC），任务、结果、令牌都绑定用户，跨用户访问直接 404；
- 上传端点要求防伪令牌，并校验扩展名与魔数（不要信 `IBrowserFile.Size`，用 `maxAllowedSize` 限制真实读取量）；
- 输出文件名沿用 `OfficePdf.Stem` 的清理规则，下载端点只按 `jobId + 文件名索引`取值，不拼用户路径；
- PDF/OCR 都是攻击面：限制页数、像素（现有 9 MP 预算已有）、解压后尺寸、单任务时长；对加密 PDF、损坏文件按现有异常路径返回，不抛栈给浏览器；
- 日志不记录文件内容与提取出的文本，只记元数据。

## 八、风险与缓解

| 风险 | 缓解 |
| --- | --- |
| 电路内存随在线人数增长 | 组件不持有文件流与 PDF；只保留进度与结果元数据 |
| 用户关页面导致任务白跑 | 任务放队列，`Dispose` 不取消；重连按 jobId 附着 |
| 断线重连丢 UI 状态 | 结果与进度都在注册表；组件 `OnInitialized` 从注册表恢复 |
| 大文件上传把电路拖垮 | >20 MB 走独立上传端点 |
| OCR 内存挤爆服务器 | 独立信号量 + 内存配额，超限排队而不是并发；必要时先把扫描页降 DPI |
| 多实例下电路漂移 | 先单实例；需要扩容时上粘性会话或 Azure SignalR，任务亲和按 jobId 路由 |
| Linux 组件没验证过 | 见下方验证计划第 3 步，先在本机 CI（Ubuntu）跑通再上线 |

## 九、验证计划（建议 1–2 天，先做一个 spike）

1. **骨架**：`src/AvaPDF.Web`（Blazor Web App，Interactive Server）+ `AvaPDF.Application` 引用，跑通「上传一个 60 MB PDF → 调用现有 `MergePdfHandler` → 从端点下载」。
   验收：上传不把文件读进内存（监控 RSS 增量 < 50 MB），下载文件名与内容正确，取消按钮能中断。
2. **队列与断线**：任务入队后立刻关掉页面，重新打开能看到进度并下载结果。
   验收：任务不中断，重连后进度与结果一致。
3. **OCR（关键）**：在 Ubuntu 上打包 linux-x64 组件，100 页扫描件限 5 页做 OCR，并发 2。
   验收：峰值 RSS 与桌面端同量级（单页 ~0.7–1.5 GB），无 P/Invoke 报错，取消能在 2 秒内生效。
4. **代理**：Nginx + HTTPS 下重复第 2、3 步，确认空闲 30 分钟后电路不被掐断、下载不被缓冲。
5. **压力**：10 个并发用户，其中 2 个跑 OCR，观察队列时延与内存；记录到 `docs/BENCHMARKS.md` 的 Web 章节。

## 十、工作量估算（MVP）

| 部分 | 估算 |
| --- | --- |
| 骨架、上传/下载端点、队列 + 注册表 + 清理 | 3–5 天 |
| 首批工具页面（合并、拆分、提取文本、文档转 PDF） | 每个 0.5–1 天 |
| OCR linux-x64 组件与平台分支 | 1–2 天 |
| 部署（Dockerfile、Nginx、限额配置） | 1–2 天 |
| 测试与文档 | 2 天 |

合计约 **2 周**（不含多租户/计费/账号体系）。

## 十一、部署与选型（单独成文）

- 部署到懒猫微服：微服上跑的是 **LPK（lzcapp）容器应用**，不是裸 docker-compose。manifest 字段、镜像设计、`/lzcapp/var` 持久化、WebSocket 头修正、身份头 `X-HC-User-ID`、以及必须实测的上传体积与健康检测见 [WEB_DEPLOY_LAZYCAT.md](WEB_DEPLOY_LAZYCAT.md)。
- UI 组件库选型：版本/许可/活跃度对比与推荐（MudBlazor 首选，Radzen / Fluent UI 备选）见 [WEB_UI_LIBRARIES.md](WEB_UI_LIBRARIES.md)。

## 参考资料

- [Blazor SignalR guidance](https://learn.microsoft.com/en-us/aspnet/core/blazor/fundamentals/signalr)（消息上限、粘性会话、重连后状态丢失、`CircuitOptions`）
- [Blazor file uploads](https://learn.microsoft.com/en-us/aspnet/core/blazor/file-uploads)（`OpenReadStream` 默认 500 KB、直接落盘、`MaximumParallelInvocationsPerClient` 必须为 1）
- [Blazor file downloads](https://learn.microsoft.com/en-us/aspnet/core/blazor/file-downloads)（大文件用 URL 下载）
- [ASP.NET Core support for Native AOT](https://learn.microsoft.com/en-us/aspnet/core/fundamentals/native-aot)（Blazor Server / SignalR 不在支持范围）
- [Kestrel options](https://learn.microsoft.com/en-us/aspnet/core/fundamentals/servers/kestrel/options)（`MaxRequestBodySize`）
- 项目内数据：[BENCHMARKS.md](BENCHMARKS.md) 的 OCR 实测、[ARCHITECTURE.md](ARCHITECTURE.md) 的 Web 宿主设想、[LINUX_PACKAGING.md](LINUX_PACKAGING.md) 的字体与 Linux 注意事项
