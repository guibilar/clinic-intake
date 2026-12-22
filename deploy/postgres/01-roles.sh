#!/bin/sh
# Runs once, when the database is created. The owner role (POSTGRES_USER) runs migrations.
# The application role can only read and write rows.
set -eu
psql -v ON_ERROR_STOP=1 -v app_password="$APP_PASSWORD" -U "$POSTGRES_USER" -d "$POSTGRES_DB" <<'SQL'
CREATE ROLE clinic_app LOGIN PASSWORD :'app_password';
ALTER DEFAULT PRIVILEGES GRANT USAGE ON SCHEMAS TO clinic_app;
ALTER DEFAULT PRIVILEGES GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO clinic_app;
ALTER DEFAULT PRIVILEGES GRANT USAGE, SELECT ON SEQUENCES TO clinic_app;
SQL
