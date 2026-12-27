# Downloads kind (Kubernetes in Docker) into .tools/ of this repo. Nothing is installed on your machine.
$ErrorActionPreference = "Stop"
$ProgressPreference = "SilentlyContinue"
$version = "v0.33.0"
$sha256 = "4b22adaa135368c5a465d56bbd8e520cbea87272a06ca00b6078e7b81515c9fc"

$folder = Join-Path (Split-Path $PSScriptRoot) ".tools"
$kind = Join-Path $folder "kind.exe"
if ((Test-Path $kind) -and (Get-FileHash $kind -Algorithm SHA256).Hash -eq $sha256) { Write-Host "kind $version is already in $folder"; return }

New-Item -ItemType Directory -Force $folder | Out-Null
$download = "$kind.download"
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
Invoke-WebRequest "https://github.com/kubernetes-sigs/kind/releases/download/$version/kind-windows-amd64" -OutFile $download -UseBasicParsing
$found = (Get-FileHash $download -Algorithm SHA256).Hash
if ($found -ne $sha256) { throw "The checksum of kind is $found, expected $sha256. Do not run $download." }
Move-Item -Force $download $kind
Write-Host "kind $version is in $folder"
