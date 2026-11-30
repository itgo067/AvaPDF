# 图片压缩方案对比（有损重采样）

> 状态：**已实现**（2026-11-29）。第 1–8 节保留方案评估与实测数据；第 9 节说明最终实现。
>
> 目标：让扫描件类 PDF 的体积真正下降（「优化 PDF」只做无损结构优化，对扫描件几乎无效）。

## 1. 结论先说

| 方案 | 能否压动扫描件 | 保留文字层 | 对任意来源都有效 | 工作量 | 结论 |
| --- | --- | --- | --- | --- | --- |
| A. 逐图原地替换（OfficeIMO 图片编辑器） | 视文件而定 | ✅ | ❌ 大量文件会被拒绝 | 小 | 只作补充 |
| B. 页面栅格化重建（渲染 → 重编码 → 拼新 PDF） | ✅ 必然有效 | ❌ | ✅ | 小 | **主力** |
| C. 自写 image XObject 改写（增量更新） | ✅ | ✅ | ✅ | 大 | 暂不做 |
| D. 引入第三方库（PDFsharp / iText / PDFium） | 视库而定 | — | — | 中 | 不划算 |

推荐：**B 做默认引擎，A 作为"保留文字层"的尽力而为模式**，按文档形态自动分流（见第 5 节）。C 只有在 B 的"丢文字层"不可接受、且 A 的真实覆盖率又太低时才值得投入。

## 2. 实测数据

测试基准：单页 612×792pt，20 行正文，先按 300 DPI 渲染成 JPEG q90 当作"扫描件"，原始 PDF **402 KiB**。
环境：SkiaSharp 3.119.4。

| 设置 | 输出体积 | 占原始 |
| --- | --- | --- |
| 200 DPI，JPEG q85，灰度 | 168 KiB | 42% |
| 150 DPI，JPEG q80，灰度 | 107 KiB | 27% |
| 150 DPI，JPEG q80，彩色 | 112 KiB | 28% |
| 100 DPI，JPEG q70，灰度 | 52 KiB | 13% |
| 72 DPI，JPEG q60，灰度 | 29 KiB | 7% |
| 150 DPI，仍存 PNG（无损） | 135 KiB | 34% |

同一份内容若原始是 **Flate/PNG 存储**（206 KiB），降到 150 DPI 再存 JPEG 反而会变 **522 KiB**：这类图多是高对比二值文字，PNG 远比 JPEG 高效。**所以必须"两者取小"兜底，并按图像类型选择编码器**，不能一律转 JPEG。

## 3. 三个技术路线

### A. 逐图原地替换

`document.Images.Placements()` 找到每处图片摆放，`document.Images.Replace(placement, newBytes, …)` 换掉图片流。文字与矢量内容原样保留。

实测被拒绝的两种情况（异常来自 OfficeIMO）：

| 场景 | 结果 |
| --- | --- |
| 图片带裁剪路径（clip） | `NotSupportedException: Replacing or moving a clipped image placement is not supported…` |
| 图片位于 artifact / tagged / 可选内容中 | `NotSupportedException: Editing an image inside tagged, artifact, or optional marked content is not supported…` |

OfficeIMO 自己生成的 PDF 这两条全中（用画布贴图会被标记为 artifact；用 `CreateFromImages` 生成的图片页也是）。真实扫描件**通常**是图片直接挂在页面内容流里，理论上能过，但我手上没有真实样本，**覆盖率未知**。

结论：能改就改，改不了就跳过并如实报告；不能作为"保证能压缩"的主路径。

### B. 页面栅格化重建

```
Render.Pages(选中页, Dpi = 目标) → SkiaSharp 解码 → 缩放到目标尺寸 → 编码 JPEG/PNG
→ PdfDocument.CreateFromImages(…, FixedPageSize = 原页面尺寸, Margin = 0)
```

优点：对任何来源都有效，代码量小，收益可预测（见表）。
代价：**文字层、矢量、书签、表单、批注、签名全部丢失**，输出是"图片版 PDF"。

因此 B 只应作用于**本来就以图片为主**的文档；对有文字层的文档必须先明确告知。

### C. 自写 image XObject 改写

直接替换 image 对象的内容流并更新 `/Width` `/Height` `/Filter` `/ColorSpace` `/BitsPerComponent`，用增量更新（append-only）避免重写 xref。

优点：绕开 OfficeIMO 的全部限制，能处理 clip / artifact / tagged 的图片，且保留一切结构。
代价：要自己实现 PDF 对象解析、交叉引用增量写、对象流（ObjStm）与加密处理。写错就是文件损坏，测试成本远高于前两条。

### D. 第三方库

- **PDFsharp 6**（MIT）：能改页面，但替换 XObject 仍需底层操作，且 CCITT/JPX 支持有限。
- **iText**：AGPL，商用需付费授权，与 MIT 项目不兼容。
- **PDFium**：读多写少，替换图片不是它的强项。

## 4. 依赖与运行时现状（已核实）

