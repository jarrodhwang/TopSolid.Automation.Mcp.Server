[CmdletBinding()]
param(
    [string]$WixBin = $env:WIX_BIN,
    [string]$Version = '0.6.0'
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
if (!$WixBin -or !(Test-Path -LiteralPath (Join-Path $WixBin 'candle.exe'))) { throw 'Pass -WixBin with the WiX 3.14 bin folder.' }
$WixBin = (Resolve-Path -LiteralPath $WixBin).Path
if ($Version -notmatch '^\d+\.\d+\.\d+$') {throw 'Expected major.minor.patch.'}
$out = Join-Path $root "artifacts\release\$Version"
$stage = Join-Path $root ("artifacts\installer-" + [guid]::NewGuid().ToString('N'))
$build = Join-Path $stage 'build'
New-Item -ItemType Directory -Force -Path $stage,$out | Out-Null
function Invoke-Checked([string]$File,[string[]]$Options) {
    & $File @Options
    if ($LASTEXITCODE) {throw "$File failed ($LASTEXITCODE)"}
}
foreach($project in @('TopSolid.Automation.AI.Studio','TopSolid.Automation.Mcp.Tray')) {
        Invoke-Checked dotnet @('build',(Join-Path $root $project),'-c','Release','-m:1','--no-restore','-p:PublicRelease=true',
            '-p:UseSharedCompilation=false',"-p:BaseOutputPath=$build\",'-v:q')
}
$desktop=Join-Path $build 'Release\net10.0-windows'
$worker=Join-Path $build 'Release\net48'
$server='TopSolid.Automation.Mcp.Server.AddIn.exe'
$exe=Join-Path $worker $server
if (!(Test-Path -LiteralPath $exe) -or (Get-Item $exe).VersionInfo.FileVersion -ne "$Version.0") {throw 'Check worker version.'}
$items = [ordered]@{ SharedFiles = @(); ServerFiles = @(); StudioFiles = @() }
function Add-Payload([string]$Group,[string]$Directory,[string]$Source,[string]$Title='') {
    $file = Get-Item -LiteralPath $Source
    $name = $file.Name
    if ($name -match '(?i)\.Automating.*\.dll$|^TopSolid\.Kernel|^reference-|\.(pdb|png|ico)$') { throw "Restricted payload: $name" }
    $id = 'F' + [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes("$Directory/$name"))).Substring(0,24)
    $path = [Security.SecurityElement]::Escape($file.FullName)
    $shortcut = ''
    if ($Title) { $shortcut = '<Shortcut Id="S'+$id+'" Directory="ProgramMenuFolder" Name="'+$Title+'" WorkingDirectory="INSTALLFOLDER" Advertise="yes" />' }
    $items[$Group] += '<Component Id="C'+$id+'" Directory="'+$Directory+'" Guid="*" Win64="yes"><File Id="'+$id+'" Source="'+$path+'" KeyPath="yes">'+$shortcut+'</File></Component>'
}
foreach($name in @($server,"$server.config",'Newtonsoft.Json.dll','TopSolid.Automation.Mcp.Contracts.dll')) {
    Add-Payload SharedFiles Worker (Join-Path $worker $name)
}
foreach($name in @('Newtonsoft.Json.dll','TopSolid.Automation.Mcp.Contracts.dll')) {
    Add-Payload SharedFiles INSTALLFOLDER (Join-Path $desktop $name)
}
foreach($name in @('README.md','THIRD-PARTY-NOTICES.md','LICENSE')) {
    Add-Payload SharedFiles INSTALLFOLDER (Join-Path $root $name)
}
foreach ($name in @('docs\RELEASE-0.6.0.md','docs\HTTPS-SETUP.md')) {
    Add-Payload SharedFiles Docs (Join-Path $root $name)
}
foreach($file in Get-ChildItem -LiteralPath $desktop -File) {
    if ($file.Extension -notin '.dll','.exe','.json' -or $file.Name -in 'Newtonsoft.Json.dll','TopSolid.Automation.Mcp.Contracts.dll') {continue}
    $title=''
    if ($file.Name -eq 'TopSolid.Automation.Mcp.Tray.exe') { $title='TopSolid MCP Server Manager' }
    if ($file.Name -eq 'TopSolid.Automation.AI.Studio.exe') { $title='TopSolid AI Studio' }
    if ($file.Name -match '^TopSolid\.Automation\.Mcp\.(Host|Tray)\.') { $feature='ServerFiles' }
    elseif ($file.Name -match '^(TopSolid\.Automation\.AI\.Studio|HelixToolkit|CommunityToolkit|SharpDX|Cyotek|Microsoft\.(CodeAnalysis|Extensions))\.') { $feature='StudioFiles' }
    else { throw "Review unrecognized file: $($file.Name)" }
    Add-Payload $feature INSTALLFOLDER $file.FullName $title
}
foreach ($name in @('TopSolid.Automation.CamPreview.AddIn.dll','Newtonsoft.Json.dll','Install-CamPreviewAddIn.ps1')) {
    Add-Payload StudioFiles Preview (Join-Path "$desktop\CamPreviewAddIn" $name)
}
$groups = foreach ($group in $items.Keys) {
    if (!$items[$group].Count) {throw "No files for $group"}
    '<ComponentGroup Id="'+$group+'">'+($items[$group] -join [Environment]::NewLine)+'</ComponentGroup>'
}
$fragment=Join-Path $stage 'Payload.wxs'
Set-Content -LiteralPath $fragment -Value ('<Wix xmlns="http://schemas.microsoft.com/wix/2006/wi"><Fragment>'+($groups -join [Environment]::NewLine)+'</Fragment></Wix>') -Encoding utf8
Push-Location $stage
try {
    $base="TopSolid-Automation-MCP-$Version-x64"
    $package=Join-Path $out "$base.msi"
    Invoke-Checked "$WixBin\candle.exe" @('-nologo','-arch','x64',"-dVersion=$Version","-dNotice=$PSScriptRoot\Notice.rtf","$PSScriptRoot\Product.wxs",$fragment)
    Invoke-Checked "$WixBin\light.exe" @('-nologo','-ext',"$WixBin\WixUIExtension.dll",'-sval','-out',"$stage\$base.msi",'Product.wixobj','Payload.wixobj')
    Invoke-Checked "$WixBin\dark.exe" @('-nologo','-x',"$stage\extracted","$stage\$base.msi",'-o',"$stage\verified.wxs")
    [xml]$check=Get-Content -LiteralPath "$stage\verified.wxs" -Raw
    if ($check.SelectNodes("//*[local-name()='File']").Count -ne ($items.Values | ForEach-Object { $_ } | Measure-Object).Count) {throw 'MSI file count mismatch'}
    foreach ($xml in ($items.Values | ForEach-Object { $_ })) {
        $entry=([xml]$xml).Component.File
        $actual=Join-Path "$stage\extracted\File" $entry.Id
        if ((Get-FileHash -LiteralPath $actual).Hash -ne (Get-FileHash -LiteralPath $entry.Source).Hash) {throw "Unexpected payload: $actual"}
    }
    Copy-Item -LiteralPath "$stage\$base.msi" -Destination $package
    foreach ($name in @('THIRD-PARTY-NOTICES.md','docs\RELEASE-0.6.0.md','docs\HTTPS-SETUP.md')) { Copy-Item -LiteralPath "$root\$name" -Destination $out }
    Copy-Item -LiteralPath "$root\LICENSE" -Destination $out
    $hashes=Get-ChildItem -LiteralPath $out -File | Where-Object Name -ne 'SHA256SUMS.txt' | Sort-Object Name | ForEach-Object { (Get-FileHash $_.FullName).Hash.ToLowerInvariant()+'  '+$_.Name }
    Set-Content -LiteralPath "$out\SHA256SUMS.txt" -Value $hashes -Encoding ascii
    Write-Output "Verified package $package"
} finally { Pop-Location }
