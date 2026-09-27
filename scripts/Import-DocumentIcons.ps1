param([string]$IconRoot = 'C:\Users\jarrod\Downloads\TopSolid Download\TopSolid.Icons.v7.19\Icons')
$ErrorActionPreference = 'Stop'
$destination = Join-Path $PSScriptRoot '../TopSolid.Automation.AI.Studio/Assets/TopSolid'
$manifestPath = Join-Path $destination 'provenance.json'
$entries = [Collections.Generic.List[object]]::new()
foreach ($entry in (Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json)) { $entries.Add($entry) }
$mapping = Import-Csv (Join-Path $PSScriptRoot 'DocumentIconMap.csv')
# Validate the entire source catalog before copying. Runtime never depends on Downloads.
foreach ($map in $mapping) { if (!(Test-Path -LiteralPath (Join-Path $IconRoot $map.Source))) { throw "Missing icon: $($map.Source)" } }
foreach ($map in $mapping) {
    $extensions = $map.Extensions.Split(';')
    $existing = $entries | Where-Object { $_.DocumentExtension -and @($_.DocumentExtension.Split(';') | Where-Object { $_ -in $extensions }).Count -gt 0 } | Select-Object -First 1
    $key = if ($existing) { $existing.Key } else { 'document-' + $extensions[0].TrimStart('.').ToLowerInvariant() }
    $file = Join-Path $IconRoot $map.Source
    Copy-Item -LiteralPath $file -Destination (Join-Path $destination ($key + '.png'))
    $entry = [ordered]@{ Key=$key; Source=$map.Source; Sha256=(Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash; DocumentExtension=$map.Extensions; IconMatch=$map.Match }
    if ($map.Match -eq 'document') {
        $iconType = 'TopSolid.' + $map.Source.Substring(0, $map.Source.Length - 4).Replace('\', '.')
        # The artwork collection groups Kernel under Cad and tooling modules under
        # Tooling; installed CLR namespaces also use Kernel and Cad respectively.
        $nativeType = $iconType.Replace('TopSolid.Cad.Kernel.', 'TopSolid.Kernel.').Replace('TopSolid.Tooling.', 'TopSolid.Cad.')
        $entry.DocumentType = (@($iconType, $nativeType) | Select-Object -Unique) -join ';'
    }
    for ($i = $entries.Count - 1; $i -ge 0; $i--) { if ($entries[$i].Key -eq $key) { $entries.RemoveAt($i) } }
    $entries.Add([pscustomobject]$entry)
}
$entries | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath $manifestPath -Encoding utf8
Write-Output ('Imported {0} mappings covering {1} extensions.' -f $mapping.Count, @($mapping | ForEach-Object { $_.Extensions.Split(';') }).Count)
