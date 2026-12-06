#!/usr/bin/env bash
set -euo pipefail
cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.."

evidence_dir=${1:?Pass the path for acceptance logs}
mkdir -p -- "$evidence_dir"
evidence_dir=$(realpath -- "$evidence_dir")
fixture_dir=$(mktemp -d)
trap 'rm -rf -- "$fixture_dir"' EXIT
umask 077
cp src/.env.example src/configure-local.sh "$fixture_dir/"
"$fixture_dir/configure-local.sh"
env_file="$fixture_dir/.env"
suffix="$(date +%s)-$RANDOM"
source_project="ofs-check-$suffix"
restore_project="ofs-restore-$suffix"
source_port=${OFS_TEST_PORT:-16002}
restore_port=${OFS_RESTORE_PORT:-16003}
export MULTIPART_LIFETIME_SECONDS=90

source_compose() {
    GATEWAY_PORT="$source_port" docker compose --env-file "$env_file" -p "$source_project" -f src/docker-compose.yaml "$@"
}

restore_compose() {
    GATEWAY_PORT="$restore_port" docker compose --env-file "$env_file" -p "$restore_project" -f src/docker-compose.yaml "$@"
}

finish() {
    status=$?
    trap - EXIT
    source_compose down --volumes >/dev/null 2>&1 || true
    restore_compose down --volumes >/dev/null 2>&1 || true
    rm -rf -- "$fixture_dir"
    exit "$status"
}
trap finish EXIT

{
    date -Is
    if [[ -f SOURCE_COMMIT && $(< SOURCE_COMMIT) != '$Format:%H$' ]]; then
        cat SOURCE_COMMIT
    else
        git rev-parse HEAD
    fi
    docker compose version
    docker info --format '{{.ServerVersion}}'
    source_compose up -d --build --wait --wait-timeout 180
    python3 tools/acceptance.py --url "http://127.0.0.1:$source_port" --expires-in 90 \
        --fixture "$fixture_dir/fixture.json"
    source_compose logs --no-color filestorageservice |
        awk '/Stored part|Completed upload/'
    source_compose restart
    python3 tools/acceptance.py --url "http://127.0.0.1:$source_port" --verify-fixture "$fixture_dir/fixture.json"

    source_compose stop ocelot identity-service fileapiservice filestorageservice minio
    for db in identityServiceDb fileApiServiceDb; do
        source_compose exec -T postgres pg_dump -U storage -Fc "$db" > "$fixture_dir/$db.dump"
    done
    docker run --rm --network none -v "${source_project}_minio_data:/data:ro" \
        alpine:3.22 tar -C /data -czf - . > "$fixture_dir/minio.tgz"

    restore_compose up -d --wait --wait-timeout 120 postgres
    for db in identityServiceDb fileApiServiceDb; do
        restore_compose exec -T postgres pg_restore -U storage --create -d postgres < "$fixture_dir/$db.dump"
    done
    restore_compose create minio
    docker run --rm -i --network none -v "${restore_project}_minio_data:/data" \
        alpine:3.22 tar -C /data -xzf - < "$fixture_dir/minio.tgz"
    restore_compose up -d --build --wait --wait-timeout 180
    python3 tools/acceptance.py --url "http://127.0.0.1:$restore_port" --verify-fixture "$fixture_dir/fixture.json"
    date -Is
} 2>&1 | tee "$evidence_dir/acceptance.log"
