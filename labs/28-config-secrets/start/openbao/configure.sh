# Runs inside of the OpenBao pod, with this folder as the working directory. It can run again and again.
set -e
bao secrets list | grep -q '^database/' || bao secrets enable database
bao auth list | grep -q '^kubernetes/' || bao auth enable kubernetes
bao write auth/kubernetes/config kubernetes_host=https://kubernetes.default.svc

# After "rotate-root" nobody but OpenBao knows this password. So the connection is only configured once.
if ! bao read database/config/shop >/dev/null 2>&1; then
  bao write database/config/shop plugin_name=postgresql-database-plugin allowed_roles=ordering,catalog \
    connection_url='postgresql://{{username}}:{{password}}@postgres.shop:5432/shop' \
    username=openbao password=only-until-the-first-rotation password_authentication=scram-sha-256
  bao write -force database/rotate-root/shop
fi

# TODO Lab 28 (3b): create-*.sql gives too many rights, and the account outlives OpenBao if that is out of order.
# TODO Lab 28 (3c): drop-account.sql leaves a thief alone who is already connected.
for service in ordering catalog; do
  # The account lives for 2 minutes. In real life: an hour. It has to be longer than everything that happens between two refreshes.
  bao write database/roles/$service db_name=shop default_ttl=2m max_ttl=2m \
    creation_statements=@create-$service.sql revocation_statements=@drop-account.sql
  bao policy write $service $service.hcl
  # Who is asking? Kubernetes confirms the service account. When the token ends, its database accounts end too, so it must live longer than they do.
  bao write auth/kubernetes/role/$service bound_service_account_names=$service bound_service_account_namespaces=shop \
    token_policies=$service token_no_default_policy=true token_ttl=10m token_max_ttl=10m
done
