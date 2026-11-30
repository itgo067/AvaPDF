[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$ExecutablePath,

    [ValidateRange(10, 120)]
    [int]$TimeoutSeconds = 20,

    [switch]$SkipEndToEnd,

    [switch]$SkipSelfTest
)

$ErrorActionPreference = 'Stop'
$root = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$executable = [System.IO.Path]::GetFullPath($ExecutablePath)
if (-not (Test-Path $executable -PathType Leaf)) {
    throw "Desktop executable not found: $executable"
}

$executableDirectory = [System.IO.Path]::GetDirectoryName($executable)
$fixture = Join-Path $root 'tests/Fixtures/StartupSample.pdf'
if (-not (Test-Path $fixture -PathType Leaf)) {
    throw "Missing PDF fixture: $fixture"
}

# Every tool entry point that the sidebar and the CLI expose. Keeping the list explicit
# so a new tool must be added here on purpose instead of silently going untested.
$kinds = @(
    'Merge', 'Split', 'Extract', 'Delete', 'Rotate', 'Reorder', 'Optimize',
    'ImagesToPdf', 'ExtractText', 'WordToPdf', 'ExcelToPdf', 'PowerPointToPdf',
    'MarkdownToPdf', 'HtmlToPdf', 'RtfToPdf', 'TxtToPdf', 'Watermark', 'Encrypt',
    'UpdateMetadata', 'Decrypt', 'Compress', 'PdfToImage', 'ExtractImages', 'Crop',
    'Redact', 'FillForm', 'EditBookmarks', 'VerifySignatures', 'SignPdf'
)

$work = Join-Path ([System.IO.Path]::GetTempPath()) ('avapdf-desktop-cli-' + [Guid]::NewGuid().ToString('N'))
[System.IO.Directory]::CreateDirectory($work) | Out-Null
$failures = [System.Collections.Generic.List[string]]::new()

function Start-Desktop([string[]]$desktopArguments) {
    $parameters = @{
        FilePath = $executable
        WorkingDirectory = $executableDirectory
        PassThru = $true
    }
    if ($desktopArguments.Count -gt 0) {
        $parameters.ArgumentList = $desktopArguments
    }

    $process = Start-Process @parameters
    if ($null -eq $process) {
        throw "Could not start the desktop executable: $executable"
    }

    return $process
}

function Wait-ForWindow($process) {
    $stopwatch = [System.Diagnostics.Stopwatch]::StartNew()
    while ($stopwatch.Elapsed.TotalSeconds -lt $TimeoutSeconds) {
        $process.Refresh()
        if ($process.HasExited) {
            return $false
        }

        if ($process.MainWindowHandle -ne [System.IntPtr]::Zero) {
            return $true
        }

        Start-Sleep -Milliseconds 50
    }

    return $false
}

function Stop-Desktop($process) {
    if ($null -eq $process) {
        return
    }

    $process.Refresh()
    if (-not $process.HasExited) {
        Stop-Process -Id $process.Id -Force
        $process.WaitForExit()
    }

    $process.Dispose()
}

function Wait-ForFile([string]$directory, [string]$pattern, [int]$seconds) {
    $deadline = [DateTime]::UtcNow.AddSeconds($seconds)
    while ([DateTime]::UtcNow -lt $deadline) {
        $match = Get-ChildItem $directory -Filter $pattern -File -ErrorAction SilentlyContinue |
            Where-Object { $_.Length -gt 0 } |
            Select-Object -First 1
        if ($null -ne $match) {
            return $match
        }

        Start-Sleep -Milliseconds 200
    }

    return $null
}

