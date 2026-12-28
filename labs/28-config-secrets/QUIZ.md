# Lab 28 — Quiz (30 questions)

> Take it **after** finishing the lab and reading the 📚 links. Open it in **Markdown preview** so the answers stay hidden.
> **Part A** (18 questions): lab knowledge · **Part B** (12 questions): from the 📚 links, each with its source.
> Scoring: **≥ 25/30** pass · 20–24: reread what you missed · < 20: redo the lab.

## Part A — Lab knowledge

**A1.** The password of a database account is changed. What happens to connections that are already open?

A) They are closed by PostgreSQL within the next few seconds  
B) They keep working, as the password is only asked for at login  
C) They fail with `28P01` as soon as the next query arrives  
D) They keep working, but only until their next transaction  

<details><summary>Answer</summary>

**B.** That is why everything looks fine at first. The pool lives on, and the errors come later.
</details>

**A2.** In `by-hand` the password changes at second 10. When do customers see errors?

A) As soon as the readiness probe has failed three times  
B) Never, since both pods hold enough open connections  
C) When a crowd arrives and the pool needs more connections  
D) Right at second 10, and for as long as the test runs  

<details><summary>Answer</summary>

**C.** 20 seconds without any error, then 291 failed requests in the crowd. By that time nobody thinks of the password any more.
</details>

**A3.** Why did the readiness probe stay green after the password change?

A) It is only asked while the pod is starting up  
B) It used a connection that was already open in the pool  
C) It uses an account of its own with another password  
D) It only checks that the process answers over HTTP  

<details><summary>Answer</summary>

**B.** `SELECT 1` over an old connection says nothing about new ones. Test a new password with a new connection.
</details>

**A4.** What protects a password in a Kubernetes Secret on the disk of a default cluster?

A) A hash, so the clear text cannot be found  
B) The TLS certificate of the API server  
C) Nothing: base64 can be read by everybody  
D) An encryption key that each node creates  

<details><summary>Answer</summary>

**C.** `lab.ps1 peek` reads it straight from etcd. Encryption at rest has to be switched on.
</details>

**A5.** Which of these belongs into a secret store and not into a ConfigMap?

A) The log level of the service on production  
B) The name of the server on which the database runs  
C) The largest number of connections in the pool  
D) The key that signs the tokens of the customers  

<details><summary>Answer</summary>

**D.** If it leaks and you have to change it at once, it is a secret. The rest is configuration and changes with a release.
</details>

**A6.** Why does the service build a new connection pool for the new account?

A) A pool cannot hold connections for more than 2 minutes  
B) Npgsql does not allow two passwords in one process  
C) PostgreSQL refuses two accounts from the same address  
D) A connection keeps the user with which it was opened  

<details><summary>Answer</summary>

**D.** Changing the string does not change open connections. New work gets the new pool, the old one is closed after a pause.
</details>

**A7.** Why does `RotatingDatabase` wait 10 seconds before it closes the old pool?

A) OpenBao needs this time until it has created the account  
B) PostgreSQL only closes a connection after 10 idle seconds  
C) The new pool has to be filled with connections before that  
D) Somebody may just have taken it and be about to use it  

<details><summary>Answer</summary>

**D.** Without the pause, a request that holds the old pool gets an `ObjectDisposedException`.
</details>

**A8.** The new account does not work. What does the service do?

A) It asks OpenBao for another account with its own token  
B) It switches anyway, because the old account will end soon  
C) It keeps the old account, writes a warning and tries again  
D) It stops, so that Kubernetes starts it with a clean state  

<details><summary>Answer</summary>

**C.** It opens a connection with the new account first. A broken account must not reach the customers.
</details>

**A9.** Why are name and password in one file, `account.json`?

A) One file is copied into the pod faster than two of them are  
B) With two files a new name could be read with an old password  
C) OpenBao can only return its answers in the JSON format  
D) Kubernetes allows only one single file in a mounted Secret  

<details><summary>Answer</summary>

**B.** Between two reads the kubelet may exchange the folder. One file is either old or new.
</details>

**A10.** The account lives for 2 minutes, but `refreshInterval` is 5 minutes. What happens?

A) It works for 2 minutes, then every order fails until the next refresh  
B) It fails at once, because OpenBao rejects such an interval  
C) It works, because External Secrets renews the account in the meantime  
D) It works, but each refresh costs a restart of the pods  

