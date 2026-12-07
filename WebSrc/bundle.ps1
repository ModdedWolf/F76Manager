param(
    [ValidateSet("Debug", "Release")]
    [string]$Configuration = "Debug"
)

$ErrorActionPreference = "Stop"

$webSrc = $PSScriptRoot
$esbuildVersion = "0.25.5"

function Get-EsbuildExe {
    $local = Join-Path $webSrc "node_modules\@esbuild\win32-x64\esbuild.exe"
    if (Test-Path $local) {
        return $local
    }

    $cacheDir = Join-Path $env:LOCALAPPDATA "F76Manager\esbuild\$esbuildVersion"
    $cached = Join-Path $cacheDir "esbuild.exe"
    if (Test-Path $cached) {
        return $cached
    }

    New-Item -ItemType Directory -Path $cacheDir -Force | Out-Null
    # Platform binaries ship on npm, not GitHub release assets.
    $tgzUrl = "https://registry.npmjs.org/@esbuild/win32-x64/-/win32-x64-$esbuildVersion.tgz"
    $tgzPath = Join-Path $cacheDir "win32-x64.tgz"
    $extractDir = Join-Path $cacheDir "extract"
    Write-Host "  Downloading esbuild $esbuildVersion..." -ForegroundColor Gray
    Invoke-WebRequest -Uri $tgzUrl -OutFile $tgzPath -UseBasicParsing
    if (Test-Path $extractDir) { Remove-Item $extractDir -Recurse -Force }
    New-Item -ItemType Directory -Path $extractDir -Force | Out-Null
    tar -xf $tgzPath -C $extractDir
    $extracted = Join-Path $extractDir "package\esbuild.exe"
    if (-not (Test-Path $extracted)) {
        Write-Error "Downloaded @esbuild/win32-x64 but esbuild.exe was not found in the package"
    }
    Copy-Item $extracted -Destination $cached -Force
    Remove-Item $tgzPath, $extractDir -Recurse -Force -ErrorAction SilentlyContinue
    if (-not (Test-Path $cached)) {
        Write-Error "Failed to cache esbuild.exe at $cached"
    }
    return $cached
}

function Invoke-Esbuild {
    param(
        [string]$Entry,
        [string]$OutFile,
        [string]$EsbuildExe
    )

    if (-not (Test-Path $Entry)) {
        Write-Error "Bundle entry not found: $Entry"
    }

    $tempOut = Join-Path ([System.IO.Path]::GetTempPath()) ("f76-bundle-" + [guid]::NewGuid().ToString("N") + ".js")

    $esbuildArgs = @(
        $Entry,
        "--bundle",
        "--outfile=$tempOut",
        "--format=iife",
        "--target=es2020",
        "--platform=browser",
        "--legal-comments=none",
        "--log-level=warning"
    )

    if ($Configuration -eq "Release") {
        $esbuildArgs += "--minify"
    }

    # Call operator keeps spaced paths as single args (Start-Process does not).
    $prevEap = $ErrorActionPreference
    $ErrorActionPreference = "Continue"
    try {
        $output = & $EsbuildExe @esbuildArgs 2>&1
        $exitCode = $LASTEXITCODE
    } finally {
        $ErrorActionPreference = $prevEap
    }
    $combined = @($output | ForEach-Object { "$_" }) -join "`n"
    $combined = $combined.Trim()
    if ($combined -and $exitCode -eq 0) {
        Write-Host $combined
    }

    if ($exitCode -ne 0 -or -not (Test-Path $tempOut)) {
        Remove-Item $tempOut -Force -ErrorAction SilentlyContinue
        $detail = if ($combined) { ": $combined" } else { "" }
        Write-Error "esbuild failed for $(Split-Path $Entry -Leaf)$detail"
    }

    # The output may be briefly locked by antivirus, the editor or a running app.
    $copied = $false
    for ($attempt = 1; $attempt -le 20 -and -not $copied; $attempt++) {
        try {
            [System.IO.File]::Copy($tempOut, $OutFile, $true)
            $copied = $true
        } catch {
            Start-Sleep -Milliseconds 250
        }
    }
    Remove-Item $tempOut -Force -ErrorAction SilentlyContinue
    if (-not $copied) {
        Write-Error "Could not write $OutFile - it is locked by another program. Close F76 Manager (or anything holding the file) and try again."
    }

    $sizeKb = [math]::Round((Get-Item $OutFile).Length / 1KB, 1)
    Write-Host "  -> $(Split-Path $OutFile -Leaf) ($sizeKb KB)" -ForegroundColor Green
}

