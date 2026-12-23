$ErrorActionPreference = "Stop"

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$windowsDirectory = [Environment]::GetFolderPath([Environment+SpecialFolder]::Windows)
$csc = Join-Path $windowsDirectory "Microsoft.NET\Framework64\v4.0.30319\csc.exe"

if (-not (Test-Path $csc)) {
    throw "System C# compiler not found at: $csc"
}

$outExe = Join-Path $root "Win11Center.exe"
$manifest = Join-Path $root "app.manifest"
$icon = Join-Path $root "app.ico"
$sources = Get-ChildItem -Path (Join-Path $root "src") -Filter "*.cs" | ForEach-Object { $_.FullName }

$argsList = @(
    "/nologo",
    "/target:winexe",
    "/platform:x64",
    "/optimize+",
    "/codepage:65001",
    "/utf8output",
    "/win32manifest:$manifest",
    "/out:$outExe",
    "/reference:System.dll",
    "/reference:System.Drawing.dll",
    "/reference:System.Xml.dll",
    "/reference:Microsoft.CSharp.dll",
    "/reference:System.Windows.Forms.dll"
)
if (Test-Path $icon) {
    $argsList += "/win32icon:$icon"
}
$argsList += $sources

Write-Host "Building Win11Center.exe..."
& $csc @argsList
if ($LASTEXITCODE -ne 0) {
    exit $LASTEXITCODE
}

$item = Get-Item $outExe
Write-Host ("Build succeeded: {0} ({1:N1} KB)" -f $item.FullName, ($item.Length / 1KB))
