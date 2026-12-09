#!/usr/bin/env bash
# Kịch bản phục hồi cơ sở dữ liệu SQLite có xác minh SHA-256 và PRAGMA integrity_check
set -euo pipefail

ARCHIVE="${1:?Cần truyền đường dẫn file backup (.tar.gz)}"
DB_PATH="${2:-/opt/cafeweb/CafeWeb/cafeweb.db}"

if [[ -f "${ARCHIVE}.sha256" ]]; then
    sha256sum -c "${ARCHIVE}.sha256"
    echo "[OK] Kiểm tra mã băm SHA-256 thành công."
fi

TEMP_DIR="$(mktemp -d)"
trap 'rm -rf "$TEMP_DIR"' EXIT

tar -xzf "$ARCHIVE" -C "$TEMP_DIR"
RESTORED_DB="$(find "$TEMP_DIR" -maxdepth 1 -name '*.db' | head -n 1)"

if [[ -z "$RESTORED_DB" ]]; then
    echo "[ERROR] Không tìm thấy file .db trong bản sao lưu." >&2
    exit 1
fi

if command -v sqlite3 >/dev/null 2>&1; then
    INTEGRITY="$(sqlite3 "$RESTORED_DB" "PRAGMA integrity_check;")"
    if [[ "$INTEGRITY" != "ok" ]]; then
        echo "[ERROR] Cơ sở dữ liệu khôi phục bị lỗi: $INTEGRITY" >&2
        exit 2
    fi
fi

if [[ -f "$DB_PATH" ]]; then
    cp "$DB_PATH" "${DB_PATH}.pre_restore_$(date -u +%Y%m%d_%H%M%S).bak"
fi

rm -f "${DB_PATH}-wal" "${DB_PATH}-shm"
cp "$RESTORED_DB" "$DB_PATH"
echo "[OK] Đã phục hồi cơ sở dữ liệu thành công tới: $DB_PATH"
