#!/usr/bin/env bash
# Kịch bản tự động hóa cài đặt Nginx, cấp chứng chỉ SSL Let's Encrypt (Certbot),
# cấu hình Virtual Host HTTPS và kiểm thử tự động gia hạn (certbot renew --dry-run).
# Cách chạy: sudo ./setup-https-letsencrypt.sh cafenang.vn admin@cafenang.vn
set -euo pipefail

DOMAIN="${1:?Vui lòng nhập tên miền (ví dụ: cafenang.vn)}"
EMAIL="${2:?Vui lòng nhập email quản trị (ví dụ: admin@cafenang.vn)}"

echo "[1/5] Cập nhật hệ thống và cài đặt Nginx + Certbot..."
apt-get update -y
apt-get install -y nginx certbot python3-certbot-nginx openssl curl

echo "[2/5] Tạo thư mục xác thực ACME và cấu hình HTTP tạm thời..."
mkdir -p /var/www/certbot
cat > "/etc/nginx/sites-available/${DOMAIN}" <<EOF
server {
    listen 80;
    server_name ${DOMAIN} www.${DOMAIN};
    location /.well-known/acme-challenge/ { root /var/www/certbot; }
    location / { proxy_pass http://127.0.0.1:5125; }
}
EOF
ln -sf "/etc/nginx/sites-available/${DOMAIN}" "/etc/nginx/sites-enabled/${DOMAIN}"
nginx -t && systemctl reload nginx

echo "[3/5] Cấp chứng chỉ SSL/TLS từ Let's Encrypt cho ${DOMAIN}..."
certbot certonly --webroot -w /var/www/certbot \
    -d "${DOMAIN}" -d "www.${DOMAIN}" \
    --email "${EMAIL}" --agree-tos --no-eff-email --non-interactive

echo "[4/5] Áp dụng cấu hình Virtual Host HTTPS (TLS 1.2/1.3 + HSTS + Rate Limit)..."
sed "s/cafenang\.vn/${DOMAIN}/g" "$(dirname "$0")/nginx-cafeweb.conf" > "/etc/nginx/sites-available/${DOMAIN}"
nginx -t && systemctl reload nginx

echo "[5/5] Kiểm thử gia hạn tự động và xác minh HTTPS..."
certbot renew --dry-run
curl -I "https://${DOMAIN}" | head -n 15
echo | openssl s_client -connect "${DOMAIN}:443" -servername "${DOMAIN}" 2>/dev/null | openssl x509 -noout -issuer -subject -dates

echo "[HOÀN TẤT] Đã triển khai HTTPS thành công cho ${DOMAIN}!"
