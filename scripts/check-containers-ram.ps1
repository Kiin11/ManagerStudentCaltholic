<#
.SYNOPSIS
    Kiểm tra RAM tất cả container (Nginx, Redis, App .NET) trên Windows Docker Desktop.
.DESCRIPTION
    Lấy thông số RAM thực tế từ `docker stats --no-stream` cho tất cả container đang chạy
    (phân loại tự động nginx / redis / dotnet_app / postgres), hiển thị bảng tổng hợp
    và tùy chọn xuất JSON snapshot cho Admin System Health Dashboard (/Admin/Logs).
.EXAMPLE
    powershell -File scripts/check-containers-ram.ps1
.EXAMPLE
    powershell -File scripts/check-containers-ram.ps1 -OutputPath ManagerStudentCaltholic/logs/container-ram-stats.json
#>
param(
    [string]$OutputPath = "",
    [switch]$Quiet
)

$ErrorActionPreference = "Stop"

function ConvertTo-Megabytes {
    param([string]$SizeText)
    if ([string]::IsNullOrWhiteSpace($SizeText)) { return 0.0 }
    $clean = $SizeText.Trim()
    if ($clean -match '^([0-9]+(?:\.[0-9]+)?)\s*([A-Za-z]+)$') {
        $val = [double]$Matches[1]
        switch ($Matches[2].ToLowerInvariant()) {
            "gib" { return [math]::Round($val * 1024.0, 1) }
            "gb"  { return [math]::Round($val * 1024.0, 1) }
            "mib" { return [math]::Round($val, 1) }
            "mb"  { return [math]::Round($val, 1) }
            "kib" { return [math]::Round($val / 1024.0, 1) }
            "kb"  { return [math]::Round($val / 1024.0, 1) }
            "b"   { return [math]::Round($val / (1024.0 * 1024.0), 1) }
            default { return [math]::Round($val, 1) }
        }
    }
    return 0.0
}

function Resolve-ContainerRole {
    param([string]$Name)
    if ([string]::IsNullOrWhiteSpace($Name)) { return "other" }
    $lower = $Name.ToLowerInvariant()
    if ($lower -match 'nginx|proxy') { return "nginx" }
    if ($lower -match 'redis') { return "redis" }
    if ($lower -match 'dotnet|parish|app|web') { return "dotnet_app" }
    if ($lower -match 'postgres|pg') { return "postgres" }
    return "other"
}

$rawLines = docker stats --no-stream --format "{{.Name}}|{{.MemUsage}}|{{.MemPerc}}|{{.CPUPerc}}" 2>&1
if ($LASTEXITCODE -ne 0) {
    Write-Error "Không thể chạy 'docker stats'. Hãy đảm bảo Docker Desktop đang chạy. Chi tiết: $rawLines"
    exit 1
}

$containers = @()
$totalRamMb = 0.0

foreach ($line in $rawLines) {
    if ([string]::IsNullOrWhiteSpace($line) -or ($line -notmatch '\|')) { continue }
    $parts = $line -split '\|'
    if ($parts.Count -lt 4) { continue }

    $name = $parts[0].Trim()
    $memParts = $parts[1] -split '/'
    $usedMb = ConvertTo-Megabytes ($memParts[0])
    $limitMb = if ($memParts.Count -ge 2) { ConvertTo-Megabytes ($memParts[1]) } else { 0.0 }

    $memPct = 0.0
    [double]::TryParse(($parts[2].Trim() -replace '%', ''), [System.Globalization.NumberStyles]::Float, [System.Globalization.CultureInfo]::InvariantCulture, [ref]$memPct) | Out-Null

    $cpuPct = 0.0
    [double]::TryParse(($parts[3].Trim() -replace '%', ''), [System.Globalization.NumberStyles]::Float, [System.Globalization.CultureInfo]::InvariantCulture, [ref]$cpuPct) | Out-Null

    $role = Resolve-ContainerRole $name
    $totalRamMb = [math]::Round($totalRamMb + $usedMb, 1)

    $containers += [PSCustomObject]@{
        name          = $name
        role          = $role
        memoryUsageMb = $usedMb
        memoryLimitMb = $limitMb
        usagePercent  = [math]::Round($memPct, 1)
        cpuPercent    = [math]::Round($cpuPct, 1)
        isRunning     = $true
        status        = "Up"
    }
}

if (-not $Quiet) {
    Write-Host "`n=== KIEM TRA RAM CONTAINER (NGINX / REDIS / APP .NET) - $(Get-Date -Format 'yyyy-MM-dd HH:mm:ss') ===" -ForegroundColor Cyan
    if ($containers.Count -eq 0) {
        Write-Host "Khong co container nao dang chay." -ForegroundColor Yellow
    } else {
        $containers | Select-Object @{N='Container';E={$_.name}}, @{N='Role';E={$_.role}}, @{N='RAM Used (MB)';E={$_.memoryUsageMb}}, @{N='RAM Limit (MB)';E={$_.memoryLimitMb}}, @{N='RAM %';E={"$($_.usagePercent)%"}}, @{N='CPU %';E={"$($_.cpuPercent)%"}} | Format-Table -AutoSize
        Write-Host "Tong RAM cac container dang chay: $totalRamMb MB`n" -ForegroundColor Green
    }
}

if (-not [string]::IsNullOrWhiteSpace($OutputPath)) {
    $os = Get-CimInstance Win32_OperatingSystem -ErrorAction SilentlyContinue
    $hostTotalMb = if ($os) { [math]::Round($os.TotalVisibleMemorySize / 1024.0, 1) } else { 0.0 }
    $hostUsedMb = if ($os) { [math]::Round(($os.TotalVisibleMemorySize - $os.FreePhysicalMemory) / 1024.0, 1) } else { 0.0 }

    $payload = [PSCustomObject]@{
        capturedAtUtc     = (Get-Date).ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ")
        hostTotalMemoryMb = $hostTotalMb
        hostUsedMemoryMb  = $hostUsedMb
        containers        = $containers
    }

    $dir = Split-Path -Parent $OutputPath
    if (-not [string]::IsNullOrWhiteSpace($dir) -and -not (Test-Path $dir)) {
        New-Item -ItemType Directory -Path $dir -Force | Out-Null
    }

    $tmp = "$OutputPath.tmp"
    $payload | ConvertTo-Json -Depth 4 | Set-Content -Path $tmp -Encoding UTF8
    Move-Item -Path $tmp -Destination $OutputPath -Force

    if (-not $Quiet) {
        Write-Host "Da xuat snapshot JSON: $OutputPath" -ForegroundColor Gray
    }
}
