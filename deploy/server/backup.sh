#!/bin/sh
# Runs in the container "backup": one backup each day. With the argument "now", it writes one and ends.
set -eu
umask 077

backup() {
  file="/backups/clinic-$(date -u +%Y%m%dT%H%M%SZ).dump"
  # A backup that is cut off never gets the final name.
  if pg_dump --format=custom --file "$file.part" && pg_restore --list "$file.part" >/dev/null; then
    # For the owner of the folder, who is often not root.
    chown "$(stat -c %u:%g /backups)" "$file.part"
    mv "$file.part" "$file"
    echo "Wrote $file"
  else
    rm -f "$file.part"
    echo "The backup failed" >&2
    return 1
  fi
}

if [ "${1:-}" = now ]; then
  backup
  exit
fi
# The shell is the first process of the container, and that one ignores a stop without this line.
trap 'exit 0' TERM INT
while true; do
  # Visitors read that a copy of their data stays for 3 days at most, so this happens also when a backup fails.
  find /backups -name '*.dump*' -mmin +4320 -delete
  find /backups -name '*.dump' -mmin -1440 | grep -q . || backup || true
  sleep 900 &
  wait $!
done
