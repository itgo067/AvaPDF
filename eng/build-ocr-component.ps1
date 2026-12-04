# 构建可选的 OCR 组件压缩包（原生库 + PP-OCRv5 模型），供 AvaPDF 首次使用 OCR 时安装。
# 产物：artifacts/ocr/AvaPDF-ocr-<运行时>-v<version>.zip
# 版本号写在 src/AvaPDF.Ocr.PaddleSharp/PdfOcrComponent.cs；改了原生库或模型就要一起放大版本。

[CmdletBinding()]
param(
    [ValidateSet('win-x64', 'linux-x64')]
    [string]$Runtime = 'win-x64',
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

$packerOutput = Join-Path $OutputDirectory "packer-$Runtime"
Write-Host "正在发布 OCR 打包工具（$Runtime）…" -ForegroundColor Cyan
dotnet publish $packerProject `
    --nologo `
    -c Release `
    -r $Runtime `
    -p:DebugType=None `
    -p:DebugSymbols=false `
    -o $packerOutput
if ($LASTEXITCODE -ne 0) {
    throw "OCR 打包工具发布失败，退出码：$LASTEXITCODE"
}

try {
    # 打包工具本身不是平台应用，文件名随运行时变化。
    $exe = if ($Runtime -eq 'win-x64') { 'OcrComponentPack.exe' } else { 'OcrComponentPack' }
    $tool = Join-Path $packerOutput $exe
    if (-not (Test-Path $tool -PathType Leaf)) {
        throw "找不到打包工具可执行文件：$tool"
    }

    if ($Runtime -eq 'win-x64') {
        & $tool $OutputDirectory $Runtime
        $exitCode = $LASTEXITCODE
    }
    else {
        # 交叉打包时在 Windows 上用 dotnet 跑托管入口即可，不需要目标平台运行时。
        dotnet "$packerOutput/OcrComponentPack.dll" $OutputDirectory $Runtime
        $exitCode = $LASTEXITCODE
    }

    if ($exitCode -ne 0) {
        throw "OCR 组件打包失败，退出码：$exitCode"
    }

    # 另外留一份解包后的目录：容器/服务器直接挂目录就行，不必再解压缩包。
    $extracted = Join-Path $OutputDirectory $Runtime
    if (Test-Path $extracted) {
        Remove-Item $extracted -Recurse -Force
    }

    New-Item -ItemType Directory -Force $extracted | Out-Null
    Copy-Item (Join-Path $OutputDirectory 'component') (Join-Path $extracted 'v1') -Recurse
    Write-Host "已解包目录：$extracted" -ForegroundColor Green
}
finally {
    if (Test-Path $packerOutput) {
        Remove-Item $packerOutput -Recurse -Force
    }
}
