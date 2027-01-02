#!/bin/sh
# The way back in time for PostgreSQL (Lab 33), with nothing but its own tools. In the cloud a managed database does this for you.
#   archive <path> <name>   PostgreSQL calls it for every finished log segment
#   nightly                 a full copy at the start and then every day
#   full                    a full copy now
#   unpack <time>           in a new pod: the newest full copy that was complete before this time ("latest": the newest one)
set -eu
store=/backup
case "$1" in
  archive)
    target="$store/wal/$3.gz"
    mkdir -p "$store/wal"
    # After a crash PostgreSQL may hand over the same segment again: fine. Another one with the same name: never overwrite.
    if [ -f "$target" ]; then gunzip -c "$target" | cmp -s - "$2"; exit; fi
    gzip -c "$2" > "$target.part"; sync "$target.part"; mv "$target.part" "$target" ;;
  full)
    mkdir -p "$store/full"
    part="$store/full/.part-$$"
    trap 'rm -rf "$part"' EXIT
    pg_basebackup -h /var/run/postgresql -U postgres -D "$part" -Ft -z -X none --checkpoint=fast --no-password 2>&1 | grep -v "^NOTICE" >&2 || true
    tar -tzf "$part/base.tar.gz" > /dev/null                 # a copy that cannot be read is no copy
    name=$(date -u +%Y%m%dT%H%M%SZ)                          # when it was COMPLETE: it is of no use for a moment before that
    mv "$part" "$store/full/$name"
    echo "$name"
    # Keep seven full copies, and the log from the oldest of them on.
    ls "$store/full" | sort -r | tail -n +8 | while read -r old; do rm -rf "${store:?}/full/$old"; done
    oldest=$(ls "$store/full" | sort | head -1)
    segment=$(tar -xzOf "$store/full/$oldest/base.tar.gz" backup_label | sed -n 's/^START WAL LOCATION.*file \([0-9A-F]*\)).*/\1/p')
    pg_archivecleanup -x .gz "$store/wal" "$segment" ;;
  nightly)
    while :; do
      until pg_isready -q -h /var/run/postgresql -U postgres; do sleep 2; done
      if "$0" full; then sleep 86400; else echo "No backup was made, trying again in a minute" >&2; sleep 60; fi
    done ;;
  unpack)
    limit=$(echo "$2" | tr ' ' T | tr -d ':-' | cut -c1-15)      # 20270102T081916, like the names
    for name in $(ls "$store/full" | sort -r); do
      if [ "$2" = latest ] || [ "$(printf '%s\n%s\n' "${name%Z}" "$limit" | sort | head -1)" = "${name%Z}" ]; then break; fi
      name=
    done
    [ -n "${name:-}" ] || { echo "There is no full copy from before $2" >&2; exit 1; }
    echo "Starting from the full copy of $name"
    mkdir -p "$PGDATA"; chmod 700 "$PGDATA"
    tar -xzf "$store/full/$name/base.tar.gz" -C "$PGDATA"
    mkdir -p "$PGDATA/pg_wal"
    touch "$PGDATA/recovery.signal" ;;
esac
