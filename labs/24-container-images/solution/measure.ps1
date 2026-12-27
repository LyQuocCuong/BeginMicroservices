# Measures images of this lab: size, start, memory, packages, known vulnerabilities (HIGH and CRITICAL, and how many have a fix).
#   .\measure.ps1                       old chiseled aot
#   .\measure.ps1 noble,alpine-extra    any other tags of sf24-catalog
param([string[]]$Tags = @("old", "chiseled", "aot"), [int]$Starts = 5, [switch]$NoScan)
$ErrorActionPreference = "Stop"

# Pinned on purpose. In March 2026 somebody published a Trivy that stole credentials (0.69.4 to 0.69.6).
$trivy = "ghcr.io/aquasecurity/trivy:0.77.0@sha256:6c905f47039ccead7e05e9c452b9a880e02d5a410d7eb6b70fa71fd9f7f54a36"
$cache = "sf24-trivy-cache"
$out = Join-Path $PSScriptRoot "out"
New-Item -ItemType Directory -Force $out | Out-Null
function Get-Median($values) { ($values | Sort-Object)[[math]::Floor($values.Count / 2)] }

docker rm -f sf24-trivy 2>$null | Out-Null
if (-not $NoScan) {
    Write-Host "Downloading the list of known vulnerabilities (about 150 MB, once a day)..."
    docker run --rm -v "${cache}:/root/.cache/trivy" $trivy image --quiet --download-db-only
    if ($LASTEXITCODE -ne 0) { throw "Trivy could not download its database." }
    # The scanner gets files and no network, no Docker socket. Whoever owns the socket owns the machine.
    docker run -d --rm --name sf24-trivy --network none -v "${cache}:/root/.cache/trivy" --entrypoint sleep $trivy 1200 | Out-Null
}

$rows = foreach ($tag in $Tags) {
    $image = "sf24-catalog:$tag"
    Write-Host "Measuring $image ..."
    $started = @(); $memory = @()
    1..$Starts | ForEach-Object {
        # --init: otherwise the app is process 1, which Docker creates about 100 ms before the app begins to load.
        $id = docker run -d --rm --init --cpus 1 --memory 256m -p "127.0.0.1:22400:8080" $image
        if ($LASTEXITCODE -ne 0) { throw "$image does not start. Did you build it?" }
        try {
            $about = $null
            for ($i = 0; $i -lt 100 -and -not $about; $i++) {
                try { $about = Invoke-RestMethod "http://127.0.0.1:22400/about" -TimeoutSec 2 } catch { Start-Sleep -Milliseconds 100 }
            }
            $started += $about.startedInMs; $memory += $about.memoryMb
        } finally { docker rm -f $id | Out-Null }
    }

    $tar = Join-Path $out "$tag.tar"
    docker save -o $tar $image
    # What a node downloads: the compressed layers. "docker images" also shows the size on disk.
    $download = (Get-Item $tar).Length

    $row = [ordered]@{ Image = $tag; DownloadMB = [math]::Round($download / 1MB); StartMs = Get-Median $started; MemoryMB = Get-Median $memory }
    if (-not $NoScan) {
        docker cp -q $tar "sf24-trivy:/tmp/$tag.tar"
        docker exec sf24-trivy trivy image --quiet --scanners vuln --skip-db-update --offline-scan --list-all-pkgs --format json --output "/tmp/$tag.json" --input "/tmp/$tag.tar"
        if ($LASTEXITCODE -ne 0) { throw "The scan of $image failed." }
        docker cp -q "sf24-trivy:/tmp/$tag.json" "$out\$tag.json"
        $results = (Get-Content "$out\$tag.json" -Raw -Encoding UTF8 | ConvertFrom-Json).Results
        $found = @($results | ForEach-Object { $_.Vulnerabilities } | Where-Object { $_ })
        $serious = @($found | Where-Object { $_.Severity -in "HIGH", "CRITICAL" })
        $row.OsPackages = @($results | Where-Object { $_.Class -eq "os-pkgs" } | ForEach-Object { $_.Packages }).Count
        $row.NetPackages = @($results | Where-Object { $_.Class -eq "lang-pkgs" } | ForEach-Object { $_.Packages }).Count
        $row.AllCves = @($found | Select-Object -ExpandProperty VulnerabilityID -Unique).Count
        $row.HighCritical = @($serious | Select-Object -ExpandProperty VulnerabilityID -Unique).Count
        $row.WithFix = @($serious | Where-Object { $_.FixedVersion } | Select-Object -ExpandProperty VulnerabilityID -Unique).Count
    }
    Remove-Item $tar
    [pscustomobject]$row
}
docker rm -f sf24-trivy 2>$null | Out-Null
$rows | Format-Table -AutoSize
