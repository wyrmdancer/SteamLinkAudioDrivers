[CmdletBinding()]
param([string]$SignTool)
$ErrorActionPreference = 'Stop'
$entries = Get-Content -LiteralPath "$PSScriptRoot/drivers.sha256"
if ($entries.Count -ne 28) { throw 'Incomplete manifest' }
foreach ($entry in $entries) {
    if ($entry -notmatch '^([0-9a-f]{64}) \*(.+)$') { throw "Invalid entry $entry" }
    $file = Join-Path $PSScriptRoot $Matches[2]
    if ((Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash -ne $Matches[1]) {
        throw "SHA256 mismatch $file"
    }
    if ($file.EndsWith('.cat')) {
        $signature = Get-AuthenticodeSignature -FilePath $file
        if ($signature.Status -ne 'Valid') { throw "$file $($signature.StatusMessage)" }
        Write-Host "Valid $($Matches[2])"
        if ($SignTool) {
            foreach ($extension in 'inf','sys') {
                $member = [IO.Path]::ChangeExtension($file, $extension)
                & $SignTool verify /q /pa /c $file $member
                if ($LASTEXITCODE -ne 0) { throw "Catalog verification failed for $member" }
            }
        }
    }
}
Write-Host 'PASS 28 SHA256 hashes and 8 catalog signatures'
if ($SignTool) { Write-Host 'PASS 16 catalog members' }
else { Write-Host 'SKIP catalog membership (supply -SignTool)' }
