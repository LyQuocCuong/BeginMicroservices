# Lab 27 — Quiz (30 questions)

> Take it **after** finishing the lab and reading the 📚 links. Open it in **Markdown preview** so the answers stay hidden.
> **Part A** (18 questions): lab knowledge · **Part B** (12 questions): from the 📚 links, each with its source.
> Scoring: **≥ 25/30** pass · 20–24: reread what you missed · < 20: redo the lab.

## Part A — Lab knowledge

**A1.** Two pods ask for the image `catalog:latest`. What do you know about the code they run?

A) They run the code of the pod that was started first of all  
B) Nothing certain: the tag may have moved between their starts  
C) They run the same code, as both of them use the same tag  
D) They run the newest code, since the tag is always pulled  

<details><summary>Answer</summary>

**B.** `lab.ps1 latest` shows two digests under one tag. A tag is a label that everybody with push rights can move.
</details>

**A2.** Which field of a pod tells you what is really running?

A) `spec.containers[].image`  
B) `metadata.labels["version"]`  
C) `spec.containers[].imagePullPolicy`  
D) `status.containerStatuses[].imageID`  

<details><summary>Answer</summary>

**D.** The spec holds what somebody asked for. The `imageID` holds the digest that the node has started.
</details>

**A3.** What does provenance add to a signature?

A) The list of all the packages inside of the image  
B) Where and from which source the image was built  
C) A second key, in case the first one has been lost  
D) Proof that no known vulnerability is in the image  

<details><summary>Answer</summary>

**B.** A signature says who vouches for these bytes. Provenance names the commit, the branch and the builder.
</details>

**A4.** You change `ShopFlow.Contracts`, a library without a Dockerfile entry of its own. What has to be built?

A) Every service that references it, also through another project  
B) Only the services that have changed in the same commit as the library  
C) Only the library itself, as no service folder has changed  
D) Nothing, until a service raises the version of the library  

<details><summary>Answer</summary>

**A.** The pipeline follows the `ProjectReference` graph. By folder only, the fix would silently reach nobody.
</details>

**A5.** Why does the pipeline compare with the commit of the running release, and not with `HEAD~1`?

A) The running release always has the same commit in every service  
B) Comparing two neighbouring commits takes longer than comparing distant ones  
C) An earlier run may have failed, and its change would be forgotten  
D) `HEAD~1` cannot be read in a repository with only one branch  

<details><summary>Answer</summary>

**C.** Push a fix, the run fails, then push a README change: `HEAD~1` sees only the README. The fix is lost without an error.
</details>

**A6.** `src/Directory.Packages.props` changes. It belongs to no project. What does the pipeline do?

A) It stops with an error until somebody names the services  
B) It builds nothing, as no project folder contains the file  
C) It builds only the services which were released last week  
D) It builds all services, as it cannot rule any of them out  

<details><summary>Answer</summary>

**D.** When unsure, build. A build too many costs minutes; a build too few costs a fix that never arrives.
</details>

**A7.** Why does the lab sign `image@sha256:…` and not `image:tag`?

A) A signature on a tag expires as soon as the tag is deleted  
B) Cosign refuses to sign an image that has more than one tag  
C) The tag may point to another image by the time of the signature  
D) Kyverno can only read a signature if the pod uses a digest  

<details><summary>Answer</summary>

**C.** Between push and signature somebody can move the tag. Then you would vouch for bytes that you have never seen.
</details>

**A8.** The scan runs after the push, but before the signature. What happens to an image with a critical vulnerability?

A) It is deleted from the registry by the scanner at once  
B) It runs, but with a warning in the events of the pod  
C) It stays in the registry, and the cluster refuses it  
D) It is signed, and the SBOM lists the vulnerability  

<details><summary>Answer</summary>

**C.** No signature, no pod. The place of an image says nothing; the proof does.
</details>

**A9.** The policy has `glob: "registry.localhost:5000/*"`. Somebody deploys `grafana/k6` from Docker Hub. What happens?

A) It runs: the policy never looks at images from elsewhere  
B) It is refused, as only the own registry has been allowed  
C) It is refused, as Docker Hub images carry no signature  
D) It runs, but only when the pod has no init container  

<details><summary>Answer</summary>

**A.** The glob says which images are checked, not which ones are allowed. `*` checks everything.
</details>

**A10.** `start/` only gets `Deny` instead of `Audit`. Which attack is stopped by that?

A) An image from another registry, without any signature  
B) An image signed with a key of one's own  
C) An unsigned image that hides in an init container  
D) An image of an unreviewed branch, signed by the pipeline  

