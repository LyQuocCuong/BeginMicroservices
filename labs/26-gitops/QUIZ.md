# Lab 26 — Quiz (30 questions)

> Take it **after** finishing the lab and reading the 📚 links. Open it in **Markdown preview** so the answers stay hidden.
> **Part A** (18 questions): lab knowledge · **Part B** (12 questions): from the 📚 links, each with its source.
> Scoring: **≥ 25/30** pass · 20–24: reread what you missed · < 20: redo the lab.

## Part A — Lab knowledge

**A1.** What is configuration drift?

A) Staging receives a new release earlier than production does  
B) The cluster no longer matches what was declared for it  
C) Two services use two different versions of one library  
D) A pod moves to another node when its own node is drained  

<details><summary>Answer</summary>

**B.** Somebody changes the cluster by hand, and the files no longer describe what is running. A one-time command cannot notice it.
</details>

**A2.** In a pull-based setup, what does the pipeline do at the end of a build?

A) It calls the API of Argo CD with an administrator token  
B) It restarts the pods so that they pull the newest image  
C) It writes the new image tag to the deploy repository  
D) It runs `helm upgrade` against the staging cluster only  

<details><summary>Answer</summary>

**C.** The pipeline has no access to the cluster. Its last step is a commit; Argo CD does the rest.
</details>

**A3.** The lab renames a column in one release, and the migration runs after the new pods are up. Who gets errors?

A) Customers whose request reaches an old pod  
B) Everybody, from the first new pod to the last  
C) Nobody, as readiness keeps the new pods out  
D) Customers whose request reaches a new pod  

<details><summary>Answer</summary>

**D.** The new code uses a column that does not exist yet. Readiness only asks `SELECT 1`, so it stays green. 17.1% of the customers failed.
</details>

**A4.** The same rename, but now as a `PreSync` job. What was measured?

A) Fewer errors: only the orders written during the migration fail  
B) The sync fails, since a column in use cannot be renamed at all  
C) No errors: the schema is ready before the first new pod starts  
D) More errors: the old pods lose their column while they still serve  

<details><summary>Answer</summary>

**D.** 30.3% instead of 17.1%. The right order is necessary, but not sufficient; old and new code still share one schema.
</details>

**A5.** After the rename, `git revert` brings the old image back. What does Argo CD show?

A) Synced and Healthy, while every new order fails  
B) OutOfSync, as the schema differs from the one in Git  
C) Degraded, as the old pods crash when they start  
D) Progressing, until somebody repairs the database  

<details><summary>Answer</summary>

**A.** Argo CD compares configuration and looks at pods. It knows nothing about your schema. 69% of the customers failed during the measurement.
</details>

**A6.** Which rule makes it safe to roll the code back by one release?

A) Every migration runs in one transaction together with the rollout  
B) Every release takes a backup of the database before the job starts  
C) Every migration has a "down" script that was tested on staging first  
D) Every release works with the schema just before and just after its own  

<details><summary>Answer</summary>

**D.** Then the schema can stay where it is when the code goes back.
</details>

**A7.** What does the code of release 2.0, the "expand" step, do?

A) Writes both columns, and reads only the new one from the start  
B) Writes the old column only, while a trigger fills in the new one  
C) Writes both columns, and reads the new one or else the old one  
D) Writes the new column only, and reads the old one or else the new one  

<details><summary>Answer</summary>

**C.** 1.0 still writes only `phone`, and may have to read what 2.0 wrote. `COALESCE(contact, phone)` covers both.
</details>

**A8.** Why is dropping the old column a release of its own (4.0)?

A) The backfill needs a day before the column may be touched again  
B) The pods of 2.0 write it, and are still running while 3.0 rolls out  
C) PostgreSQL cannot drop a column in the release that adds another  
D) Argo CD allows only one migration for each commit in the repository  

<details><summary>Answer</summary>

**B.** A migration runs while the pods of the release before are still serving. So 3.0 stops using the column, and only 4.0 drops it.
</details>

**A9.** Why does the migration set `lock_timeout = '3s'`?

A) `ALTER TABLE` can corrupt the table when it runs longer than that  
B) The advisory lock would otherwise be released before the job ends  
C) While `ALTER TABLE` waits for its lock, new queries queue up behind it  
D) Argo CD stops a hook that has printed nothing for three seconds  

<details><summary>Answer</summary>

**C.** One long report can block the whole shop, although the change itself takes a millisecond. Give up and try again.
</details>

**A10.** The first version of the migrator forgot to release its advisory lock. Why did a second run hang?

