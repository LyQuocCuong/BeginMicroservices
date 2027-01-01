-- One database per service, and only its own service gets in (Labs 02, 28). Runs once, on an empty server: in the AppHost and in the cluster.
-- The role "ordering" owns the database "ordering" and cannot sign in. Two accounts can, and they work in its name: while one of them is in
-- use, the other one gets a new password, the service moves over, and the first one is closed. So a password changes without a gap.
SELECT format('CREATE ROLE %I NOLOGIN', service),
       format('CREATE ROLE %I NOLOGIN IN ROLE %I', service || '_a', service),
       format('CREATE ROLE %I NOLOGIN IN ROLE %I', service || '_b', service),
       -- What one account creates, the other one must be able to change. So both create everything as the owner.
       format('ALTER ROLE %I SET role = %L', service || '_a', service),
       format('ALTER ROLE %I SET role = %L', service || '_b', service),
       format('CREATE DATABASE %I OWNER %I', service, service),
       format('REVOKE ALL ON DATABASE %I FROM PUBLIC', service)          -- without this, every account may connect to every database
FROM unnest(ARRAY['catalog', 'inventory', 'ordering', 'payment', 'notification']) AS service
\gexec
REVOKE ALL ON DATABASE postgres, template1 FROM PUBLIC;
