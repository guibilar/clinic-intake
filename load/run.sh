#!/usr/bin/env bash
# Runs one load test against the full system on this machine, without the limits of the public demo:
#   DEMO_WORKSPACES=false docker compose up --build --wait
#   load/run.sh target             50 saves per second for 30 minutes
#   load/run.sh limit              more and more saves, up to 800 per second
#   load/run.sh spike              5 times the load for one minute
# Settings: DURATION=5m, RATE=100, PATIENTS=500, STEP=40s. The data stays in the database of the demo.
set -euo pipefail
cd "$(dirname "$0")"

exec docker run --rm --network clinic-intake_default --user "$(id -u)" \
  -v "$PWD:/load:ro" -e PROFILE="${1:?target, limit, or spike}" \
  -e DURATION="${DURATION:-}" -e RATE="${RATE:-}" -e PATIENTS="${PATIENTS:-}" -e STEP="${STEP:-}" \
  grafana/k6:1.5.0 run --quiet /load/patients.js