<details><summary>Answer</summary>

**B.** Three of the five ways stay open. "The policy is on" is not the same as "the policy covers it".
</details>

**A11.** Kyverno cannot be reached, and the policy has `failurePolicy: Fail`. What happens to the shop?

A) Running pods stay, but no new pod can start  
B) New pods start, and are checked afterwards  
C) All pods stop until Kyverno answers again  
D) Only pods with a signed image can be started  

<details><summary>Answer</summary>

**A.** The API server cannot ask, so it refuses, even good images. A crashed pod is not replaced either.
</details>

**A12.** Somebody scales Kyverno to zero replicas. The policy still says `Fail`. What did the lab measure?

A) Unsigned images were accepted, since the policy was deleted  
B) Unsigned images were refused, exactly as the policy demands  
C) Unsigned images waited as `Pending` until Kyverno came back  
D) Unsigned images were accepted: Kyverno had removed its webhooks  

<details><summary>Answer</summary>

**D.** On a clean shutdown it takes its webhook configurations away. Without a webhook there is nobody to ask, so watch their number.
</details>

**A13.** Why does the pipeline build from `git archive` and not from the working folder?

A) The image gets smaller, because Git compresses the files  
B) Files that were never committed cannot get into the image  
C) The build cache only works with files that come from Git  
D) Docker cannot read a folder that contains a `.git` folder  

<details><summary>Answer</summary>

**B.** Provenance says "commit X". That is only true if nothing else was in the build context.
</details>

**A14.** A workflow has `run: git commit -m "${{ github.event.head_commit.message }}"`. What is the danger?

A) The new commit starts the same workflow over and over again  
B) The commit message may be too long for the shell of the runner  
C) The message is published in the public log of the repository  
D) A commit message with quotes can run commands in the pipeline  

<details><summary>Answer</summary>

**D.** The text is pasted into the script before the shell sees it. Pass it as an environment variable.
</details>

**A15.** Why is an action written as `uses: actions/checkout@3d3c42e…` with 40 characters?

A) GitHub loads an action faster by commit than by tag  
B) A tag can be moved to other code, a commit cannot  
C) Tags of actions are deleted after a certain time  
D) Only a commit may be used together with OIDC login  

<details><summary>Answer</summary>

**B.** In 2025 and 2026 attackers moved dozens of existing tags to malicious commits. Workflows pinned to a commit were not affected.
</details>

**A16.** Why does the ADR reject keyless signing with the public Sigstore instance here?

A) The names of the private repository and workflow would become public  
B) The key would have to be stored as a secret on every runner  
C) A keyless signature becomes worthless when its certificate expires  
D) Keyless signatures cannot be verified by Kyverno in a cluster  

<details><summary>Answer</summary>

**A.** The log is public and append-only. For open source that is a benefit, for a private repository it has to be weighed.
</details>

**A17.** Which SLSA Build level does this lab honestly reach?

A) L2: the provenance has a valid signature  
B) L1: the build itself writes the provenance  
C) L0: the builder runs on a normal laptop  
D) L3: the cluster refuses what is not signed  

<details><summary>Answer</summary>

**B.** For L2 the build platform has to generate and sign it, not a step of your own build. An enforcing cluster does not change the level.
</details>

**A18.** A vulnerability in a package becomes known this morning. What is the quickest way to find the affected services?

A) Ask each team to check its dependencies  
B) Rebuild all services with a new scanner  
C) Read the project files on the main branch  
D) Search the SBOMs of the running images  

<details><summary>Answer</summary>

**D.** `lab.ps1 find` needs about 2 seconds. The project files describe the next release, not necessarily the running one.
</details>

## Part B — From the 📚 links

**B1.** What does SLSA Build L1 protect against?

A) Tampering during the build by people inside of the company  
B) Tampering after the build, thanks to a digital signature  
C) Mistakes, more than attacks: its provenance is easy to forge  
D) Vulnerable dependencies which the producer has not updated  

<details><summary>Answer</summary>

**C.** L1 only needs provenance to exist. L2 adds signed provenance of a hosted platform. [SLSA Build track](https://slsa.dev/spec/v1.2/build-track-basics)
</details>

**B2.** What does SLSA Build L3 add to L2?

A) The provenance is signed for the first time at this level  
B) Build steps cannot reach the secret that signs the provenance  
C) All dependencies must themselves have reached level three  
D) Two people have to approve every build before it starts  

<details><summary>Answer</summary>

