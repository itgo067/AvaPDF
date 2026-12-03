# 构建可选的 OCR 组件压缩包（原生库 + PP-OCRv5 模型），供 AvaPDF 首次使用 OCR 时下载。
# 产物：artifacts/ocr/AvaPDF-ocr-win-x64-v<version>.zip
# 版本号写在 src/AvaPDF.Ocr.PaddleSharp/PdfOcrComponent.cs；改了原生库或模型就要一起放大版本。

[CmdletBinding()]
param(
    [string]$OutputDirectory
)

$ErrorActionPreference = 'Stop'
$root = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
if ([string]::IsNullOrWhiteSpace($OutputDirectory)) {
    $OutputDirectory = Join-Path $root 'artifacts/ocr'
}

$packerProject = Join-Path $root 'eng/ocr-component/OcrComponentPack.csproj'
if (-not (Test-Path $packerProject -PathType Leaf)) {
    throw "找不到打包工具：$packerProject"
}

$packerOutput = Join-Path $OutputDirectory 'packer'
Write-Host '正在发布 OCR 打包工具…' -ForegroundColor Cyan
dotnet publish $packerProject `
    --nologo `
    -c Release `
    -r win-x64 `
    -p:DebugType=None `
    -p:DebugSymbols=false `
    -o $packerOutput
if ($LASTEXITCODE -ne 0) {
    throw "OCR 打包工具发布失败，退出码：$LASTEXITCODE"
}

try {
    $exe = Join-Path $packerOutput 'OcrComponentPack.exe'
    if (-not (Test-Path $exe -PathType Leaf)) {
        throw "找不到打包工具可执行文件：$exe"
    }

    & $exe $OutputDirectory
    if ($LASTEXITCODE -ne 0) {
        throw "OCR 组件打包失败，退出码：$LASTEXITCODE"
    }
}
finally {
    if (Test-Path $packerOutput) {
        Remove-Item $packerOutput -Recurse -Force
    }
}
