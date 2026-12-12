[CmdletBinding()]
param(
    [string]$PayloadDirectory = '',
    [string]$OutputDirectory = '',
    [string]$StageDirectory = '',
    [string]$PackageVersion = '',
    [switch]$PreserveReleases,
    # 仅供本地排查：跳过 OCR 组件，产出一个不带离线识别的测试包。发布流程不要使用。
    [switch]$SkipOcr
)

$ErrorActionPreference = 'Stop'
$root = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
if ([string]::IsNullOrWhiteSpace($PayloadDirectory)) {
    $PayloadDirectory = Join-Path $root 'artifacts/publish/win-x64-aot'
}
if ([string]::IsNullOrWhiteSpace($OutputDirectory)) {
    $OutputDirectory = Join-Path $root 'artifacts/velopack'
}
if ([string]::IsNullOrWhiteSpace($StageDirectory)) {
    $StageDirectory = Join-Path $root 'artifacts/velopack-payload'
}
$PayloadDirectory = [System.IO.Path]::GetFullPath($PayloadDirectory)
$OutputDirectory = [System.IO.Path]::GetFullPath($OutputDirectory)
$StageDirectory = [System.IO.Path]::GetFullPath($StageDirectory)
$executable = Join-Path $PayloadDirectory 'AvaPDF.Desktop.exe'
if (-not (Test-Path $executable -PathType Leaf)) {
    throw "Velopack payload executable not found: $executable"
}

$productVersion = [System.Diagnostics.FileVersionInfo]::GetVersionInfo($executable).ProductVersion
$version = $productVersion.Split('+')[0]
if (-not [string]::IsNullOrWhiteSpace($PackageVersion)) {
    $version = $PackageVersion
}
if ([string]::IsNullOrWhiteSpace($version)) {
    throw 'Unable to resolve the AvaPDF package version.'
}

$ocrArchive = $null
if (-not $SkipOcr) {
    $ocrArchive = Get-ChildItem (Join-Path $root 'artifacts/ocr') -Filter 'AvaPDF-ocr-win-x64-v*.zip' -File -ErrorAction SilentlyContinue |
        Sort-Object LastWriteTime -Descending |
        Select-Object -First 1
    if ($null -eq $ocrArchive) {
        throw '找不到 OCR 组件压缩包，请先运行 eng/build-ocr-component.ps1。发布包必须内置 OCR。'
    }
}

