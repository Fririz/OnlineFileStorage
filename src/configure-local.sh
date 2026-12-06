#!/usr/bin/env bash
set -euo pipefail
cd -- "$(dirname -- "${BASH_SOURCE[0]}")"
umask 077
set -o noclobber
{
    while IFS='=' read -r key value; do
        case "$key" in
            POSTGRES_PASSWORD|JWT_SECRET|STORAGE_LINK_KEY|MINIO_SECRET_KEY|RABBITMQ_PASS|PGADMIN_PASSWORD)
                value=$(openssl rand -hex 32)
                ;;
        esac
        printf '%s=%s\n' "$key" "$value"
    done < .env.example
} > .env
