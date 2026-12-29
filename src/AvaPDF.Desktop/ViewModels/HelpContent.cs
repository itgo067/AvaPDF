using AvaPDF.Domain;

namespace AvaPDF.Desktop.ViewModels;

/// <summary>One row of the help page: what a tool does and the one thing people get wrong.</summary>
public sealed record HelpToolItem(
    string Glyph,
    string Name,
    string Description,
    string Tip,
    string Keywords,
    Avalonia.Media.IBrush Accent,
    Avalonia.Media.IBrush Soft);

public sealed record HelpGroup(string Category, IReadOnlyList<HelpToolItem> Tools);

/// <summary>A short note shown above the tool list, for the caveats that span several tools.</summary>
public sealed record HelpNote(string Title, string Body);

/// <summary>
/// Static help copy. Kept next to the view models so it can be tested against the catalogue:
/// every tool must have a tip, otherwise the help page silently grows a blank row.
/// </summary>
public static class HelpContent
{
    private static readonly IReadOnlyDictionary<PdfOperationKind, string> Tips = new Dictionary<PdfOperationKind, string>
    {
        [PdfOperationKind.Merge] = "添加多个文件后用 ↑↓ 调整顺序；同名输出会自动加序号，不会覆盖原文件。",
        [PdfOperationKind.Split] = "按书签拆分时，第一个书签之前的页会单独成为「前置页」；同一页上的多个书签合并成一份。",
        [PdfOperationKind.Extract] = "支持 1-3,5 这样的写法，逗号分隔、短横线表示连续页。",
        [PdfOperationKind.Delete] = "不允许删除全部页面，至少会保留一页。",
        [PdfOperationKind.Rotate] = "自动检测方向只依据文字层；扫描件会被判为「疑似侧躺」，需要在预览列表里手动选左右。",
        [PdfOperationKind.Reorder] = "顺序必须包含每一页且不重复，例如 4 页文档输入 3,1-2,4。",
        [PdfOperationKind.Crop] = "裁剪只改变可见区域，页面内容仍在文件里，可用「恢复完整页面」找回；要真正删除内容请用涂黑脱敏。",
        [PdfOperationKind.Optimize] = "无损优化，只清理重复流与结构；扫描件通常压不动，请改用「压缩 PDF」。",
        [PdfOperationKind.Compress] = "图片版重建压得最狠但会丢文字层；原地替换保留文字，但裁剪或结构化内容里的图片会被跳过。结果没变小会退回原文件。",
        [PdfOperationKind.ImagesToPdf] = "按列表顺序每张图生成一页，支持 JPG、PNG、BMP、WEBP、SVG。",
        [PdfOperationKind.ExtractText] = "先提取文字层；没有文字层的页才会走 OCR。微软商店版和 Windows 安装包已自带组件；便携版需要联网下载或用「从文件安装」导入（只识别中英文字符）。",
        [PdfOperationKind.PdfToImage] = "屏幕阅读 150 DPI 就够，印刷选 300 DPI；JPEG 体积小、PNG 无损。",
        [PdfOperationKind.ExtractImages] = "按原格式导出，同一张图被多页引用只导一次；传真、JBIG2 这类无法落盘的格式会跳过并计数。",
        [PdfOperationKind.WordToPdf] = "使用原生文档结构转换，复杂排版可能与 Word 里略有差异，请留意转换警告。",
        [PdfOperationKind.ExcelToPdf] = "每个工作表按打印区域输出页面；超宽表格建议先在 Excel 里设置好缩放。",
        [PdfOperationKind.PowerPointToPdf] = "每张幻灯片一页，字体缺失时会用系统字体替代。",
        [PdfOperationKind.MarkdownToPdf] = "保留标题、表格、代码块与同目录下的相对图片。",
        [PdfOperationKind.HtmlToPdf] = "适合静态 HTML；外部脚本与远程资源不会执行，相对资源需与 HTML 放在一起。",
        [PdfOperationKind.RtfToPdf] = "保留基本字符格式；复杂域代码与嵌入对象可能丢失。",
        [PdfOperationKind.TxtToPdf] = "保留换行、空白与制表符，自动配置多语言字体回退。",
        [PdfOperationKind.Watermark] = "文字水印支持居中倾斜、居中水平、整页平铺与五种颜色，可放在正文上方或下方；中文依赖系统字体。",
        [PdfOperationKind.Encrypt] = "AES-256，打开密码必填；密码只在本次任务中使用，不会写入配置或日志。",
        [PdfOperationKind.UpdateMetadata] = "留空的字段保持原值，只改你填写的部分。",
        [PdfOperationKind.Decrypt] = "需要知道所有者密码；本工具不做密码破解，也不支持非标准加密。",
        [PdfOperationKind.Redact] = "命中所在的整行都会被涂掉（避免残留半个字）；写出前会自动复核，未通过会在结果里提示。",
        [PdfOperationKind.FillForm] = "先点「读取表单字段」再填；勾选字段填 是/否 即可；签名域不能在这里填；扁平化后表单将不可编辑。",
        [PdfOperationKind.EditBookmarks] = "第一条必须是第 1 级；级别跳级时会挂到最近的上级下面；支持按正文标题重建或一键清空。",
        [PdfOperationKind.VerifySignatures] = "只验证签名值、摘要与证书链；不联网检查吊销状态，也不验可信时间戳。自签名证书会显示「证书链不受信任」，这是正常的。",
        [PdfOperationKind.SignPdf] = "需要带私钥的 .pfx/.p12；可选可见签字框与印章图；签名后任何修改都会让签名失效。"
    };

    public static IReadOnlyList<HelpNote> Notes { get; } =
    [
        new("全部在本机完成", "文件只在这台电脑上处理，不会上传；输出目录可自选，同名文件自动加序号，不覆盖原文件。"),
        new("只开一个窗口", "应用常驻托盘，同一次安装只运行一个进程。再次启动（双击 PDF、快捷方式或右键菜单的快速任务）不会新开窗口，而是交给已经开着的窗口，并把窗口提到前台。"),
        new("数字签名 ≠ 图片贴章", "水印与印章图只是外观；真正的数字签名要用「数字签名」工具，且签名之后再改文件会让验证失效。"),
        new("涂黑脱敏要先确认", "命中所在的整行会被涂掉；工具会在写出前自动复核，若提示未通过请人工检查产物后再外发。"),
        new("压缩与裁剪的边界", "压缩是有损的（图片版重建会丢文字层）；裁剪只改变可见区域，不删除页面内容。"),
        new("OCR 是可选组件", "扫描件识别需要 PaddleOCR 运行时与模型（约 120 MB）：微软商店版和 Windows 安装包已带上，便携版首次使用时下载，或用「从文件安装」导入压缩包；识别全部在本机完成。")
    ];

    public static IReadOnlyList<HelpGroup> Groups { get; } = PdfToolSearch
        .Group(PdfToolCatalog.Tools)
        .Select(group => new HelpGroup(
            group.Category,
            group.Tools.Select(tool => new HelpToolItem(
                tool.Glyph,
                tool.Name,
                tool.Description,
                Tips.TryGetValue(tool.Kind, out var tip) ? tip : string.Empty,
                tool.Keywords ?? string.Empty,
                ToolCategoryPalette.Accent(group.Category),
                ToolCategoryPalette.Soft(group.Category))).ToArray()))
        .ToArray();

    public static string TipFor(PdfOperationKind kind) => Tips.TryGetValue(kind, out var tip) ? tip : string.Empty;
}