# Velopack 只打包一个目录，而安装包需要三部分内容：
#   1. Native AOT 发布目录（exe、Skia 原生库等）
#   2. shell/AvaPDF.Shell.dll（右键菜单，安装钩子会复制到安装根目录）
#   3. ocr/AvaPDF-ocr-win-x64-v1.zip（离线 OCR，应用从 BaseDirectory\ocr 读取）
# 用一个暂存目录拼起来，避免把 shell/ocr 写回发布目录、污染绿色版 zip。
if (Test-Path $StageDirectory) {
    Remove-Item $StageDirectory -Recurse -Force
}
[System.IO.Directory]::CreateDirectory($StageDirectory) | Out-Null
$stageKeptForDiagnostics = $false
try {
    Write-Host "正在准备 Velopack 负载目录：$StageDirectory" -ForegroundColor Cyan
    Get-ChildItem $PayloadDirectory -Recurse -File | ForEach-Object {
        $relative = $_.FullName.Substring($PayloadDirectory.Length).TrimStart([System.IO.Path]::DirectorySeparatorChar)
        $destination = Join-Path $StageDirectory $relative
        $destinationDirectory = Split-Path $destination -Parent
        if (-not (Test-Path $destinationDirectory -PathType Container)) {
            [System.IO.Directory]::CreateDirectory($destinationDirectory) | Out-Null
        }

        try {
            New-Item -ItemType HardLink -Path $destination -Target $_.FullName -ErrorAction Stop | Out-Null
        }
        catch {
            Copy-Item -LiteralPath $_.FullName -Destination $destination
        }
    }

    # 旧的发布目录里可能残留 shell/ocr（早期 Inno 流程会写进去）；先断开这些硬链接，
    # 避免后面的构建或复制改到发布目录里的原始文件。
    foreach ($extra in @('shell', 'ocr')) {
        $extraPath = Join-Path $StageDirectory $extra
        if (Test-Path $extraPath) {
            Remove-Item $extraPath -Recurse -Force
        }
    }

    $shellOutput = Join-Path $StageDirectory 'shell'
    Write-Host '正在编译右键菜单扩展…' -ForegroundColor Cyan
    & (Join-Path $root 'eng/build-shell.ps1') -OutputDirectory $shellOutput
    if ($LASTEXITCODE -ne 0) {
        throw "Shell Extension 构建失败，退出码：$LASTEXITCODE"
    }

    if ($null -ne $ocrArchive) {
        $ocrOutput = Join-Path $StageDirectory 'ocr'
        [System.IO.Directory]::CreateDirectory($ocrOutput) | Out-Null
        Copy-Item -LiteralPath $ocrArchive.FullName -Destination $ocrOutput
        Write-Host "已内置 OCR 组件：$($ocrArchive.Name)" -ForegroundColor Green
    }
    else {
        Write-Warning '已跳过 OCR 组件：这个安装包不能离线识别扫描件，只能用于本地测试。'
    }

    if (-not $PreserveReleases) {
        Remove-Item $OutputDirectory -Recurse -Force -ErrorAction SilentlyContinue
    }
    [System.IO.Directory]::CreateDirectory($OutputDirectory) | Out-Null
    $icon = Join-Path $root 'src/AvaPDF.Desktop/Assets/AppIcon.ico'
    & dnx 'vpk@1.2.161' --yes --skip-updates -- pack `
        --packId 'AvaPDF' `
        --packVersion $version `
        --packDir $StageDirectory `
        --outputDir $OutputDirectory `
        --runtime 'win-x64' `
        --channel 'win' `
        --mainExe 'AvaPDF.Desktop.exe' `
        --packTitle 'AvaPDF' `
        --packAuthors 'AvaPDF' `
        --icon $icon `
        --noPortable `
        --shortcuts 'Desktop,StartMenuRoot'
    if ($LASTEXITCODE -ne 0) {
        throw "vpk pack failed: $LASTEXITCODE"
    }

    $feed = Join-Path $OutputDirectory 'releases.win.json'
    if (-not (Test-Path $feed -PathType Leaf)) {
        throw "Velopack release feed was not created in $OutputDirectory"
    }

    # 装出来的包必须真的带上 shell 和 OCR，否则就又回到了“全量版其实不全”的老问题。
    $package = Get-ChildItem $OutputDirectory -Filter '*-full.nupkg' -File |
        Sort-Object LastWriteTime -Descending |
        Select-Object -First 1
    if ($null -eq $package) {
        throw "Velopack full package was not created in $OutputDirectory"
    }

    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $archive = [System.IO.Compression.ZipFile]::OpenRead($package.FullName)
    try {
        $entries = $archive.Entries | ForEach-Object { $_.FullName }
        if (-not ($entries | Where-Object { $_ -like '*/shell/AvaPDF.Shell.dll' })) {
            throw "安装包缺少右键菜单扩展：$($package.Name)"
        }
        if ($null -ne $ocrArchive -and -not ($entries | Where-Object { $_ -like "*/ocr/$($ocrArchive.Name)" })) {
            throw "安装包缺少 OCR 组件：$($package.Name)"
        }
    }
    finally {
        $archive.Dispose()
    }

    Write-Host "Velopack packages created: $OutputDirectory" -ForegroundColor Green
}
catch {
    $stageKeptForDiagnostics = $true
    throw
}
finally {
    if (-not $stageKeptForDiagnostics -and (Test-Path $StageDirectory)) {
        Remove-Item $StageDirectory -Recurse -Force -ErrorAction SilentlyContinue
    }
}