<details><summary>Answer</summary>

**A.** Two numbers in two files that do not know each other. A test reads both.
</details>

**A11.** Which rule for the life of the account does the lab use?

A) Exactly as long as the interval between refreshes  
B) Longer than two refreshes plus the time to spread  
C) Shorter than the interval, so that thieves lose  
D) As long as the longest request of a customer  

<details><summary>Answer</summary>

**B.** So one failed refresh does no harm. The time to spread is kubelet, reading the file and the pause of the old pool.
</details>

**A12.** What does `VALID UNTIL` add, if OpenBao drops the account anyway?

A) The database closes all open connections at exactly this time  
B) The account can be used again after it has been dropped  
C) OpenBao can extend the account without asking the database  
D) The database ends the account by itself, even if OpenBao is down  

<details><summary>Answer</summary>

**D.** It is only checked at login, so open connections live on. But a stolen account does not outlive an outage of OpenBao.
</details>

**A13.** OpenBao drops an account with a plain `DROP ROLE`. A thief is connected at that moment. What did the lab see?

A) The session ends at once with an error of the server  
B) `DROP ROLE` is refused as long as somebody is connected  
C) The session stays open, but loses the rights of the group  
D) The session goes on and may still read all the orders  

<details><summary>Answer</summary>

**C.** `permission denied for schema ordering`, but `SELECT 1` still works. `pg_terminate_backend` throws the thief out.
</details>

**A14.** In the first version of "calm", 190 orders failed although every pod already had a new account. Why?

A) External Secrets had written the old account a second time  
B) The crowd needed more connections than the database allows  
C) The pods had gone back to the leaked account in the meantime  
D) `revoke -prefix` also hit the account that had just been issued  

<details><summary>Answer</summary>

**D.** Write down the leases first, issue the new account, then revoke exactly those on the list.
</details>

**A15.** OpenBao is sealed for 3 minutes, and all accounts expire. What do the customers notice at first?

A) Nothing, as long as the open connections are enough  
B) Every request fails as soon as the accounts expire  
C) Every second request fails, as one pod is restarted  
D) Orders fail, but the products can still be read  

<details><summary>Answer</summary>

**A.** The problem is hidden until the crowd comes. Watch the time that is left for the account, not the errors.
</details>

**A16.** OpenBao comes back after the outage. Why does it get worse for a while?

A) It changes the password of its own account on every start  
B) It has lost all its roles, and they have to be created again  
C) It answers all the waiting requests of the pods at once  
D) It drops the expired accounts before the services have new ones  

<details><summary>Answer</summary>

**D.** And External Secrets waits longer and longer between attempts: 139 seconds here. Push it with `force-sync`.
</details>

**A17.** How does External Secrets prove to OpenBao that it may have the account of Ordering?

A) With a service account token that Kubernetes confirms  
B) With the IP address of the pod in which it is running  
C) With the root token that was created at installation  
D) With a password from a Secret in the same namespace  

<details><summary>Answer</summary>

**A.** So there is no "first secret". The platform vouches for the identity.
</details>

**A18.** When is all of this not needed?

A) If the database accepts a managed identity instead of a password  
B) If the password is long enough and is changed every quarter  
C) If the Secret is only used by one namespace of the cluster  
D) If the services run with more than one replica each  

<details><summary>Answer</summary>

**A.** No password, nothing to rotate. On Azure with Entra ID this is the first choice.
</details>

## Part B — From the 📚 links

**B1.** According to Kubernetes, what does the right to `list` Secrets include?

A) Reading their labels and size  
B) Reading their contents  
C) Creating new ones with those names  
D) Only seeing their names  

<details><summary>Answer</summary>

**B.** So `list` is as strong as `get`. [Good practices for Secrets](https://kubernetes.io/docs/concepts/security/secrets-good-practices/)
</details>

**B2.** Somebody may create pods in a namespace, but may not read Secrets there. What does Kubernetes say?

A) The pod will not start, since its creator lacks the right  
B) The pod starts, and the audit log blocks access to the file  
C) A pod of theirs can use the Secret, and so show it to them  
D) The Secret appears in the pod, but its values are hidden  

<details><summary>Answer</summary>