| 事实 | 影响 |
| --- | --- |
| `Avalonia.Skia 12.1.5` 依赖 **SkiaSharp 3.119.4** | 桌面端本来就加载 Skia，**不新增原生依赖** |
| 桌面 NativeAOT 包已包含 Skia 原生库（`eng/publish-desktop.ps1` 同时产出 coreclr 与 aot） | SkiaSharp 3.x 支持 NativeAOT，AOT 风险主要在冒烟工程 |
| `OfficeIMO.Pdf 3.5.3` 只依赖 `OfficeIMO.Core`，无图片编解码 | 没有版本冲突风险 |
| SkiaSharp 许可 MIT，Skia 为 BSD-3 | 需在文档/关于页补第三方声明 |

引入位置两种选择：

- **直接加进 `AvaPDF.Pdf.OfficeIMO`**：改一处 csproj，最省事；代价是这个"核心 PDF 库"从此背一个原生依赖，`AvaPDF.AotSmoke` 也要带原生库。
- **抽独立实现项目 `AvaPDF.Images.Skia`**（推荐）：`Application` 只声明 `IPdfPageRasterizer` / `IImageEncoder` 接口，Skia 实现单独一个项目，由宿主 DI 注入。好处是核心保持纯托管、Web 版可换实现、AOT 冒烟可分档验证；代价是多一个项目和一层接线。

## 5. 推荐落地形态

### 5.1 双引擎，按文档形态分流

进入"压缩"工具后先做一次轻量勘察（读文字块数 + 图片数 + 有效 DPI）：

| 文档形态 | 默认引擎 | 界面提示 |
| --- | --- | --- |
| 文字块 ≈ 0，图片占绝大多数 | **B（图片版重建）** | 默认选中，说明"文字层本来就没有，可放心压缩" |
| 有文字层，图片体积占大头 | **A（原地替换）** | 说明"保留文字，但可能压不动" |
| 纯文字/矢量 | 不做有损压缩 | 建议用现有"优化 PDF" |

用户随时可以手动切换引擎，切换时把代价写在选项下面，而不是藏在帮助里。

### 5.2 参数

- 预设三档：轻度 200 DPI / q85 · 标准 150 DPI / q80 · 强力 100 DPI / q70（默认标准）。
- 高级：目标 DPI、JPEG 质量、是否保留灰度、是否允许把二值图转 JPEG（默认否）。
- 保护：单图最大字节数、总输出预算、超过 N 页时先出前几页预览体积。

### 5.3 必须做的守卫

1. **绝不放大**：目标 DPI ≥ 图片有效 DPI 时直接跳过。
2. **两者取小**：新文件不小于原文件就保留原文件（沿用现有优化工具的做法）。
3. **跳过清单**：`CCITTFaxDecode` / `JBIG2Decode` / `JPXDecode`（Skia 解不了，且二值扫描件本来就小）、`IsImageMask`、`HasTransparencyMask` / `HasUnresolvedTransparencyMask`、`HasExplicitDecode` / `HasDecodeParameters`、CMYK / ICCBased（除非接受色彩转换）。
4. **按对象去重**：同一 image 对象可能被几十页引用，按 `ObjectNumber` 处理一次。
5. **签名失效提醒**：文档含签名时先提示，与后续"改动即失效"的既有提示统一。
6. **页面尺寸必须显式固定**：实测 `CreateFromImages` 会按图片 DPI 元数据定页面大小，PNG/JPEG 默认 96 DPI 会把 612×792pt 的页撑成 1912×2475pt——压缩收益全被吃掉。重建时一律传 `FixedPageSize = 原页面尺寸`、`Margin = 0`。
7. **灰度图保持灰度**：Skia 解码 `Gray8` 后直接 `Resize` 会返回 null，必须先 `Copy(SKColorType.Rgba8888)`；但编码时仍可按原类型输出灰度 JPEG，体积更小（实测 107 vs 112 KiB）。

## 6. 测试计划

- **纯逻辑单测**（放在 `Application`，不碰 Skia）：有效 DPI 计算、跳过规则、去重、去放大、预设映射。
- **集成测（B）**：造一份"300 DPI 图片版 PDF"→ 压缩 → 断言体积下降、页数不变、页面尺寸不变、文本块为 0（明确记录代价）。这条路径完全可自动化。
- **集成测（A）**：需要能被 `Replace` 接受的夹具。当前 OfficeIMO 生成的两类 PDF 都被拒绝，可能需要手工构造最小 PDF，或**用真实样本验证**——这是我建议先做的一步。
- **回归**：确保压缩工具不影响已有「优化 PDF」的行为与测试。

## 7. 里程碑

| 阶段 | 内容 | 预估 |
| --- | --- | --- |
| M1 | 抽象接口 + Skia 实现项目 + 纯逻辑单测（选图、DPI、跳过） | 半天 |
| M2 | B 引擎（栅格化重建）+ 集成测 + 界面参数与预设 | 1 天 |
| M3 | A 引擎（原地替换）+ 真实样本覆盖率验证 + 报告"哪些图被跳过" | 1 天（取决于样本） |
| M4 | 体积对比报告、失败兜底、文档与第三方声明 | 半天 |

