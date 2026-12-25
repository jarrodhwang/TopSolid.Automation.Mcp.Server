param(
    [string]$Root = "$env:ProgramW6432\TOPSOLID",
    [string]$Output = "$PSScriptRoot\..\..\artifacts\inventory"
)
$ErrorActionPreference = 'Stop'
New-Item -ItemType Directory -Force -Path $Output | Out-Null
$found = 0
foreach ($install in (Get-ChildItem -LiteralPath $Root -Directory -Filter 'TopSolid *' | Sort-Object Name)) {
    if ($install.Name -notmatch '^TopSolid (\d+\.\d+)$') { continue }
    $version = $Matches[1]
    if ([Version]$version -lt [Version]'7.16') { continue }
    $bin = Join-Path $install.FullName 'bin'
    if (!(Test-Path -LiteralPath "$bin\TopSolid.Kernel.Automating.dll")) { continue }
    # A separate .NET Framework process avoids binding other releases to an already loaded SDK.
    & powershell.exe -NoProfile -ExecutionPolicy RemoteSigned -File "$PSScriptRoot\Export-AssemblyCatalog.ps1" -AssemblyDirectory $bin -OutputPath "$Output\assemblies-$version.json"
    if ($LASTEXITCODE) { throw "Could not inventory $version" }
    $found++
}
if (!$found) { throw 'No supported SDK installations found.' }
