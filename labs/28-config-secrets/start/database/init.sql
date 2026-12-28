-- Runs once, when the database is created. A real system does this with migrations (Lab 26).

-- Rights belong to a group that cannot log in. Accounts come and go, the group stays.
CREATE ROLE ordering_app NOLOGIN;
CREATE ROLE catalog_app NOLOGIN;

CREATE SCHEMA ordering;
CREATE TABLE ordering.orders (id uuid PRIMARY KEY, product text NOT NULL, email text NOT NULL, created timestamptz NOT NULL DEFAULT now());
GRANT USAGE ON SCHEMA ordering TO ordering_app;
GRANT SELECT, INSERT ON ordering.orders TO ordering_app;

CREATE SCHEMA catalog;
CREATE TABLE catalog.products (name text PRIMARY KEY, price integer NOT NULL);
INSERT INTO catalog.products VALUES ('coffee mug', 129000), ('tea cup', 89000);
GRANT USAGE ON SCHEMA catalog TO catalog_app;
GRANT SELECT ON catalog.products TO catalog_app;

-- OpenBao makes the accounts. It may hand out the two groups and end sessions, and it is no superuser.
CREATE ROLE openbao LOGIN CREATEROLE PASSWORD 'only-until-the-first-rotation';
GRANT ordering_app, catalog_app TO openbao WITH ADMIN OPTION, INHERIT FALSE, SET FALSE;
GRANT pg_signal_backend TO openbao;

-- The account of the ticket: eight services share it, and it may do everything. lab.ps1 opens it only for services that still use it.
CREATE ROLE shop SUPERUSER NOLOGIN;