A) The lock is bound to the table, and the table was still in use  
B) The connection went back to the pool, and its session stayed open  
C) The transaction was committed without its lock being given back  
D) PostgreSQL keeps advisory locks until the server is restarted  

<details><summary>Answer</summary>

**B.** A session-level lock lives as long as the session, and `Dispose` only returns the connection to the pool.
</details>

**A11.** With `selfHeal` on, somebody runs `kubectl set env deployment/catalog HOTFIX=1`. What happens?

A) The sync fails, as the live object has an unknown field in it  
B) Nothing: the variable stays, and the app is reported as Synced  
C) The variable is removed at the next comparison, seconds later  
D) The app is OutOfSync until somebody presses Sync by hand  

<details><summary>Answer</summary>

**B.** Only declared fields are compared. Additions by hand need access control, not GitOps.
</details>

**A12.** Scaling by hand was undone after about 1 second at first, but a later change took 42 seconds. Why?

A) Argo CD waits longer after each self-heal in a row  
B) The controller compares each app only once a minute  
C) A deleted Service takes longer to create than a pod  
D) The first changes had been announced by a webhook  

<details><summary>Answer</summary>

**A.** Exponential backoff: 2 seconds, times 3, at most 300. It keeps two controllers from fighting over a field without end.
</details>

**A13.** Why does each service have a `version.yaml` next to its `values.yaml`?

A) The schema of the chart cannot check a tag in the same file as the rest  
B) Argo CD rebuilds an application only when a file of that name changes  
C) The pipeline writes one and people write the other, so they never collide  
D) Helm accepts an image tag only from the last of several value files  

<details><summary>Answer</summary>

**C.** No merge conflicts, and reverting a release does not revert somebody's configuration change.
</details>

**A14.** What does `values.schema.json` give you?

A) A misspelled setting stops the release instead of being ignored  
B) Argo CD can compare the values of staging with those of production  
C) Helm fills in defaults for every setting that has been left out  
D) Secrets in value files are detected before they are committed  

<details><summary>Answer</summary>

**A.** Without a schema, `replica: 5` renders happily and changes nothing.
</details>

**A15.** The PVC is removed from Git, with `prune: true` and no annotation. The orders can still be read. Why?

A) PostgreSQL has loaded the whole table into its memory by then  
B) Pruning skips each object that has data in it, with a warning  
C) The disk is only marked for deletion while a pod is using it  
D) Argo CD keeps a copy of everything it prunes for some minutes  

<details><summary>Answer</summary>

**C.** It is `Terminating`. At the next restart of the pod the disk is really gone, and `git revert` creates a new, empty one.
</details>

**A16.** A migration has a syntax error. What did the customers in the lab notice?

A) Nothing: the sync stopped before the pods were touched  
B) Errors in the new pods, while the old ones went on working  
C) Slower answers, as the failed job kept a lock on the table  
D) Errors for about 30 seconds, until Argo CD rolled back  

<details><summary>Answer</summary>

**A.** A failed `PreSync` hook ends the sync. The transaction was rolled back as well, so the schema was untouched.
</details>

**A17.** How does a release get from staging to production in this lab?

A) Argo CD copies the pods once staging has been healthy for a day  
B) The tag is copied; the image that was tried in staging is used  
C) The image is built again from the same commit for production  
D) The staging branch is merged into the branch for production  

<details><summary>Answer</summary>

**B.** A second build is a second artifact that nobody has tested. The promotion is a one-line commit.
</details>

**A18.** When is GitOps with Argo CD more than you need?

A) Services with a database, since Argo CD cannot run a migration for them  
B) Audited systems, as a Git history is not accepted as a record of changes  
C) With one cluster and one team, where only the pipeline may write  
D) Many clusters, where every one of them would need its own copy of the tool  

<details><summary>Answer</summary>

**C.** Argo CD is one more production system to look after. It pays off with many clusters, many teams, or auditors.
</details>

## Part B — From the 📚 links

**B1.** (Argo CD, Automated sync) `automated: {}` is set and nothing else. A resource is removed from Git. What happens to it?

A) It is deleted at the next sync, after three minutes at most  
B) It stays in the cluster; automatic pruning is off by default  
C) It stays for as long as other resources in the app refer to it  
D) It is deleted, but only after a confirmation in the web UI  

<details><summary>Answer</summary>

**B.** Pruning is off as a safety mechanism, and so is self-healing.
</details>

**B2.** (Argo CD, Automated sync) How often does Argo CD look for new commits without a webhook, by default?

A) Every 10 minutes, unless an app is out of sync  
B) Every 30 seconds, for each repository in turn  
C) Every 5 seconds, the same as the self-heal timeout  
D) Every 120 seconds, plus up to 60 seconds of jitter  

