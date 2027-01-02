# The nightly job that ShopFlow had before this lab. It was written when Inventory had two tables. It is green every night.
set -e
pg_dump -d inventory -t products -t reservations -Fc -f /run/nightly.dump
echo "pg_dump: OK, $(stat -c %s /run/nightly.dump) bytes"

# What nobody has ever done: restore it, and count.
dropdb --if-exists scratch && createdb scratch
pg_restore -d scratch --no-owner --no-privileges /run/nightly.dump
for table in $(psql -d inventory -Atc "SELECT tablename FROM pg_tables WHERE schemaname = 'public' ORDER BY 1"); do
  echo "  $table: $(psql -d inventory -Atc "SELECT count(*) FROM $table") alive, $(psql -d scratch -Atc "SELECT count(*) FROM $table" 2>/dev/null || echo MISSING) in the dump"
done
dropdb scratch && rm /run/nightly.dump
