namespace AvaPDF.Domain;

public static class PdfToolCatalog
{
    private static readonly IReadOnlyList<PdfToolDescriptor> ToolList =
    [
        new(PdfOperationKind.Merge, "合并 PDF", "按列表顺序将多个 PDF 合并为一个文件", "页面工具", "合", Keywords: "合并 拼接 连接 合成 merge"),
        new(PdfOperationKind.Split, "拆分 PDF", "逐页、按页数或按自定义范围拆分", "页面工具", "拆", Keywords: "拆分 分割 切分 拆分书签 split"),
        new(PdfOperationKind.Extract, "提取页面", "将指定页面提取为新的 PDF", "页面工具", "取", Keywords: "提取页面 抽取 选页 extract"),
        new(PdfOperationKind.Delete, "删除页面", "从文档中移除指定页面", "页面工具", "删", Keywords: "删除页面 移除 去掉 delete"),
        new(PdfOperationKind.Rotate, "旋转页面", "将所选页面顺时针旋转 90°、180° 或 270°", "页面工具", "转", Keywords: "旋转 转向 转正 方向 rotate"),
        new(PdfOperationKind.Reorder, "重排页面", "按新的页码顺序重新组织全部页面", "页面工具", "排", Keywords: "重排 排序 顺序 调整 reorder"),
        new(PdfOperationKind.Crop, "裁剪页面", "按四边留白裁剪可见区域，可重置；不删除页面内容", "页面工具", "裁", Keywords: "裁剪 裁边 去白边 白边 修边 crop"),
        new(PdfOperationKind.Optimize, "优化 PDF", "无损压缩结构并清理重复对象", "优化与转换", "优", Keywords: "优化 无损 清理 精简 optimize"),
        new(PdfOperationKind.Compress, "压缩 PDF", "重采样图片以减小体积：图片版重建或原地替换图片", "优化与转换", "压", Keywords: "压缩 体积 瘦身 变小 compress"),
        new(PdfOperationKind.ImagesToPdf, "图片转 PDF", "将 JPG、PNG、BMP、WEBP 等图片按顺序转成 PDF", "优化与转换", "图", PdfInputKind.Images, MaximumInputs: null, Keywords: "图片转 照片 相片 扫描件 image"),
        new(PdfOperationKind.ExtractText, "提取文本", "提取 PDF 中的原生文本并保存为 TXT", "优化与转换", "文", Keywords: "提取文本 取文字 转文字 txt text"),
        new(PdfOperationKind.PdfToImage, "PDF 转图片", "按指定分辨率把每页导出为 PNG 或 JPEG 图片", "导出", "页", Keywords: "转图片 导出图片 截图 png jpg image"),
        new(PdfOperationKind.ExtractImages, "提取内嵌图片", "把文档里内嵌的图片按原格式导出，重复引用只导一次", "导出", "图", Keywords: "提取图片 抠图 素材 导出图片 image"),
        new(PdfOperationKind.WordToPdf, "Word 转 PDF", "将 DOC、DOCX、DOCM 等 Word 文档转换为 PDF", "文档转换", "W", PdfInputKind.Word, Keywords: "word doc docx 文档"),
        new(PdfOperationKind.ExcelToPdf, "Excel 转 PDF", "将 XLS、XLSX、XLSM 等工作簿转换为 PDF", "文档转换", "X", PdfInputKind.Excel, Keywords: "excel xls xlsx 表格 工作簿"),
        new(PdfOperationKind.PowerPointToPdf, "PowerPoint 转 PDF", "将 PPT、PPTX、PPTM 演示文稿转换为 PDF", "文档转换", "P", PdfInputKind.PowerPoint, Keywords: "ppt pptx 幻灯片 演示 演示文稿"),
        new(PdfOperationKind.MarkdownToPdf, "Markdown 转 PDF", "保留标题、表格、代码块、图片与文档主题", "文档转换", "M", PdfInputKind.Markdown, Keywords: "markdown md"),
        new(PdfOperationKind.HtmlToPdf, "HTML 转 PDF", "将静态 HTML 文档转换为可搜索的 PDF", "文档转换", "H", PdfInputKind.Html, Keywords: "html 网页 htm"),
        new(PdfOperationKind.RtfToPdf, "RTF 转 PDF", "将 RTF 富文本文档转换为 PDF", "文档转换", "R", PdfInputKind.Rtf, Keywords: "rtf 富文本"),
        new(PdfOperationKind.TxtToPdf, "TXT 转 PDF", "保留纯文本的换行、空白与制表符并生成 PDF", "文档转换", "T", PdfInputKind.Text, Keywords: "txt 纯文本 记事本"),
        new(PdfOperationKind.Watermark, "添加水印", "添加文字或图片水印，支持页面范围、透明度与旋转", "安全与信息", "印", Keywords: "水印 底纹 版权 watermark"),
        new(PdfOperationKind.Encrypt, "添加密码", "使用 AES-256 为 PDF 添加打开密码与所有者密码", "安全与信息", "密", Keywords: "加密 加密码 设置密码 保护 encrypt"),
        new(PdfOperationKind.UpdateMetadata, "编辑元数据", "修改 PDF 标题、作者、主题和关键词", "安全与信息", "息", Keywords: "元数据 属性 标题 作者 metadata"),
        new(PdfOperationKind.Decrypt, "删除密码", "验证所有者密码后生成无密码 PDF", "安全与信息", "锁", Keywords: "去密码 删密码 解密 解锁 移除密码 decrypt unlock"),
        new(PdfOperationKind.Redact, "涂黑脱敏", "搜索关键词或正则并涂黑，写出前自动复核是否有残留", "安全与信息", "涂", Keywords: "脱敏 涂黑 打码 遮蔽 敏感 redact"),
        new(PdfOperationKind.FillForm, "填写表单", "读取可填写字段并填值，可选扁平化后不再可编辑", "表单与书签", "填", Keywords: "表单 填写 填空 扁平化 form"),
        new(PdfOperationKind.EditBookmarks, "编辑书签", "修改书签标题与页码，或从正文标题重建、一键清空", "表单与书签", "签", Keywords: "书签 大纲 目录 bookmark outline"),
        new(PdfOperationKind.VerifySignatures, "验证签名", "检查数字签名的数学有效性、摘要与证书链，并输出报告", "安全与信息", "验", Keywords: "验签 签名验证 校验签名 证书 verify"),
        new(PdfOperationKind.SignPdf, "数字签名", "用 PKCS#12 证书签名，可选可见签字框与印章图", "安全与信息", "署", Keywords: "签名 盖章 签章 电子签 印章 sign seal")
    ];

    public static IReadOnlyList<PdfToolDescriptor> Tools => ToolList;

    public static PdfToolDescriptor Get(PdfOperationKind kind) =>
        ToolList.Single(tool => tool.Kind == kind);
}
