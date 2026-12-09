<#
.SYNOPSIS
    Kịch bản tự động sao lưu cơ sở dữ liệu SQLite (cafeweb.db) cho hệ thống Cà Phê Nắng.
    Hỗ trợ nén ZIP kèm timestamp, sinh mã kiểm tra toàn vẹn SHA-256, chiến lược lưu trữ đa nơi (3-2-1) và xoay vòng lưu giữ.
.EXAMPLE
    .\backup-db.ps1 -RetentionDays 14 -OffsiteDir "D:\CafeWeb_OffsiteBackups"
#>
param(
    [string]$DbPath = "$PSScriptRoot\..\cafeweb\CafeWeb\cafeweb.db",
    [string]$BackupDir = "$PSScriptRoot\..\cafeweb\CafeWeb\backups",
    [string]$OffsiteDir = "",
    [int]$RetentionDays = 14
)

$ErrorActionPreference = "Stop"
$ProgressPreference = "SilentlyContinue"
Add-Type -AssemblyName System.IO.Compression.FileSystem

if (-not (Test-Path $DbPath)) {
    Write-Error "Không tìm thấy tệp cơ sở dữ liệu tại: $DbPath"
    exit 1
}

New-Item -ItemType Directory -Path $BackupDir -Force | Out-Null

$timestamp = (Get-Date).ToUniversalTime().ToString("yyyyMMdd_HHmmss")
$stagingDir = Join-Path $BackupDir "staging_$timestamp"
$zipName = "cafeweb_backup_$timestamp.zip"
$zipPath = Join-Path $BackupDir $zipName
$shaPath = "$zipPath.sha256"

New-Item -ItemType Directory -Path $stagingDir -Force | Out-Null

try {
    # Sao chép DB cùng các file WAL/SHM (nếu có) để bảo toàn trạng thái giao dịch
    Copy-Item -Path $DbPath -Destination (Join-Path $stagingDir "cafeweb.db") -Force
    if (Test-Path "$DbPath-wal") { Copy-Item -Path "$DbPath-wal" -Destination (Join-Path $stagingDir "cafeweb.db-wal") -Force }
    if (Test-Path "$DbPath-shm") { Copy-Item -Path "$DbPath-shm" -Destination (Join-Path $stagingDir "cafeweb.db-shm") -Force }

    # Nén bản sao lưu bằng .NET ZipFile (chạy ổn định trong Task Scheduler không cần console UI)
    if (Test-Path $zipPath) { Remove-Item $zipPath -Force }
    [System.IO.Compression.ZipFile]::CreateFromDirectory($stagingDir, $zipPath, [System.IO.Compression.CompressionLevel]::Optimal, $false)

    # Tính mã băm toàn vẹn SHA-256
    $hash = (Get-FileHash -Path $zipPath -Algorithm SHA256).Hash.ToLowerInvariant()
    "$hash  $zipName" | Out-File -FilePath $shaPath -Encoding ascii -Force

    Write-Host "[OK] Đã tạo bản sao lưu: $zipPath" -ForegroundColor Green
    Write-Host "[OK] SHA-256: $hash" -ForegroundColor Cyan

    # Chiến lược lưu trữ đa nơi (Offsite / Offline backup copy)
    if (-not [string]::IsNullOrWhiteSpace($OffsiteDir)) {
        New-Item -ItemType Directory -Path $OffsiteDir -Force | Out-Null
        Copy-Item -Path $zipPath, $shaPath -Destination $OffsiteDir -Force
        Write-Host "[OK] Đã đồng bộ bản sao thứ 2 tới: $OffsiteDir" -ForegroundColor Green
    }

    # Áp dụng chính sách xoay vòng lưu giữ (Retention Policy)
    $cutoff = (Get-Date).AddDays(-$RetentionDays)
    Get-ChildItem -Path $BackupDir -Filter "cafeweb_backup_*.zip" | Where-Object { $_.LastWriteTime -lt $cutoff } | ForEach-Object {
        Remove-Item $_.FullName -Force
        $oldSha = "$($_.FullName).sha256"
        if (Test-Path $oldSha) { Remove-Item $oldSha -Force }
        Write-Host "[INFO] Đã dọn bản sao lưu cũ hơn $RetentionDays ngày: $($_.Name)"
    }
}
finally {
    if (Test-Path $stagingDir) {
        Remove-Item -Path $stagingDir -Recurse -Force
    }
}
