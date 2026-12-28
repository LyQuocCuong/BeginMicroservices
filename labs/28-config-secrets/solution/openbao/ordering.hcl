# A service can ask for its own account, and for nothing else.
path "database/creds/ordering" { capabilities = ["read"] }
