# Builds every lab and system/. With -Test also runs the tests of solution/ and system/ (they must be green).
#   powershell -ExecutionPolicy Bypass -File scripts/build-all.ps1
#   powershell -ExecutionPolicy Bypass -File scripts/build-all.ps1 -Lab 02 -Test
param([string] $Lab = '', [switch] $Test)
$ErrorActionPreference = 'Continue'
$root = Split-Path $PSScriptRoot -Parent
$solutions = Get-ChildItem (Join-Path $root 'labs'), (Join-Path $root 'system') -Recurse -Filter *.slnx |
    Where-Object { -not $Lab -or $_.FullName -match "\\labs\\$Lab-" } | Sort-Object FullName
$failed = @()
foreach ($s in $solutions) {
    $name = $s.FullName.Substring($root.Length + 1)
    dotnet build $s.FullName -v q --nologo | Select-String -Pattern ' error ' | Select-Object -First 5 | ForEach-Object { Write-Host $_ }
    $ok = $LASTEXITCODE -eq 0
    $what = 'build'
    if ($ok -and $Test -and $name -notmatch '\\start\\') {
        $what = 'build + test'
        Push-Location $s.DirectoryName
        try { dotnet test --no-build | Select-String -Pattern '^failed ', '^  (total|failed):' | ForEach-Object { Write-Host "   $_" }; $ok = $LASTEXITCODE -eq 0 }
        finally { Pop-Location }
    }
    Write-Host ("{0} {1} ({2})" -f $(if ($ok) { '[OK]  ' } else { '[FAIL]' }), $name, $what) -ForegroundColor $(if ($ok) { 'Green' } else { 'Red' })
    if (-not $ok) { $failed += $name }
}
Write-Host "`n$($solutions.Count - $failed.Count) of $($solutions.Count) solutions OK"
if ($failed) { exit 1 }
