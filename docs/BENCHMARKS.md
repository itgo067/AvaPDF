# 发布体积与启动耗时

## 本机基线：win-x64 Native AOT

记录日期：2026-11-03。配置：Release、.NET 10.0.403 SDK、Windows 10.0.26300、Avalonia 12.1.5、OfficeIMO.Pdf 3.5.3。

| 指标 | 结果 |
| --- | ---: |
| `AvaPDF.Desktop.exe` | 111.76 MiB |
| 完整发布目录（不含 PDB） | 129.73 MiB |
| ZIP 发布包（不含 PDB） | 47.87 MiB |
| 第一次启动 | 589.6 ms |
| 第二次启动（热启动） | 349.4 ms |
| 第三次启动（热启动） | 382.2 ms |
| 三次平均启动耗时 | 440.4 ms |
| 最小 / 最大启动耗时 | 349.4 / 589.6 ms |

启动耗时的测量口径是：**启动进程到 `MainWindowHandle` 变为非零**。它不代表所有异步内容都已完成，也不等同于严格意义上的操作系统冷启动。第一次运行单独记录，后续运行属于热启动。重复测量会受系统负载和文件缓存影响，结果只适合作为同环境回归基线，不应直接用于不同硬件之间的性能承诺。

## CI 记录

`.github/workflows/desktop-aot.yml` 在 Windows CI 中执行单元测试、23 个 PDF 与文档转换验证场景的 AOT 冒烟测试、桌面发布、三次窗口启动测量和 ZIP 打包。

每次运行都会：

- 将体积和启动耗时写入 GitHub Actions Job Summary。
- 生成 `artifacts/metrics/win-x64-aot.json`，保存每次启动数据、平均值、极值、文件明细和运行环境。
- 生成便于查看的 `artifacts/metrics/win-x64-aot.md`。
- 上传不含 PDB 的 `AvaPDF-win-x64-aot.zip` 和指标文件，保留 14 天。

本机执行以下命令会使用相同测量与打包逻辑：

```powershell
powershell -File eng/publish-desktop.ps1 -RequireAot
```

## 扫描件 OCR（可选组件）

记录日期：2026-12-03。环境：Windows 10.0.26300、12 核、.NET 10.0.15、CoreCLR Release、PaddleOCR 3.3.1（PP-OCRv5 mobile 中英模型）、组件 v1。样本是合成的 A4 扫描页：整页渲染成图片，24 行中英混排，没有文字层（`AVAPDF_OCR_PAGES` 可改页数）。

| 场景 | 耗时 | 工作集峰值 |
| --- | ---: | ---: |
| 单页 200 DPI，识别不做批处理（每行一次） | 39.7 s | — |
| 单页 200 DPI，识别 batch 8 | 9.5 s | 726 MB |
| 单页 150 DPI，识别 batch 8 | 9.3 s | 690 MB |
| 单页 120 DPI，识别 batch 8 | 9.4 s | 687 MB |
| 单页 300 DPI，识别 batch 8 | 14.4 s | — |
| 8 页 200 DPI，整份「提取文本」 | 109 s（含首次模型加载约 5 s，每页 13.7 s） | 1343 MB |

结论：

- 瓶颈在**逐行识别**，不在渲染或检测：检测只占约 1.5 s，把 DPI 从 200 降到 120 几乎不省时间，而把识别改成 batch 8 快了约 4 倍。因此引擎固定用 batch 8，DPI 保持 200（照顾小字号印刷体）。
- 内存随页数增长有限（单页 0.7 GB → 8 页 1.3 GB），没有逐页泄漏；但原生侧会保留峰值，所以渲染按页进行，并且给单页设了约 9 MP（A3@200 DPI）的像素预算，更大的页面自动降 DPI 而不是整页硬渲染。
- 300 DPI 比 200 DPI 慢 50%，识别结果没有可观测提升。

复现方式（组件包由 `eng/build-ocr-component.ps1` 产出）：

```powershell
$env:AVAPDF_OCR_COMPONENT = "$PWD\artifacts\ocr\AvaPDF-ocr-win-x64-v1.zip"
dotnet test tests/AvaPDF.Tests/AvaPDF.Tests.csproj -c Release --filter "FullyQualifiedName~OcrThroughputTests" --logger "console;verbosity=detailed"
```
