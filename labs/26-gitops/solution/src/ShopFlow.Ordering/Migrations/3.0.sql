-- Nobody writes "phone" alone any more: 1.0 is gone. Copy what is missing, and let 3.0 leave "phone" empty.
-- With millions of rows do this in batches, outside of the release.
UPDATE orders SET contact = phone WHERE contact IS NULL;
ALTER TABLE orders ALTER COLUMN phone DROP NOT NULL;
