#!/usr/bin/env bash
# Kịch bản tự động sao lưu cơ sở dữ liệu SQLite (Linux/Ubuntu) - Cà Phê Nắng
# Ví dụ cấu hình Cron chạy hàng ngày lúc 02:00 sáng:
#   0 2 * * * /opt/cafeweb/scripts/backup-db.sh >> /var/log/cafeweb-backup.log 2>&1
set -euo pipefail

DB_PATH="${1:-/opt/cafeweb/CafeWeb/cafeweb.db}"
BACKUP_DIR="${2:-/opt/cafeweb/backups}"
OFFSITE_DIR="${3:-}"
RETENTION_DAYS="${4:-14}"

mkdir -p "$BACKUP_DIR"
TIMESTAMP="$(date -u +%Y%m%d_%H%M%S)"
TEMP_DB="$BACKUP_DIR/cafeweb_backup_${TIMESTAMP}.db"
ARCHIVE="$BACKUP_DIR/cafeweb_backup_${TIMESTAMP}.tar.gz"

if command -v sqlite3 >/dev/null 2>&1; then
    sqlite3 "$DB_PATH" ".backup '$TEMP_DB'"
    INTEGRITY="$(sqlite3 "$TEMP_DB" "PRAGMA integrity_check;")"
    if [[ "$INTEGRITY" != "ok" ]]; then
        rm -f "$TEMP_DB"
        echo "[ERROR] PRAGMA integrity_check failed: $INTEGRITY" >&2
        exit 1
    fi
else
    cp "$DB_PATH" "$TEMP_DB"
fi

tar -czf "$ARCHIVE" -C "$BACKUP_DIR" "$(basename "$TEMP_DB")"
rm -f "$TEMP_DB"
sha256sum "$ARCHIVE" > "${ARCHIVE}.sha256"

echo "[OK] Backup created: $ARCHIVE"

if [[ -n "$OFFSITE_DIR" ]]; then
    mkdir -p "$OFFSITE_DIR"
    cp "$ARCHIVE" "${ARCHIVE}.sha256" "$OFFSITE_DIR/"
    echo "[OK] Synced offsite copy to: $OFFSITE_DIR"
fi

find "$BACKUP_DIR" -type f -name "cafeweb_backup_*.tar.gz*" -mtime +"$RETENTION_DAYS" -delete