try {
    Write-Host "Desktop CLI check: $executable" -ForegroundColor Cyan

    # 1) Every tool entry point must open a window. The shipped 0.3.0/0.3.1 AOT builds read
    #    the preferences file through reflection here and died with 0xC0000409.
    Write-Host "-- tool entry points ($($kinds.Count)) --"
    $toolFailures = 0
    foreach ($kind in $kinds) {
        $process = Start-Desktop @('--tool', $kind)
        $opened = Wait-ForWindow $process
        $exitCode = $null
        $process.Refresh()
        if ($process.HasExited) {
            $exitCode = $process.ExitCode
        }

        Stop-Desktop $process
        if ($opened) {
            Write-Host ("   {0,-18} OK" -f $kind)
        }
        else {
            $toolFailures++
            $detail = if ($null -ne $exitCode) { "exit code $exitCode" } else { 'no window within timeout' }
            Write-Host ("   {0,-18} FAIL ({1})" -f $kind, $detail) -ForegroundColor Red
            $failures.Add("--tool $kind ($detail)")
        }

        Start-Sleep -Milliseconds 150
    }

    if (-not $SkipEndToEnd) {
        # 2) Extract text through the quick-action path the shell context menu uses.
        Write-Host '-- end to end: extract text --'
        $extractDirectory = Join-Path $work 'extract'
        [System.IO.Directory]::CreateDirectory($extractDirectory) | Out-Null
        $extractInput = Join-Path $extractDirectory 'sample.pdf'
        Copy-Item $fixture $extractInput -Force
        $expectedText = Join-Path $extractDirectory 'sample-text.txt'
        Remove-Item $expectedText -Force -ErrorAction SilentlyContinue

        $process = Start-Desktop @('--auto', '--tool', 'extract-text', '--file', $extractInput)
        [void](Wait-ForWindow $process)
        $text = Wait-ForFile $extractDirectory 'sample-text.txt' $TimeoutSeconds
        Stop-Desktop $process
        if ($null -eq $text) {
            Write-Host '   extract text FAIL (no txt output)' -ForegroundColor Red
            $failures.Add('extract-text produced no output')
        }
        else {
            Write-Host ("   extract text OK ({0} bytes)" -f $text.Length)
        }

        # 3) Convert a document to PDF, which exercises the OfficeIMO writer in the AOT build.
        Write-Host '-- end to end: txt to pdf --'
        $convertDirectory = Join-Path $work 'convert'
        [System.IO.Directory]::CreateDirectory($convertDirectory) | Out-Null
        $convertInput = Join-Path $convertDirectory 'sample.txt'
        Set-Content -Path $convertInput -Value @('AvaPDF desktop CLI check.', 'Second line.') -Encoding UTF8

        $process = Start-Desktop @('--auto', '--file', $convertInput)
        [void](Wait-ForWindow $process)
        $pdf = Wait-ForFile $convertDirectory '*.pdf' $TimeoutSeconds
        Stop-Desktop $process
        if ($null -eq $pdf) {
            Write-Host '   txt to pdf FAIL (no pdf output)' -ForegroundColor Red
            $failures.Add('txt-to-pdf produced no output')
        }
        else {
            Write-Host ("   txt to pdf OK ({0} bytes)" -f $pdf.Length)
        }
    }

    if (-not $SkipSelfTest) {
        # 4) Built-in self test: runs compress/crop/redact/watermark/bookmarks/encrypt/sign/verify
        #    in-process through the same DI handlers the UI uses. This is the only place the
        #    Skia encoder and the certificate provider get exercised inside the shipped binary.
        Write-Host '-- built-in self test --'
        $selfTestDirectory = Join-Path $work 'self-test'
        $selfTestProcess = Start-Desktop @("--self-test=$selfTestDirectory")
        $selfTestDeadline = [DateTime]::UtcNow.AddSeconds($TimeoutSeconds * 3)
        while ([DateTime]::UtcNow -lt $selfTestDeadline) {
            $selfTestProcess.Refresh()
            if ($selfTestProcess.HasExited) {
                break
            }

            Start-Sleep -Milliseconds 200
        }

        $selfTestProcess.Refresh()
        $selfTestExitCode = $null
        if ($selfTestProcess.HasExited) {
            $selfTestExitCode = $selfTestProcess.ExitCode
        }

        Stop-Desktop $selfTestProcess
        $selfTestReport = Join-Path $selfTestDirectory 'self-test-report.txt'
        if ($null -eq $selfTestExitCode) {
            Write-Host '   self test FAIL (did not finish)' -ForegroundColor Red
            $failures.Add('self-test did not finish')
        }
        elseif ($selfTestExitCode -ne 0) {
            Write-Host "   self test FAIL (exit code $selfTestExitCode)" -ForegroundColor Red
            if (Test-Path $selfTestReport) {
                Get-Content $selfTestReport | Where-Object { $_ -like '*[FAIL]*' } | ForEach-Object {
                    Write-Host "     $_" -ForegroundColor Red
                }
            }

            $failures.Add("self-test failed with exit code $selfTestExitCode")
        }
        elseif (-not (Test-Path $selfTestReport)) {
            Write-Host '   self test FAIL (no report written)' -ForegroundColor Red
            $failures.Add('self-test wrote no report')
        }
        else {
            $summary = Get-Content $selfTestReport | Where-Object { $_ -like '*Result: PASS*' } | Select-Object -First 1
            Write-Host ("   self test OK ({0})" -f $summary)
        }
    }

    if ($failures.Count -gt 0) {
        Write-Host ''
        Write-Host "Desktop CLI check failed: $($failures.Count) problem(s)" -ForegroundColor Red
        $failures | ForEach-Object { Write-Host " - $_" -ForegroundColor Red }
        exit 1
    }

    Write-Host ''
    Write-Host 'Desktop CLI check passed.' -ForegroundColor Green
}
finally {
    Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue
}
