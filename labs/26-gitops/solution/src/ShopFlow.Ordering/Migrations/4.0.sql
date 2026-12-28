-- Contract: 3.0 does not use "phone", so it may go. From here on there is no way back to 2.0.
ALTER TABLE orders ALTER COLUMN contact SET NOT NULL;
ALTER TABLE orders DROP COLUMN phone;
