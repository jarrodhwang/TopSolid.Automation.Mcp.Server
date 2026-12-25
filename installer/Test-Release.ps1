[CmdletBinding()]
param([string]$Version = '0.6.0')
$ErrorActionPreference='Stop'
$folder = (Resolve-Path "$PSScriptRoot\..\artifacts\release\$Version").Path
$msi=Get-Item -LiteralPath "$folder\TopSolid-Automation-MCP-$Version-x64.msi"
$installer=New-Object -ComObject WindowsInstaller.Installer
$db=$installer.OpenDatabase($msi.FullName,0)
function Read-InstallerRows([string]$Query) {
    $view=$db.OpenView($Query)
    [void]$view.Execute()
    while ($record=$view.Fetch()){ "$($record.StringData(1)) $($record.StringData(2))" }
    [void]$view.Close()
}
Read-InstallerRows 'SELECT `Feature`,`Title` FROM `Feature`'
$controls=Read-InstallerRows 'SELECT `Dialog_`,`Control` FROM `Control`'
$events=Read-InstallerRows 'SELECT `Dialog_`,`Control_` FROM `ControlEvent`'
$missing=@($events | Where-Object {$_ -notin $controls})
if ($missing.Count) {throw "Unresolved MSI dialog controls: $missing"}
$files=Read-InstallerRows 'SELECT `FeatureComponents`.`Feature_`,`File`.`FileName` FROM `FeatureComponents`,`File` WHERE `FeatureComponents`.`Component_`=`File`.`Component_`'
foreach ($feature in 'Server','Studio') {
    $members = @($files | Where-Object { $_.StartsWith("$feature ") })
    foreach ($shared in 'TopSolid.Automation.Mcp.Server.AddIn.exe','LICENSE','README.md','HTTPS-SETUP.md','THIRD-PARTY-NOTICES.md') {
        if (!($members | Where-Object { $_.EndsWith($shared) })) { throw "Missing $shared in $feature" }
    }
    $hasTray = [bool]($members -match 'Mcp\.Tray\.exe$')
    $hasStudio = [bool]($members -match 'AI\.Studio\.exe$')
    if ($hasTray -ne ($feature -eq 'Server') -or $hasStudio -ne ($feature -eq 'Studio')) {throw "Incorrect feature $feature"}
}
if ($files -match '\.Automating.*\.dll$') {throw 'Vendor SDK assembly in MSI'}
$files | Group-Object {($_ -split ' ')[0]} | Select-Object Name,Count
$verified = @()
foreach ($line in Get-Content -LiteralPath "$folder\SHA256SUMS.txt") {
    $expected,$name=$line -split '  ',2
    if ($expected -notmatch '^[a-f0-9]{64}$' -or $name -ne [IO.Path]::GetFileName($name)) { throw "Malformed checksum entry" }
    if ((Get-FileHash -LiteralPath (Join-Path $folder $name)).Hash -ne $expected) {throw "Bad hash $name"}
    $verified += $name
}
if ($verified -notcontains $msi.Name) { throw "Missing installer hash" }
Write-Output "Verified $($verified.Count) release checksums and both MSI features."
