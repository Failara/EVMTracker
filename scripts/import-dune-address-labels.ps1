[CmdletBinding()]
param(
    [string] $Revision = '475a7e1db901aeb67539bfa701033eb9b32dcd79',
    [string] $SavedHtmlPath
)

$ErrorActionPreference = 'Stop'
if ($Revision -notmatch '^[0-9a-f]{40}$') { throw 'Use a full pinned Git commit SHA.' }
$repositoryRoot = Split-Path -Parent $PSScriptRoot
$outputDirectory = Join-Path $repositoryRoot 'src/Services/Notification/EVMTracker.Notification.Infrastructure/AddressLabels/Data'
$sourcePath = 'dbt_subprojects/hourly_spellbook/models/_sector/cex/addresses/chains/cex_evms_addresses.sql'
$sourceUrl = "https://raw.githubusercontent.com/duneanalytics/spellbook/$Revision/$sourcePath"
$sql = [string](Invoke-WebRequest -Uri $sourceUrl -TimeoutSec 60).Content
$license = [string](Invoke-WebRequest -Uri "https://raw.githubusercontent.com/duneanalytics/spellbook/$Revision/LICENSE" -TimeoutSec 60).Content

# Parse only the static SQL VALUES tuples, including SQL-escaped apostrophes.
$pattern = "(?im)^\s*,?\s*\((0x[0-9a-f]{40}),\s*'((?:[^']|'')*)',\s*'((?:[^']|'')*)',\s*'((?:[^']|'')*)',\s*(?:date|timestamp)\s*'([^']+)'\s*\)\s*,?\s*$"
$matches = [regex]::Matches($sql, $pattern)
$tupleCount = [regex]::Matches($sql, '(?im)^\s*,?\s*\(0x').Count
if ($matches.Count -eq 0 -or $matches.Count -ne $tupleCount) {
    throw "SQL format changed: parsed $($matches.Count) of $tupleCount tuples. No catalog was written."
}
$entries = @($matches | ForEach-Object {
    [ordered]@{
        address = $_.Groups[1].Value.ToLowerInvariant()
        exchange = $_.Groups[2].Value.Replace("''", "'")
        name = $_.Groups[3].Value.Replace("''", "'")
        addedBy = $_.Groups[4].Value.Replace("''", "'")
        addedDate = $_.Groups[5].Value
    }
})
$duplicates = @($entries | Group-Object { $_['address'] } | Where-Object Count -gt 1)
if ($duplicates.Count -gt 0) { throw 'Duplicate source addresses require review before importing.' }

$verifiedSavedRows = 0
if ($SavedHtmlPath) {
    $html = Get-Content -LiteralPath $SavedHtmlPath -Raw
    $table = [regex]::Match($html, '(?s)<table\b.*?</table>').Value
    foreach ($row in [regex]::Matches($table, '(?s)<tr\b[^>]*>(.*?)</tr>')) {
        $cells = @([regex]::Matches($row.Groups[1].Value, '(?s)<td\b[^>]*>(.*?)</td>') | ForEach-Object {
            [Net.WebUtility]::HtmlDecode([regex]::Replace($_.Groups[1].Value, '<[^>]+>', '')).Trim()
        })
        if ($cells.Count -ne 5) { continue }
        $entry = $entries | Where-Object { $_.address -eq $cells[0] }
        if (-not $entry -or $entry.exchange -cne $cells[1] -or $entry.name -cne $cells[2]) {
            throw "Saved table differs from upstream at address $($cells[0]). No catalog was written."
        }
        $verifiedSavedRows++
    }
    if ($verifiedSavedRows -eq 0) { throw 'The saved HTML contained no verifiable table rows.' }
}

$catalog = [ordered]@{
    source = 'Dune Spellbook cex_evms.addresses; contributors including hildobby and soispoke'
    queryUrl = 'https://dune.com/queries/3237025/5414660'
    sourceUrl = $sourceUrl
    revision = $Revision
    downloadedAtUtc = [DateTimeOffset]::UtcNow.ToString('O')
    sqlSha256 = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($sql))).ToLowerInvariant()
    rowCount = $entries.Count
    verifiedSavedHtmlRows = $verifiedSavedRows
    scope = 'EVM-wide source attribution; the source table does not provide chain IDs'
    licenseFile = 'DUNE-SPELLBOOK-LICENSE.txt'
    entries = $entries
}
New-Item -ItemType Directory -Path $outputDirectory -Force | Out-Null
$catalog | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath (Join-Path $outputDirectory 'dune-cex-addresses.json') -Encoding utf8
$normalizedLicense = [regex]::Replace($license.Replace("`t", '    '), '(?m)[ \t]+$', '').TrimEnd()
$normalizedLicense | Set-Content -LiteralPath (Join-Path $outputDirectory 'DUNE-SPELLBOOK-LICENSE.txt') -Encoding utf8
Write-Output "Imported $($entries.Count) unique addresses; verified $verifiedSavedRows rows against the saved Dune page."
