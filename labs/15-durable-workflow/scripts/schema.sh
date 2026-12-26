#!/bin/sh
# Creates the two databases of Temporal, or brings them up to date. Safe to run again.
set -eu
setup() {
  tool="temporal-sql-tool --plugin postgres12 --ep db -p 5432 -u shopflow --db $1"
  $tool create
  # Fails when the schema is there already; update-schema then has nothing to do.
  $tool setup-schema -v 0.0 || echo "schema of $1 exists"
  $tool update-schema -d "/etc/temporal/schema/postgresql/v12/$2/versioned"
}
setup temporal temporal
setup temporal_visibility visibility
