-- Shipping has an account of its own, and not a superuser: PostgreSQL keeps 3 connections back for superusers,
-- so you can still get in and look when the service has taken all the others.
\getenv password SHIPPING_PASSWORD
CREATE ROLE shipping LOGIN PASSWORD :'password';

CREATE TABLE labels (order_id text PRIMARY KEY, pod text NOT NULL, times int NOT NULL DEFAULT 1);
GRANT SELECT, INSERT, UPDATE ON labels TO shipping;

-- Ordering lives in the same database. In this lab it does nothing but log in, and see whether it still can.
CREATE ROLE ordering LOGIN;
