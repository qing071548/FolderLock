$ErrorActionPreference = 'Stop'

$root = $PSScriptRoot
$outDir = Join-Path $root 'gongj\FolderLock'
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $csc)) {
    $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
}
if (-not (Test-Path -LiteralPath $csc)) {
    throw 'Cannot find csc.exe from .NET Framework 4.x.'
}

New-Item -ItemType Directory -Path $outDir -Force | Out-Null
$sources = @(Get-ChildItem -LiteralPath (Join-Path $root 'src\FolderLock') -Recurse -Filter '*.cs' |
    ForEach-Object { $_.FullName })
$manifest = Join-Path $root 'src\FolderLock\app.manifest'
$outExe = Join-Path $outDir 'FolderLock.exe'
$icon = Join-Path $root 'src\FolderLock\Resources\FolderLock.ico'
$brandMark = Join-Path $root 'src\FolderLock\Resources\BrandMark.png'

& $csc /nologo /target:winexe /platform:anycpu /codepage:65001 /optimize+ `
    "/win32manifest:$manifest" `
    "/win32icon:$icon" `
    "/resource:$icon,FolderLock.Resources.FolderLock.ico" `
    "/resource:$brandMark,FolderLock.Resources.BrandMark.png" `
    "/out:$outExe" `
    /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll `
    /r:System.IO.Compression.dll /r:System.ServiceProcess.dll /r:System.Xml.dll /r:Microsoft.CSharp.dll `
    @sources
if ($LASTEXITCODE -ne 0) { throw "Build failed with exit code $LASTEXITCODE" }

Copy-Item -LiteralPath (Join-Path $root 'src\FolderLock\app.config') -Destination (Join-Path $outDir 'FolderLock.exe.config') -Force
Copy-Item -LiteralPath (Join-Path $root 'README.md') -Destination (Join-Path $outDir 'README.md') -Force
$deployDir = Join-Path $root 'deploy'
if (Test-Path -LiteralPath $deployDir) {
    Copy-Item -Path (Join-Path $deployDir '*') -Destination $outDir -Force
}
Write-Host "Built: $outDir\FolderLock.exe"