function Invoke-CssBundle {
    param(
        [string]$Entry,
        [string]$OutFile,
        [string]$EsbuildExe
    )

    if (-not (Test-Path $Entry)) {
        Write-Error "CSS entry not found: $Entry"
    }

    $entryDir = Split-Path $Entry -Parent
    $sb = New-Object System.Text.StringBuilder
    $lines = Get-Content -Path $Entry -Encoding UTF8
    foreach ($line in $lines) {
        if ($line -match '^\s*@import\s+(?:url\()?[''"]([^''"?#]+)(?:[?#][^''"]*)?[''"]\)?\s*;\s*$') {
            $relPath = $Matches[1] -replace '/', '\'
            $partPath = Join-Path $entryDir $relPath
            if (-not (Test-Path $partPath)) {
                Write-Error "Imported CSS file not found: $partPath (from $Entry)"
            }
            [void]$sb.AppendLine("/* === $relPath === */")
            [void]$sb.AppendLine([System.IO.File]::ReadAllText($partPath, [System.Text.Encoding]::UTF8))
        } else {
            [void]$sb.AppendLine($line)
        }
    }

    $tempIn = Join-Path ([System.IO.Path]::GetTempPath()) ("f76-css-in-" + [guid]::NewGuid().ToString("N") + ".css")
    $tempOut = Join-Path ([System.IO.Path]::GetTempPath()) ("f76-css-out-" + [guid]::NewGuid().ToString("N") + ".css")
    [System.IO.File]::WriteAllText($tempIn, $sb.ToString(), (New-Object System.Text.UTF8Encoding($false)))

    $esbuildArgs = @(
        $tempIn,
        "--outfile=$tempOut",
        "--legal-comments=none",
        "--log-level=warning"
    )
    if ($Configuration -eq "Release") {
        $esbuildArgs += "--minify"
    }

    $prevEap = $ErrorActionPreference
    $ErrorActionPreference = "Continue"
    try {
        $output = & $EsbuildExe @esbuildArgs 2>&1
        $exitCode = $LASTEXITCODE
    } finally {
        $ErrorActionPreference = $prevEap
        Remove-Item $tempIn -Force -ErrorAction SilentlyContinue
    }
    $combined = (@($output | ForEach-Object { "$_" }) -join "`n").Trim()
    if ($combined -and $exitCode -eq 0) {
        Write-Host $combined
    }
    if ($exitCode -ne 0 -or -not (Test-Path $tempOut)) {
        Remove-Item $tempOut -Force -ErrorAction SilentlyContinue
        $detail = if ($combined) { ": $combined" } else { "" }
        Write-Error "esbuild CSS bundle failed$detail"
    }

    $copied = $false
    for ($attempt = 1; $attempt -le 20 -and -not $copied; $attempt++) {
        try {
            [System.IO.File]::Copy($tempOut, $OutFile, $true)
            $copied = $true
        } catch {
            Start-Sleep -Milliseconds 250
        }
    }
    Remove-Item $tempOut -Force -ErrorAction SilentlyContinue
    if (-not $copied) {
        Write-Error "Could not write $OutFile - it is locked by another program."
    }

    $sizeKb = [math]::Round((Get-Item $OutFile).Length / 1KB, 1)
    Write-Host "  -> $(Split-Path $OutFile -Leaf) ($sizeKb KB)" -ForegroundColor Green
}

Write-Host "Bundling WebSrc JS & CSS ($Configuration)..." -ForegroundColor Cyan
$esbuildExe = Get-EsbuildExe
Invoke-Esbuild -Entry (Join-Path $webSrc "js\main.js") -OutFile (Join-Path $webSrc "js\app.bundle.js") -EsbuildExe $esbuildExe
Invoke-Esbuild -Entry (Join-Path $webSrc "js\logs-popout.js") -OutFile (Join-Path $webSrc "js\logs-popout.bundle.js") -EsbuildExe $esbuildExe
Invoke-Esbuild -Entry (Join-Path $webSrc "js\bundle-preview-popout.js") -OutFile (Join-Path $webSrc "js\bundle-preview-popout.bundle.js") -EsbuildExe $esbuildExe
Invoke-Esbuild -Entry (Join-Path $webSrc "js\theme-creator.js") -OutFile (Join-Path $webSrc "js\theme-creator.bundle.js") -EsbuildExe $esbuildExe
Invoke-CssBundle -Entry (Join-Path $webSrc "css\style.css") -OutFile (Join-Path $webSrc "css\style.bundle.css") -EsbuildExe $esbuildExe
exit 0