**B.** L3 is a hardened build platform: runs are isolated from each other, and the signing secret is out of reach of the build steps. [SLSA Build track](https://slsa.dev/spec/v1.2/build-track-basics)
</details>

**B3.** In SLSA provenance, how should `externalParameters` be treated?

A) As secrets that must be removed before publication  
B) As untrusted input that has to be verified downstream  
C) As trusted, because the builder has already checked them  
D) As optional details that a verifier is free to ignore  

<details><summary>Answer</summary>

**B.** They are the outside interface to the build. They must be complete in the provenance and must be verified, as the policy does with the branch. [Build provenance](https://slsa.dev/spec/v1.2/build-provenance)
</details>

**B4.** In keyless signing, what does Fulcio issue?

A) A private key that the pipeline keeps for a year  
B) A token that allows the pipeline to push an image  
C) A short-lived certificate bound to an OIDC identity  
D) An entry in a log that everybody is able to read  

<details><summary>Answer</summary>

**C.** The key is ephemeral and destroyed after use. The log is the task of Rekor. [Sigstore](https://docs.sigstore.dev/cosign/signing/overview/)
</details>

**B5.** What does "append-only" mean for the Rekor log?

A) Entries are never changed or removed  
B) Old entries move to an archive each year  
C) Each image can have only a single entry  
D) Only the first signer may add an entry  

<details><summary>Answer</summary>

**A.** Auditors watch that it stays that way. It also means that a published name cannot be taken back. [Rekor](https://docs.sigstore.dev/logging/overview/)
</details>

**B6.** What does GitHub say about artifact attestations and security?

A) They do not prove that an artifact is secure  
B) They are created for every workflow by default  
C) They only have a benefit when nobody verifies them  
D) They replace the scan for known vulnerabilities  

<details><summary>Answer</summary>

**A.** They link an artifact to its source and build. You have to verify them and to judge the result by a policy. [Artifact attestations](https://docs.github.com/en/actions/concepts/security/artifact-attestations)
</details>

**B7.** According to GitHub, who can read the secrets of a repository through a workflow?

A) Any user who can open a pull request  
B) Only the owner and the administrators  
C) Any user with write access to the repository  
D) Only the user who has created the secret  

<details><summary>Answer</summary>

**C.** That is why the credentials in a workflow need the least privileges. [Secure use](https://docs.github.com/en/actions/reference/security/secure-use)
</details>

**B8.** What did the attack on `tj-actions/changed-files` do to the victims?

A) It opened pull requests with a hidden backdoor  
B) It deleted the release tags of their repositories  
C) It replaced their images with a cryptocurrency miner  
D) It printed their secrets into the workflow logs  

<details><summary>Answer</summary>

**D.** Tags pointed to a malicious commit. In public repositories, everybody could read those logs. [Advisory](https://github.com/advisories/GHSA-mrrh-fwg8-r2c3)
</details>

**B9.** In the Trivy incident of March 2026, what happened to `trivy-action`?

A) 76 of 77 version tags were moved to malicious code  
B) One new version was released with a malicious script  
C) The repository was deleted and created by somebody else  
D) Its marketplace page led to the download of a fake copy  

<details><summary>Answer</summary>

**A.** Old versions were affected as well, for about 12 hours. "We never update" was no protection. [Advisory](https://github.com/aquasecurity/trivy/security/advisories/GHSA-69fq-xp46-6x23)
</details>

**B10.** How many replicas does Kyverno ask for as the minimum of a highly available admission controller?

A) Five  
B) One  
C) Three  
D) Two  

<details><summary>Answer</summary>

**C.** All of them answer requests; a leader is only elected for certificates and webhook management. [High availability](https://kyverno.io/docs/guides/high-availability/)
</details>

**B11.** Why does the Kyverno chart exclude its own namespace from the webhooks by default?

A) So that its own images do not have to be scanned  
B) So that nobody can read its policies from outside  
C) So that fewer requests reach the admission controller  
D) So that Kyverno can start again after a full outage  

<details><summary>Answer</summary>

**D.** Otherwise its own pods would wait for Kyverno, and somebody would have to delete the webhooks by hand. The price: these namespaces need other protection. [Security vs operability](https://kyverno.io/docs/installation/methods/)
</details>

**B12.** What is left out of BuildKit provenance with `mode=min`, but included with `mode=max`?

A) The values of the build arguments  
B) The digest of the base image  
C) The time at which the build ran  
D) The platform of the final image  

<details><summary>Answer</summary>

**A.** So a secret in a build argument ends up in the provenance with `mode=max`. [Docker](https://docs.docker.com/build/metadata/attestations/slsa-provenance/)
</details>
