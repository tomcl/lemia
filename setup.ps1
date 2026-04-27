# decaslides prerequisite check
# Run this before your first build:
#
#   .\setup.ps1
#
# Each requirement is checked and a pass/fail is printed.
# Fix any failing items, then run this script again before building.

$pass = $true

function Write-Check($label, $ok, $hint) {
    if ($ok) {
        Write-Host ("  [ OK ]  " + $label) -ForegroundColor Green
    } else {
        Write-Host ("  [FAIL]  " + $label) -ForegroundColor Red
        Write-Host ("          --> " + $hint) -ForegroundColor Yellow
        $script:pass = $false
    }
}

Write-Host ""
Write-Host "  decaslides setup check" -ForegroundColor Cyan
Write-Host "  ----------------------" -ForegroundColor Cyan
Write-Host ""

# .NET 10 SDK (8/9 also accepted because of LangVersion roll-forward).
$dotnetOk = $false
try {
    $sdks = & dotnet --list-sdks 2>$null
    $dotnetOk = ($sdks | Where-Object { $_ -match "^[89]\." -or $_ -match "^1[0-9]\." }).Count -gt 0
} catch {}
Write-Check ".NET 10 SDK" $dotnetOk `
    "Download: https://dotnet.microsoft.com/download/dotnet/10.0"

# Pandoc (must be at the path the build expects)
$pandocPath = "$env:LOCALAPPDATA\Pandoc\pandoc.exe"
Write-Check "Pandoc  [$pandocPath]" (Test-Path $pandocPath) `
    "Download: https://pandoc.org/installing.html  (use the Windows .msi installer — it puts pandoc.exe at the expected path)"

# Node.js / npm (prerequisite for Mermaid CLI)
$npmOk = $false
try {
    $npmVersion = & npm --version 2>$null
    $npmOk = ($LASTEXITCODE -eq 0)
} catch {}
Write-Check "Node.js / npm" $npmOk `
    "Download: https://nodejs.org  (choose the LTS version)"

# Mermaid CLI (must be at the path the build expects)
$mmdcPath = "$env:APPDATA\npm\mmdc.cmd"
$mmdcOk = Test-Path $mmdcPath
if (-not $mmdcOk -and -not $npmOk) {
    Write-Check "Mermaid CLI  [$mmdcPath]" $false `
        "Install Node.js first, then run:  npm install -g @mermaid-js/mermaid-cli"
} else {
    Write-Check "Mermaid CLI  [$mmdcPath]" $mmdcOk `
        "Run:  npm install -g @mermaid-js/mermaid-cli"
}

# Microsoft PowerPoint (checked via COM registry — does not open PowerPoint)
$pptOk = $false
try {
    $pptType = [Type]::GetTypeFromProgID("PowerPoint.Application")
    $pptOk = ($null -ne $pptType)
} catch {}
Write-Check "Microsoft PowerPoint" $pptOk `
    "Install Microsoft 365 or a standalone copy of Microsoft PowerPoint"

# Slide template
$templatePath = Join-Path $PSScriptRoot "template\reference.pptx"
Write-Check "Slide template  [template/reference.pptx]" (Test-Path $templatePath) `
    "The file template/reference.pptx must be present in the repository"

Write-Host ""

if ($pass) {
    Write-Host "  All checks passed. Build the sample decks with:" -ForegroundColor Green
    Write-Host ""
    Write-Host "      dotnet run" -ForegroundColor White
    Write-Host ""
    Write-Host "  Generated slides appear under  out/" -ForegroundColor Gray
} else {
    Write-Host "  One or more checks failed." -ForegroundColor Red
    Write-Host "  Fix the items marked [FAIL] above, then run this script again." -ForegroundColor Yellow
    Write-Host "  Once all checks pass, run:  dotnet run" -ForegroundColor Gray
}

Write-Host ""
