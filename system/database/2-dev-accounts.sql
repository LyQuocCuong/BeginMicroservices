-- For the AppHost on a laptop only: passwords everybody may know. In the cluster, shop.ps1 makes them up and nobody has to know them.
SELECT format('ALTER ROLE %I LOGIN PASSWORD %L', service || '_a', service || '-dev-secret')
FROM unnest(ARRAY['catalog', 'inventory', 'ordering', 'payment', 'notification']) AS service
\gexec
