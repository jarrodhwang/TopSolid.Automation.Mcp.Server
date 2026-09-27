param([string]$IconRoot = 'C:\Users\jarrod\Downloads\TopSolid Download\TopSolid.Icons.v7.19\Icons')
$ErrorActionPreference = 'Stop'
$destination = Join-Path $PSScriptRoot '../TopSolid.Automation.AI.Studio/Assets/TopSolid'
$manifestPath = Join-Path $destination 'provenance.json'
$existing = @(Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json)
$entries = [Collections.Generic.List[object]]::new()
$replacements = [ordered]@{
    'approve' = 'Cad\Kernel\WX\Dialogs\Tools.OK.png'
    'cancel' = 'Cad\Kernel\WX\Dialogs\Tools.Cancel.png'
    'error' = 'Cad\Kernel\WX\Resources.Error.png'
    'warning' = 'Cad\Kernel\WX\Resources.Warning.png'
    'question' = 'Cad\Kernel\WX\Resources.Question.png'
    'parameter' = 'Cad\Kernel\DB\Parameters\RealParameterEntity.png'
    'arguments' = 'Cad\Kernel\WG\Commands\ShowPropertiesCommand.png'
    'operation' = 'Cam\NC\Kernel\DB\Operations\NCOperation.png'
    'cam-tool' = 'Cam\NC\MillTurn\UI\Resources\ToolEntity.png'
    'cam-favorites' = 'Quote\UI\Resources.Favorite.png'
    'cam-cutting-conditions' = 'Cam\NC\Kernel\UI\Resources\CuttingConditionsPane.png'
    'cam-geometry' = 'Cam\NC\MillTurn\UI\Resources\GeometryPanel.png'
    'cam-strategy' = 'Cam\NC\MillTurn\UI\Resources\Parameters.png'
    'cam-comment' = 'Cam\NC\MillTurn\UI\Resources\CommentsPane.png'
    'cam-multi-axis' = 'Cam\NC\Kernel\UI\Resources\MillTurnMultiAxisPane.png'
    'cam-properties' = 'Cam\NC\MillTurn\UI\Resources\Properties.png'
}
foreach ($entry in $existing) {
    if (!$replacements.Contains($entry.Key) -and !$entry.NativeType) { $entries.Add($entry) }
}
function Import-Icon($key, $source, $nativeType) {
    $file = Join-Path $IconRoot $source
    Copy-Item -LiteralPath $file -Destination (Join-Path $destination ($key + '.png'))
    $entry = [ordered]@{ Key=$key; Source=$source; Sha256=(Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash }
    if ($nativeType) { $entry.NativeType=$nativeType }
    $entries.Add([pscustomobject]$entry)
}
function Import-DocumentIcon($key, $source, $extensions, $documentTypes) {
    $file = Join-Path $IconRoot $source
    Copy-Item -LiteralPath $file -Destination (Join-Path $destination ($key + '.png'))
    for ($i = $entries.Count - 1; $i -ge 0; $i--) {
        if ($entries[$i].Key -eq $key) { $entries.RemoveAt($i) }
    }
    $entry = [ordered]@{ Key=$key; Source=$source; Sha256=(Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash }
    if ($extensions) { $entry.DocumentExtension = $extensions -join ';' }
    if ($documentTypes) { $entry.DocumentType = $documentTypes -join ';' }
    $entries.Add([pscustomobject]$entry)
}
foreach ($key in $replacements.Keys) { Import-Icon $key $replacements[$key] $null }
# Document cards use the exact native PDM document artwork. Keep extensions and
# type names together so a receipt with either form resolves to the same icon.
Import-DocumentIcon 'document-part' 'Cad\Design\DB\Documents\PartDocument.png' @('.TopPrt') @('TopSolid.Cad.Design.DB.Documents.PartDocument')
Import-DocumentIcon 'document-assembly' 'Cad\Design\DB\Documents\AssemblyDocument.png' @('.TopAsm') @('TopSolid.Cad.Design.DB.Documents.AssemblyDocument')
Import-DocumentIcon 'document-drafting' 'Cad\Drafting\DB\Documents\DraftingDocument.png' @('.TopDft') @('TopSolid.Cad.Drafting.DB.Documents.DraftingDocument')
Import-DocumentIcon 'document-millturn' 'Cam\NC\MillTurn\DB\Documents\MillTurnDocument.png' @('.TopMillTurn') @('TopSolid.Cam.NC.MillTurn.DB.Documents.MillTurnDocument')
Import-DocumentIcon 'document-2d' 'Cad\Kernel\DB.D2.Modeling\Documents\ModelingDocument.png' @('.Top2D') @('TopSolid.Cad.Kernel.DB.D2.Modeling.Documents.ModelingDocument')
Import-DocumentIcon 'document-drawing' 'Cad\Kernel\DB.D2.Modeling\Documents\DrawingDocument.png' @('.TopDrw') @('TopSolid.Cad.Kernel.DB.D2.Modeling.Documents.DrawingDocument')
Import-DocumentIcon 'document-millturn-method' 'Cam\NC\MillTurn\DB.Methods\Documents\MillTurnMethodDocument.png' @('.TopMillTurnMethod') @('TopSolid.Cam.NC.MillTurn.DB.Methods.Documents.MillTurnMethodDocument')
Import-DocumentIcon 'document-part-setting' 'Cam\NC\Kernel\DB.PartSetting\Documents\PartSettingDocument.png' @('.TopPrtSet', '.TopNewPrtSet') @('TopSolid.Cam.NC.Kernel.DB.PartSetting.Documents.PartSettingDocument')
# Match the exact native DB class to its original icon. No text/translation guesses,
# and no stripping DB namespace segments that distinguish 2D, form, five-axis or turning.
foreach ($file in Get-ChildItem -LiteralPath (Join-Path $IconRoot 'Cam/NC') -Filter '*Operation.png' -File -Recurse | Sort-Object FullName) {
    $relative = [IO.Path]::GetRelativePath($IconRoot, $file.FullName)
    if ($relative -notmatch '\\DB(?:[.\\])') { continue }
    $type = 'TopSolid.' + $relative.Substring(0, $relative.Length-4).Replace('\','.')
    $key = 'cam-op-' + (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash.Substring(0,16).ToLowerInvariant()
    Import-Icon $key $relative $type
}
$entries | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath $manifestPath -Encoding utf8
Write-Output ('Imported {0} native operation mappings and seven CAM category icons.' -f @($entries | Where-Object NativeType).Count)
& (Join-Path $PSScriptRoot 'Import-DocumentIcons.ps1') -IconRoot $IconRoot
