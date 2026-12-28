-- Expand: only add. 1.0 does not know this column and does not have to.
-- Nullable and without a default: PostgreSQL changes the catalog and touches no row.
ALTER TABLE orders ADD COLUMN contact text;
