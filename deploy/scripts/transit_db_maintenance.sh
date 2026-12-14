#!/usr/bin/env bash
set -euo pipefail

export TZ="America/Lima"

COMPOSE_PROJECT_DIR="${COMPOSE_PROJECT_DIR:-/opt/onprem-transit}"
DB_CONTAINER="${DB_CONTAINER:-transit_onprem_postgis}"
DB_NAME="${POSTGRES_DB:-transit_db}"
DB_USER="${POSTGRES_USER:-transit_admin}"
BACKUP_DIR="${BACKUP_DIR:-/var/backups/transit-postgis}"
RETENTION_DAYS="${RETENTION_DAYS:-14}"
LOG_FILE="${LOG_FILE:-/var/log/transit_db_maintenance.log}"

mkdir -p "$BACKUP_DIR" "$(dirname "$LOG_FILE")"

log() {
    local level="$1"
    shift
    printf '[%s] [%s] %s\n' "$(date '+%Y-%m-%d %H:%M:%S %z')" "$level" "$*" | tee -a "$LOG_FILE"
}

run_psql() {
    local sql="$1"
    docker exec -i "$DB_CONTAINER" psql -v ON_ERROR_STOP=1 -U "$DB_USER" -d "$DB_NAME" -c "$sql"
}

ensure_monthly_partition() {
    local month_offset="$1"
    local start_date next_date part_suffix part_name sql

    if [[ "$month_offset" -eq 0 ]]; then
        start_date="$(date -d "$(date '+%Y-%m-01')" '+%Y-%m-%d')"
        next_date="$(date -d "$start_date +1 month" '+%Y-%m-%d')"
    else
        start_date="$(date -d "$(date '+%Y-%m-01') +${month_offset} month" '+%Y-%m-%d')"
        next_date="$(date -d "$start_date +1 month" '+%Y-%m-%d')"
    fi

    part_suffix="$(date -d "$start_date" '+%Y_%m')"
    part_name="vehicle_positions_p${part_suffix}"

    sql=$(cat <<EOF
CREATE TABLE IF NOT EXISTS public.${part_name}
    PARTITION OF public.vehicle_positions
    FOR VALUES FROM ('${start_date} 00:00:00-05') TO ('${next_date} 00:00:00-05');
EOF
)

    log "INFO" "Verificando/creando partición ${part_name} [${start_date} -> ${next_date})..."
    run_psql "$sql" >/dev/null
    log "INFO" "Partición ${part_name} lista."
}

run_compressed_backup() {
    local timestamp dump_file tmp_file size_human

    timestamp="$(date '+%Y%m%d_%H%M%S')"
    dump_file="${BACKUP_DIR}/${DB_NAME}_${timestamp}.dump"
    tmp_file="${dump_file}.tmp"

    log "INFO" "Iniciando respaldo comprimido de ${DB_NAME} hacia ${dump_file}..."

    docker exec -i "$DB_CONTAINER" \
        pg_dump -U "$DB_USER" -d "$DB_NAME" -Fc -Z 6 \
        > "$tmp_file"

    if [[ ! -s "$tmp_file" ]]; then
        rm -f "$tmp_file"
        log "ERROR" "El archivo de respaldo generado está vacío."
        exit 1
    fi

    mv "$tmp_file" "$dump_file"
    size_human="$(du -h "$dump_file" | cut -f1)"
    log "INFO" "Respaldo completado correctamente (${size_human}): ${dump_file}"
}

cleanup_old_backups() {
    log "INFO" "Eliminando respaldos con más de ${RETENTION_DAYS} días en ${BACKUP_DIR}..."
    find "$BACKUP_DIR" -type f -name "${DB_NAME}_*.dump" -mtime +"$RETENTION_DAYS" -print -delete | while read -r deleted_file; do
        log "INFO" "Respaldo antiguo eliminado: ${deleted_file}"
    done
}

main() {
    if [[ -f "${COMPOSE_PROJECT_DIR}/.env" ]]; then
        set -a
        source "${COMPOSE_PROJECT_DIR}/.env"
        set +a
        DB_NAME="${POSTGRES_DB:-$DB_NAME}"
        DB_USER="${POSTGRES_USER:-$DB_USER}"
    fi

    log "INFO" "=== Inicio de mantenimiento PostgreSQL/PostGIS (${DB_NAME}) ==="
    ensure_monthly_partition 0
    ensure_monthly_partition 1
    run_compressed_backup
    cleanup_old_backups
    log "INFO" "=== Fin de mantenimiento exitoso ==="
}

main "$@"