<details><summary>Answer</summary>

**D.** `timeout.reconciliation` is 120s with a jitter of 60s, so three minutes at most.
</details>

**B3.** (Argo CD, Automated sync) What is said about the rollback feature?

A) It cannot be used on an application with automated sync  
B) It also restores volumes when a snapshot class is set  
C) It reverts the last commit in Git and then syncs again  
D) It is limited to the ten most recent syncs of an app  

<details><summary>Answer</summary>

**A.** With automated sync, Git decides. So the way back is a commit.
</details>

**B4.** (Argo CD, Sync phases and waves) In which order are resources applied?

A) By phase, then by wave, then by kind  
B) By wave, then by phase, then by name  
C) By phase, then by kind, then by wave  
D) By kind, then by phase, then by wave  

<details><summary>Answer</summary>

**A.** The phase comes first; inside a phase, lower waves go first; then the kind, for example namespaces first.
</details>

**B5.** (Argo CD, Sync phases and waves) Why should a hook job not set `ttlSecondsAfterFinished`?

A) Argo CD rejects jobs with fields that it does not know about  
B) Kubernetes may delete it before Argo CD has read how it ended  
C) The setting removes the logs, which are needed for the health check  
D) The job would be started again as soon as it has been deleted  

<details><summary>Answer</summary>

**B.** The sync could then wait for a hook that no longer exists. Use the hook delete policy.
</details>

**B6.** (Argo CD, Sync options) A resource with `Prune=false` has been removed from Git. How does the app look?

A) Synced, as the resource is now ignored completely  
B) Unknown, until the annotation has been taken away  
C) Degraded, as the resource no longer has an owner  
D) OutOfSync, as Argo CD still expects it to be pruned  

<details><summary>Answer</summary>

**D.** The status tells you that something is left over. In the lab it was OutOfSync and Healthy.
</details>

**B7.** (Argo CD, Best practices) Which problem does a separate configuration repository prevent?

A) A chart that renders differently when Helm gets a new version  
B) A cluster that cannot be rebuilt when the registry is offline  
C) Two applications that are deployed to one namespace by accident  
D) A pipeline that commits a manifest and so triggers itself, forever  

<details><summary>Answer</summary>

**D.** Other reasons there: a cleaner audit log, and different people with write access.
</details>

**B8.** (Argo CD, Diffing) Which chart is OutOfSync again right after each sync?

A) One that calls a function like `randAlphaNum` in a template  
B) One that has more than one values file for an environment  
C) One that deploys a Job next to its Deployment and Service  
D) One that is stored in Git instead of a chart repository  

<details><summary>Answer</summary>

**A.** Each `helm template` gives a different result, so the live state never matches.
</details>

**B9.** (Argo CD, Cluster bootstrapping) What is the warning about "app of apps"?

A) A parent application cannot be synced automatically by Argo CD  
B) It works only when all of the children are Helm charts, too  
C) Child applications are lost when their parent is out of sync  
D) Who can push to the parent's repository has admin-level power  

<details><summary>Answer</summary>

**D.** Applications can name any project. So only admins may push there, and pull requests need a look at the `project` field.
</details>

**B10.** (Helm, Chart hooks) What does Helm do when a hook is a Job?

A) It waits until the Job has completed, and fails the release if it fails  
B) It waits until the pod of the Job is running, and then goes on  
C) It starts the Job after the release, when all pods are ready  
D) It starts the Job and goes on, and reports the result in the notes  

<details><summary>Answer</summary>

**A.** For Jobs and Pods it is a blocking operation. Other kinds count as ready as soon as they are loaded.
</details>

**B11.** (Fowler, Parallel change) What is the risk if you never finish the contract phase?

A) The supplier can no longer be deployed without a downtime  
B) You may be worse off than when you started  
C) The clients go back to the old version without telling you  
D) The new version has to be tested again after every release  

<details><summary>Answer</summary>

**B.** Two versions have to be supported, and nobody knows which one is the new one. It takes discipline to finish.
</details>

**B12.** (PostgreSQL, ALTER TABLE) `ADD COLUMN` with a constant default on a table with a billion rows. What happens?

A) It is slow: every row has to be written with the new value  
B) It is fast, but old rows give NULL until they are updated  
C) It is very fast: the default is kept in the table's metadata  
D) It is rejected, as a default needs an empty table to begin with  

<details><summary>Answer</summary>

**C.** The table is rewritten only for a volatile default such as `clock_timestamp()`, and a few other cases.
</details>
