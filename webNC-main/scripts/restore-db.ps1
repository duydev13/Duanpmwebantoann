<#
.SYNOPSIS
    Kịch bản phục hồi cơ sở dữ liệu SQLite (cafeweb.db) có kiểm tra chữ ký SHA-256 và tạo ảnh chụp an toàn trước khi ghi đè.
.EXAMPLE
    .\restore-db.ps1 -BackupZip "..\cafeweb\CafeWeb\backups\cafeweb_backup_20261209_070000.zip"
#>
param(
    [Parameter(Mandatory = $true)]
    [string]$BackupZip,
    [string]$DbPath = "$PSScriptRoot\..\cafeweb\CafeWeb\cafeweb.db"
)

$ErrorActionPreference = "Stop"
$ProgressPreference = "SilentlyContinue"
Add-Type -AssemblyName System.IO.Compression.FileSystem

if (-not (Test-Path $BackupZip)) {
    Write-Error "Không tìm thấy tệp sao lưu: $BackupZip"
    exit 1
}

# 1. Xác minh mã băm toàn vẹn SHA-256
$shaPath = "$BackupZip.sha256"
if (Test-Path $shaPath) {
    $expectedHash = ((Get-Content $shaPath -Raw).Trim() -split '\s+')[0].ToLowerInvariant()
    $actualHash = (Get-FileHash -Path $BackupZip -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($expectedHash -ne $actualHash) {
        Write-Error "LỖI TOÀN VẸN: Mã SHA-256 không khớp! Mong đợi: $expectedHash | Thực tế: $actualHash"
        exit 2
    }
    Write-Host "[OK] Xác minh toàn vẹn SHA-256 thành công ($actualHash)." -ForegroundColor Green
}
else {
    Write-Warning "Không tìm thấy tệp .sha256 đi kèm. Tiếp tục phục hồi thận trọng..."
}

# 2. Tạo bản chụp dự phòng DB hiện tại trước khi ghi đè
if (Test-Path $DbPath) {
    $preRestore = "$DbPath.pre_restore_$((Get-Date).ToString('yyyyMMdd_HHmmss')).bak"
    Copy-Item -Path $DbPath -Destination $preRestore -Force
    Write-Host "[INFO] Đã lưu bản dự phòng trước phục hồi tại: $preRestore"
}

# 3. Giải nén và khôi phục
$tempDir = Join-Path ([System.IO.Path]::GetTempPath()) "cafeweb_restore_$([Guid]::NewGuid().ToString('N'))"
New-Item -ItemType Directory -Path $tempDir -Force | Out-Null

try {
    [System.IO.Compression.ZipFile]::ExtractToDirectory($BackupZip, $tempDir)
    $restoredDb = Join-Path $tempDir "cafeweb.db"
    if (-not (Test-Path $restoredDb)) {
        Write-Error "Tệp nén sao lưu không chứa cafeweb.db."
        exit 3
    }

    # Xóa WAL/SHM cũ trước khi khôi phục
    Remove-Item -Path "$DbPath-wal", "$DbPath-shm" -Force -ErrorAction SilentlyContinue
    Copy-Item -Path $restoredDb -Destination $DbPath -Force
    if (Test-Path "$tempDir\cafeweb.db-wal") { Copy-Item "$tempDir\cafeweb.db-wal" "$DbPath-wal" -Force }
    if (Test-Path "$tempDir\cafeweb.db-shm") { Copy-Item "$tempDir\cafeweb.db-shm" "$DbPath-shm" -Force }

    Write-Host "[OK] Phục hồi cơ sở dữ liệu thành công tới: $DbPath" -ForegroundColor Green
}
finally {
    if (Test-Path $tempDir) {
        Remove-Item -Path $tempDir -Recurse -Force
    }
}