**C.** The right to create pods includes the Secrets of the namespace. Separate namespaces help. [Good practices for Secrets](https://kubernetes.io/docs/concepts/security/secrets-good-practices/)
</details>

**B3.** A Secret is mounted with `subPath`, and then it is updated. What does the container see?

A) The old value  
B) Both values in two files  
C) An empty file until it restarts  
D) The new value after about a minute  

<details><summary>Answer</summary>

**A.** Automatic updates do not reach a `subPath` mount. [Secrets](https://kubernetes.io/docs/concepts/configuration/secret/)
</details>

**B4.** In an encryption configuration, `identity` is the first provider in the list. What does that mean?

A) The cloud provider holds the key  
B) New data is written without encryption  
C) Data is encrypted with the key of the user  
D) Data can only be read by its creator  

<details><summary>Answer</summary>

**B.** The first provider writes, and `identity` does not encrypt. [Encrypting data at rest](https://kubernetes.io/docs/tasks/administer-cluster/encrypt-data/)
</details>

**B5.** An OpenBao token is revoked. What happens to the leases that were created with it?

A) They can no longer be listed  
B) They are revoked as well  
C) They run until their own end  
D) They move to the parent token  

<details><summary>Answer</summary>

**B.** So the token must live longer than the account it has fetched. [Lease](https://openbao.org/docs/concepts/lease/)
</details>

**B6.** What is a static role in the database engine of OpenBao?

A) A new user for every request, but always with the same password  
B) A user that OpenBao only reads and whose password never changes  
C) A fixed database user whose password OpenBao changes regularly  
D) A role whose rights in the database can never be changed again  

<details><summary>Answer</summary>

**C.** One user, one password: old and new are never valid together. [Databases](https://openbao.org/docs/secrets/databases/)
</details>

**B7.** What happens after `rotate-root` on a database connection?

A) Nobody but OpenBao knows the password of that user  
B) OpenBao gets a new root token and an unseal key  
C) The superuser of the database is locked for good  
D) All users that OpenBao has created are dropped  

<details><summary>Answer</summary>

**A.** That is why the user should be made only for OpenBao. [Databases](https://openbao.org/docs/secrets/databases/)
</details>

**B8.** In which state does an OpenBao server start?

A) Read-only, until a leader has been elected  
B) In the state that it had before it stopped  
C) Open, but only for the root token  
D) Sealed: it cannot read its own data yet  

<details><summary>Answer</summary>

**D.** After a restart somebody, or auto-unseal, has to provide the key. [Seal](https://openbao.org/docs/concepts/seal/)
</details>

**B9.** What does `refreshPolicy: CreatedOnce` of an ExternalSecret do?

A) It fetches the secret once and does not follow later changes  
B) It fetches the secret again when the ExternalSecret changes  
C) It creates the target once per pod that mounts the secret  
D) It deletes the source after the first successful copy  

<details><summary>Answer</summary>

**A.** For rotation you need `Periodic`, the default, with a `refreshInterval`. [ExternalSecret](https://external-secrets.io/latest/api/externalsecret/)
</details>

**B10.** When does Npgsql call a function given to `UsePasswordProvider`?

A) Whenever it opens a new physical connection  
B) Once, while the data source is being built  
C) After the server has refused the old password  
D) Before every command that is sent to the server  

<details><summary>Answer</summary>

**A.** It replaces the password, not the name of the user, so it fits tokens. [Npgsql security](https://www.npgsql.org/doc/security.html)
</details>

**B11.** How does the Azure tutorial rotate a storage key without an interruption?

A) It renews both keys at once and restarts all of the clients  
B) It gives both keys the same value for the time of the change  
C) It renews the key that is not in use and publishes that one  
D) It stops write access until every client has read the new key  

<details><summary>Answer</summary>

**C.** Two keys that take turns: the application has a whole cycle to pick up the new one. [Dual credentials](https://learn.microsoft.com/en-us/azure/key-vault/secrets/tutorial-rotation-dual)
</details>

**B12.** What does OWASP name as the first step of containment after a leak?

A) Find out who has published the secret  
B) Revoke the exposed secret at once  
C) Rewrite the history of the repository  
D) Tell the customers about the incident  

<details><summary>Answer</summary>

**B.** Then rotate, then remove it from the exposed system. [Secrets Management Cheat Sheet](https://cheatsheetseries.owasp.org/cheatsheets/Secrets_Management_Cheat_Sheet.html)
</details>