## 8. 需要你决定的三件事

1. **是否接受"图片版 PDF（丢文字层）"作为扫描件的默认压缩结果？** 这是 B 方案成立的前提。
2. **A 方案要不要做？** 它只在"有文字层 + 图片很大"的文档上才有意义，且覆盖率需要用你的真实文件验证。
3. **SkiaSharp 放哪？** 直接进 `AvaPDF.Pdf.OfficeIMO`（省事）还是抽 `AvaPDF.Images.Skia`（核心保持纯托管，推荐）。

## 9. 实现结果（2026-11-29）

两个引擎都已落地，按第 5 节的设计：默认「图片版重建」，可切「原地替换图片」。

| 组件 | 位置 |
| --- | --- |
| 图片编码抽象 `IPdfImageEncoder` / `PdfImageEncodeRequest` | `src/AvaPDF.Application/Abstractions/IPdfImageEncoder.cs` |
| 选图与 DPI 判据 `PdfImageCompressionPolicy`（纯逻辑，可单测） | `src/AvaPDF.Application/Common/PdfImageCompressionPolicy.cs` |
| 压缩 Handler（双引擎 + 体积兜底 + 跳过统计） | `src/AvaPDF.Pdf.OfficeIMO/Features/CompressPdfHandler.cs` |
| SkiaSharp 实现 `SkiaPdfImageEncoder` | `src/AvaPDF.Images.Skia/`（独立项目，`AddSkiaPdfImages()`） |
| 桌面参数绑定（方式 / 预设 / DPI / 质量 / 灰度） | `ToolWorkspaceViewModel` + `ToolWorkspaceView.axaml` |

实测（单页 612×792pt、300 DPI JPEG 扫描件，源 560 KiB）：重建到 150 DPI / q80 → **161 KiB（减少 71%）**，页面尺寸与页数保持不变，渲染结果满幅无偏移。

实现中确认的两件事：

1. `PdfDocumentImageEditor.Replace` 只接受**未被结构化标记、未被裁剪**的图片。用带替代文字的图片、`BackgroundImage`、`CreateFromImages`、画布贴图生成的 PDF 全部会被拒绝；只有不带 alt 文字的内容流图片可以替换。
2. 因此重建引擎故意不给图片写替代文字，使输出仍可被「原地替换」引擎二次处理。

后续可选：把 `SkiaPdfImageEncoder` 纳入 `AvaPDF.AotSmoke`，用冒烟工程验证 SkiaSharp 在 NativeAOT 下的裁剪表现（桌面端本身已通过 Avalonia 携带 Skia，AOT 风险主要在冒烟工程）。

## 10. 真实样本覆盖率统计

```bash
AVAPDF_COMPRESSION_SAMPLES=D:/samples \
AVAPDF_COMPRESSION_REPORT=D:/samples/coverage.md \
  dotnet test tests/AvaPDF.Tests --filter RealSampleCoverage
```

- 不设 `AVAPDF_COMPRESSION_SAMPLES` 时该用例直接跳过，CI 不受影响。
- 统计口径：对每张图做一次**空替换**，用实测结果回答"库到底接受哪些摆放"，而不是按裁剪/标记内容去猜（补测发现 `MarkedContentId` 识别不出结构化标记的图片，猜会得出错误结论）。
- 输出：控制台 Markdown 表格 +（可选）报告文件，含每份文件的图片数、策略可压数、实测可替换数、结构性拒绝数、体积变化，以及汇总的覆盖可用率。

统计链路首次用三份合成样本验证过：

| 样本 | 图片 | 可压 | 可替换 | 结构性拒绝 | 体积 |
| --- | ---: | ---: | ---: | ---: | --- |
| 普通内容流图片（扫描页） | 1 | 1 | 1 | 0 | 434 KB → 148 KB |
| 带替代文字的图片 | 1 | 1 | 0 | 1 | 434 KB（保持原样） |
| 纯文字文档 | 0 | 0 | 0 | 0 | 1 KB（保持原样） |

## 11. NativeAOT 验证（2026-11-29）

- `tests/AvaPDF.AotSmoke` 新增压缩用例：渲染文本页 → Skia 重编码 → 重建图片版 PDF → 校验体积下降、页数为 1、页面宽度仍 > 600pt。
- `dotnet publish tests/AvaPDF.AotSmoke -r win-x64 -p:PublishAot=true` 成功，产物包含 `libSkiaSharp.dll`（11.6 MB），AOT 冒烟全部通过（输出含 `compression`）。
- 桌面主程序 AOT 发布同样成功：Skia 原生库单份 11.1 MB，与 Avalonia 共用同一 `libSkiaSharp.dll`，未出现新的 IL 裁剪警告（仅既有的 Avalonia/Ursa 反射警告，已在 `WarningsNotAsErrors` 列表中）。
