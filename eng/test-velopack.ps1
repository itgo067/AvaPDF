# 安装包冒烟测试：在独立目录静默安装 Velopack Setup，验证内置 OCR/shell、COM 注册、
# 启动与右键快速任务，然后卸载并检查清理结果。需要干净的 Windows 环境（CI 或测试机）。
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$SetupPath
)

$ErrorActionPreference = 'Stop'
$root = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$setup = [System.IO.Path]::GetFullPath($SetupPath)
$installDirectory = Join-Path $env:LOCALAPPDATA 'Programs/AvaPDF-VelopackTest'
$installedExe = Join-Path $installDirectory 'current/AvaPDF.Desktop.exe'
$launcher = Join-Path $installDirectory 'AvaPDF.exe'
$updateExe = Join-Path $installDirectory 'Update.exe'
$uninstallKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\AvaPDF'
$clsidKey = 'HKCU:\Software\Classes\CLSID\{6F4A17D2-6A4B-4F1E-A6B3-0A9A0DFD0001}'
$inprocKey = $clsidKey + '\InprocServer32'
$contextKey = 'HKCU:\Software\Classes\SystemFileAssociations\.pdf\ShellEx\ContextMenuHandlers\AvaPDF'

if (-not (Test-Path $setup -PathType Leaf)) {
    throw "安装包不存在：$setup"
}
# 不要动开发者机器上真正的安装：测试只使用独立目录，并在默认根目录已有安装时直接退出。
$defaultRoot = Join-Path $env:LOCALAPPDATA 'AvaPDF'
if (Test-Path (Join-Path $defaultRoot 'Update.exe') -PathType Leaf) {
    throw "检测到已有 AvaPDF 安装：$defaultRoot。请在干净的 Windows 环境（CI 或测试机）运行安装包验证。"
}
if (Test-Path $inprocKey) {
    $existingShell = (Get-ItemProperty $inprocKey).'(default)'
    if ($existingShell -and $existingShell -notlike "$installDirectory\*") {
        throw "检测到已有 AvaPDF 右键菜单注册：$existingShell。请在干净的 Windows 环境（CI 或测试机）运行安装包验证。"
    }
}
if (Test-Path $uninstallKey) {
    $existingLocation = (Get-ItemProperty $uninstallKey).InstallLocation
    if ($existingLocation) {
        $existingLocation = $existingLocation.TrimEnd('\')
    }
    if ($existingLocation -and $existingLocation -ne $installDirectory.TrimEnd('\')) {
        throw "检测到已有 AvaPDF 安装：$existingLocation。请在干净的 Windows 环境（CI 或测试机）运行安装包验证。"
    }
}

function Remove-TestInstall {
    if (Test-Path $updateExe -PathType Leaf) {
        try {
            $uninstall = Start-Process -FilePath $updateExe -ArgumentList '--uninstall --silent' -Wait -PassThru
            if ($uninstall.ExitCode -ne 0) {
                Write-Warning "卸载器退出码：$($uninstall.ExitCode)"
            }
        }
        catch {
            Write-Warning "卸载失败：$($_.Exception.Message)"
        }
        $deadline = [DateTime]::UtcNow.AddSeconds(120)
        while ((Test-Path $installDirectory) -and [DateTime]::UtcNow -lt $deadline) {
            Start-Sleep -Milliseconds 500
        }
    }
    if (Test-Path $installDirectory) {
        Remove-Item $installDirectory -Recurse -Force -ErrorAction SilentlyContinue
    }
    Remove-Item $uninstallKey -Recurse -ErrorAction SilentlyContinue
    Remove-Item $contextKey -Recurse -ErrorAction SilentlyContinue
    Remove-Item $clsidKey -Recurse -ErrorAction SilentlyContinue
}

function Invoke-Setup {
    $arguments = "--silent --installto `"$installDirectory`""
    $process = Start-Process -FilePath $setup -ArgumentList $arguments -Wait -PassThru
    if ($process.ExitCode -ne 0) {
        throw "Velopack Setup 退出码：$($process.ExitCode)"
    }
}

Remove-TestInstall
try {
    Invoke-Setup

    if (-not (Test-Path $installedExe -PathType Leaf)) {
        throw '安装后未找到 current\AvaPDF.Desktop.exe。'
    }
    if (-not (Test-Path $launcher -PathType Leaf)) {
        throw '安装后未找到 AvaPDF.exe 启动器。'
    }
    if (-not (Test-Path $updateExe -PathType Leaf)) {
        throw '安装后未找到 Update.exe，无法验证 Velopack 布局。'
    }

    $ocrArchive = Get-ChildItem (Join-Path $installDirectory 'current/ocr') -Filter 'AvaPDF-ocr-win-x64-v*.zip' -File -ErrorAction SilentlyContinue |
        Select-Object -First 1
    if ($null -eq $ocrArchive) {
        throw '安装包没有内置 OCR 组件（current\ocr\AvaPDF-ocr-win-x64-v*.zip）。'
    }
    Write-Host '已确认内置 OCR 组件。'

    $shellDll = Join-Path $installDirectory 'current/shell/AvaPDF.Shell.dll'
    if (-not (Test-Path $shellDll -PathType Leaf)) {
        throw '安装包没有内置右键菜单扩展（current\shell\AvaPDF.Shell.dll）。'
    }

    if (-not (Test-Path $uninstallKey)) {
        throw '未找到 Velopack 卸载注册项。'
    }
    $displayVersion = (Get-ItemProperty $uninstallKey).DisplayVersion
    if ([string]::IsNullOrWhiteSpace($displayVersion)) {
        throw '卸载注册项缺少 DisplayVersion。'
    }
    Write-Host "已确认卸载注册项：AvaPDF $displayVersion"

    $handlerClsid = (Get-ItemProperty $contextKey).'(default)'
    if ($handlerClsid -ne '{6F4A17D2-6A4B-4F1E-A6B3-0A9A0DFD0001}') {
        throw 'COM 右键处理器 CLSID 不正确。'
    }
    $appExecutable = (Get-ItemProperty $clsidKey).AppExecutable
    if ($appExecutable -ne $launcher) {
        throw "COM 启动器路径不正确：$appExecutable"
    }
    $registeredShellDll = (Get-ItemProperty $inprocKey).'(default)'
    if (-not [System.IO.File]::Exists($registeredShellDll)) {
        throw "COM Shell Extension DLL 未正确安装：$registeredShellDll"
    }

    & (Join-Path $PSScriptRoot 'test-shell.ps1')
    if ($LASTEXITCODE -ne 0) {
        throw 'COM Shell Extension 实际创建验证失败。'
    }
    & (Join-Path $PSScriptRoot 'build-shell-tests.ps1')
    if ($LASTEXITCODE -ne 0) {
        throw 'Shell 场景测试编译失败。'
    }
    $menuInputs = Join-Path $root 'artifacts/shell-tests/menu-inputs'
    & (Join-Path $root 'artifacts/shell-tests/TestShellMenu.exe') $menuInputs $registeredShellDll
    if ($LASTEXITCODE -ne 0) {
        throw '动态 Shell 菜单场景验证失败。'
    }

    $app = Start-Process -FilePath $installedExe -ArgumentList '--tool', 'optimize' -PassThru
    Start-Sleep -Seconds 8
    $app.Refresh()
    if ($app.HasExited) {
        throw "安装后的程序启动失败，退出码：$($app.ExitCode)"
    }
    Stop-Process -Id $app.Id -Force
    $app.WaitForExit()
    Write-Host '安装、右键注册和安装后启动验证通过。'

    $invokePdf = Join-Path $root 'artifacts/shell-tests/invoke 中文 sample.pdf'
    $invokeText = Join-Path (Split-Path $invokePdf) (([System.IO.Path]::GetFileNameWithoutExtension($invokePdf)) + '-text.txt')
    Copy-Item (Join-Path $root 'tests/Fixtures/StartupSample.pdf') $invokePdf -Force
    Remove-Item $invokeText -Force -ErrorAction SilentlyContinue
    & (Join-Path $root 'artifacts/shell-tests/TestShell.exe') --invoke $invokePdf
    if ($LASTEXITCODE -ne 0) {
        throw '右键 InvokeCommand 调用失败。'
    }
    $deadline = [DateTime]::UtcNow.AddSeconds(30)
    while (-not (Test-Path $invokeText) -and [DateTime]::UtcNow -lt $deadline) {
        Start-Sleep -Milliseconds 200
    }
    if (-not (Test-Path $invokeText)) {
        throw '右键提取文本未生成 TXT 输出。'
    }
    Get-Process -Name 'AvaPDF.Desktop' -ErrorAction SilentlyContinue |
        Where-Object Path -Like "$installDirectory\*" |
        Stop-Process -Force
    Write-Host '右键快速提取文本和中文路径验证通过。'
}
finally {
    Get-Process -Name 'AvaPDF.Desktop' -ErrorAction SilentlyContinue |
        Where-Object Path -Like "$installDirectory\*" |
        Stop-Process -Force -ErrorAction SilentlyContinue
    Remove-TestInstall

    if (Test-Path $installDirectory) {
        Write-Warning '卸载后仍存在安装目录，请检查 Velopack 卸载。'
    }
    if (Test-Path $clsidKey) {
        Write-Warning '卸载后仍存在 COM CLSID 注册。'
    }
    if (Test-Path $contextKey) {
        Write-Warning '卸载后仍存在右键菜单注册。'
    }
}
