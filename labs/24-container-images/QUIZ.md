# Lab 24 — Quiz (30 questions)

> Take it **after** finishing the lab and reading the 📚 links. Open it in **Markdown preview** so the answers stay hidden.
> **Part A** (18 questions): lab knowledge · **Part B** (12 questions): from the 📚 links, each with its source.
> Scoring: **≥ 25/30** pass · 20–24: reread what you missed · < 20: redo the lab.

## Part A — Lab knowledge

**A1.** The old image runs `CMD dotnet ShopFlow.Catalog.dll`. Why does `docker stop` take ten seconds?

A) The root user is not allowed to receive signals from the Docker daemon  
B) Process 1 is a shell, and it does not pass SIGTERM on to the app  
C) ASP.NET Core always waits ten seconds for open requests before it stops  
D) Docker removes the image layers from memory before it stops the container  

<details><summary>Answer</summary>

**B.** The shell form starts `/bin/sh -c`. The signal ends at `sh`; after ten seconds Docker sends SIGKILL, and the exit code is 137. With the exec form the lab measured 0.4 seconds and exit code 0.
</details>

**A2.** Why does the Dockerfile copy the `.csproj` and the props files before the rest of the source?

A) NuGet cannot restore while there are `.cs` files in the folder  
B) Restore stays cached when only C# code changes  
C) The final image would contain the source code otherwise  
D) MSBuild needs the project file to be the oldest file in the folder  

<details><summary>Answer</summary>

**B.** A layer is reused while its inputs do not change. Code changes daily, the package list rarely. A one-line change took 5 seconds instead of more than 9.
</details>

**A3.** The final image is multi-stage. What does multi-stage alone NOT give you?

A) A final image without the SDK  
B) Fewer packages for the scanner to report on  
C) A final image without the source code  
D) A faster build after a small change  

<details><summary>Answer</summary>

**D.** Speed comes from the order of the layers. Separate stages decide what is left behind.
</details>

**A4.** Why does the Dockerfile say `USER 1654` and not `USER app`?

A) Names of users are resolved on the host and may be missing there  
B) Kubernetes can only verify a numeric user as "not root"  
C) Chiseled images have no user called `app`  
D) A numeric user gets fewer Linux capabilities than a named one  

<details><summary>Answer</summary>

**B.** With `runAsNonRoot: true` the kubelet must know that the user is not 0. A name tells it nothing. The number is the user `app` that .NET images already contain.
</details>

**A5.** The feed token was passed with `--build-arg` and used in a single-stage Dockerfile. Who can read it?

A) Nobody, because build arguments are deleted after the build  
B) Everybody who can pull the image  
C) Only a user who is root inside the container  
D) Only people with access to the build machine  

<details><summary>Answer</summary>

**B.** `docker history --no-trunc` shows the value next to the `RUN` instruction. Revoke the token; deleting the image does not bring it back.
</details>

**A6.** `Dockerfile.aot` builds in the pipeline but fails on a developer's machine: "Unable to find fallback package folder 'C:\Program Files (x86)\...'". What happened?

A) `COPY` brought the `obj` folder of Windows into the container  
B) The developer has a different version of the .NET SDK  
C) The base image was built for Windows containers  
D) The restore step used the NuGet cache of the host  

<details><summary>Answer</summary>

**A.** `obj/project.assets.json` from the host overwrote the one that restore had just written. A pipeline starts from a clean checkout and never sees it. `.dockerignore` fixes it.
</details>

**A7.** Why does the lab's `.dockerignore` start with `*` and then allow `src`?

A) A new folder with secrets or dumps stays out without anybody thinking of it  
B) BuildKit ignores the file if it does not begin with `*`  
C) Otherwise the `.git` folder cannot be excluded  
D) Docker reads the file faster when the first line is a wildcard  

<details><summary>Answer</summary>

**A.** A list of forbidden things is always missing one. An allow-list fails on the safe side.
</details>

**A8.** The image without `-extra` starts, `/health` answers 200, and the product page answers 500. What is missing?

A) Write access to the `/app` folder  
B) The ASP.NET Core shared framework  
C) ICU and time zone data  
D) The certificates for outgoing HTTPS calls  

<details><summary>Answer</summary>

**C.** Without ICU .NET runs in invariant mode, so `vi-VN` does not exist; without tzdata neither does `Asia/Ho_Chi_Minh`. The health check does not touch either.
</details>

**A9.** The AOT image sells at the full price during a promotion. Nothing is in the log. What is the cause?

A) The AOT image does not read `appsettings.json` at all  
B) Configuration keys are case-sensitive in a native binary  
C) The class was only named in configuration, so trimming removed it  
D) AOT rounds `decimal` values in a different way than the JIT  

<details><summary>Answer</summary>

**C.** `Type.GetType` with a computed name is invisible to the trimmer. It returned `null`, and the code treated that as "no promotion".
</details>

**A10.** Which change makes the silent wrong price impossible, in both images?

A) The promotion classes move to a separate assembly  
B) The app writes a warning when no promotion is found  
C) An unknown promotion name stops the start of the app  
D) The health check calls the product page once a minute  

<details><summary>Answer</summary>

**C.** With the names in a table in code, the trimmer keeps the classes; and with an exception at start-up, a typing error can no longer turn into a wrong price.
</details>

**A11.** All unit tests were green, but the AOT image was wrong. What is the lesson of the lab?

A) Run the tests against the artifact that you ship  
B) Do not use configuration to choose behaviour  
C) Run the unit tests with a higher code coverage goal  
D) Unit tests are of no use for services in containers  

<details><summary>Answer</summary>

**A.** `WebApplicationFactory` runs the JIT with complete DLLs. The same contract tests now run against the normal and the AOT container.
</details>

**A12.** With the same old runtime 10.0.0, the scanner reports 39 serious findings for the JIT image and 0 for the AOT image. Why?

A) The scanner does not recognise the .NET code inside the native binary  
B) Native binaries are not affected by CVEs of the .NET runtime  
C) AOT compilation removes the vulnerable code from the runtime  
D) The AOT image is too small to be scanned completely  

<details><summary>Answer</summary>

**A.** The scanner finds .NET through `*.deps.json` files, and the AOT image has none: 0 .NET packages. "Nothing found" and "nothing seen" look the same in the report.
</details>

**A13.** Which check did notice the old runtime in the AOT build?

A) The secret scan of the image  
B) The Docker build linter  
C) The NuGet audit during restore  
D) The health check of the container  

<details><summary>Answer</summary>

**C.** It warned with NU1903 about `Microsoft.DotNet.ILCompiler` 10.0.0. For AOT images that audit is the main barrier.
</details>

**A14.** In the lab, which change had a clear effect on the start-up time?

A) Chiseled instead of the full Ubuntu image  
B) Native AOT instead of the JIT  
C) Alpine instead of Ubuntu  
D) A non-root user instead of root  

<details><summary>Answer</summary>

**B.** All JIT images started in 229 to 251 ms, which is noise. AOT needed 40 ms.
</details>

**A15.** You deploy several times a day. Why can the AOT image cost more bandwidth than the chiseled one?

A) The native binary has to be compiled again on each node  
B) Registries do not cache images without a .NET runtime  
C) Every release is one new binary; the chiseled image only changes a small app layer  
D) AOT images cannot be compressed in a registry  

<details><summary>Answer</summary>

**C.** 7.0 MB per release against 0.9 MB. The large base layer of the chiseled image is already on the node.
</details>

**A16.** The nine images of `system/` add up to 800 MB, but a node downloads 219 MB. Why?

A) A node only downloads the services that get traffic  
B) The registry compresses images of the same company together  
C) They share the layers of one base image  
D) The SDK publishes only the difference to the previous image  

<details><summary>Answer</summary>

**C.** Layers are identified by their content. The more services use the same base image, the more they share.
</details>

**A17.** Alpine showed 3 serious findings on the day of the measurement and chiseled 0. What is the right conclusion?

A) The scanner has a better database for Alpine than for Ubuntu  
B) Alpine is less secure than Ubuntu and should not be used  
C) Chiseled images will never have serious vulnerabilities  
D) The count changes from week to week; the number of packages is the steadier measure  

<details><summary>Answer</summary>

**D.** `busybox` had fresh findings and the image had not been rebuilt yet. Fewer packages means fewer weeks with such a surprise.
</details>

**A18.** Why did the first measurement say that the old image starts 100 ms faster?

A) The SDK image contains a warmed-up JIT cache  
B) Root processes get more CPU time than others  
C) The old runtime 10.0.0 starts faster than the current one  
D) Process 1 exists before the container is ready, so its age includes Docker's own work  

<details><summary>Answer</summary>

**D.** In the old image `sh` was process 1 and `dotnet` came later. With `--init` for every image, the difference disappeared. Doubt a result that you cannot explain.
</details>

## Part B — From the 📚 links

**B1.** According to the .NET documentation, what does the `-extra` variant of a chiseled image add?

A) A shell and a package manager  
B) Kerberos, LDAP and msquic  
C) The compiler for Native AOT  
D) ICU and tzdata, with stdc++  

<details><summary>Answer</summary>

**D.** Source: .NET container images. The size-optimised images leave these out and only work with globalization-invariant apps.
</details>

**B2.** Which SDK images contain what a Native AOT build needs?

A) Those with a tag that ends in `-chiseled`  
B) Those with a tag that ends in `-aot`  
C) Those with a tag that ends in `-composite`  
D) Every SDK image since .NET 8  

<details><summary>Answer</summary>

**B.** Source: .NET container images. The `-aot` images are published to the `sdk` repository and are much larger than the normal ones.
</details>

**B3.** What does the distroless documentation recommend when an app must write a file?

A) Switch the final stage back to root  
B) Use the image variant that has write access  
C) Write next to the app and change the owner of `/app`  
D) Write to the home directory of the non-root user  

<details><summary>Answer</summary>

**D.** Source: Distroless .NET images. By design an app should not be able to modify the directory that it runs from.
</details>

**B4.** Why does Docker's guide say that a pinned digest has a disadvantage?

A) A digest can be moved to other content by the publisher  
B) A digest only works with images from Docker Hub  
C) You opt out of automatic security fixes and must update it yourself  
D) Images with a digest cannot be cached on the build machine  

<details><summary>Answer</summary>

**C.** Source: Docker, Building best practices. A digest is immutable: that makes builds repeatable, and it also freezes the vulnerabilities.
</details>

**B5.** What do `--pull` and `--no-cache` do?

A) `--pull` downloads the cache of the build from the registry  
B) `--pull` gets a fresh base image, `--no-cache` runs every build step again  
C) Both do the same; `--no-cache` is the older name  
D) `--no-cache` gets a fresh base image, `--pull` runs every build step again  

<details><summary>Answer</summary>

**B.** Source: Docker, Building best practices. They serve different purposes and can be combined.
</details>

**B6.** Where does a secret mount appear inside the build container by default?

A) As an environment variable with the name of its id  
B) As a file in `/run/secrets/`  
C) As a file in the working directory  
D) As a build argument that is removed at the end  

<details><summary>Answer</summary>

**B.** Source: Docker, Build secrets. With `env=` it can be an environment variable instead, as in this lab.
</details>

**B7.** What can a Dockerfile do that the container publishing of the .NET SDK cannot?

A) Run commands while the image is built  
B) Choose the user that runs the app  
C) Choose another base image  
D) Set environment variables in the image  

<details><summary>Answer</summary>

**A.** Source: Containerize a .NET app reference. For everything else there are MSBuild properties; for `RUN` the page suggests a base image of your own.
</details>

**B8.** Which ASP.NET Core feature is listed as NOT supported with Native AOT?

A) MVC  
B) JWT authentication  
C) Rate limiting  
D) gRPC  

<details><summary>Answer</summary>

**A.** Source: ASP.NET Core support for Native AOT. Minimal APIs, gRPC and worker services are the supported app types.
</details>

**B9.** In which order does Microsoft suggest to deal with a trim warning?

A) Remove the reflection, annotate it, mark the method as incompatible, and suppress only at the end  
B) Suppress it, test the app, and remove the reflection if a test fails  
C) Mark the method as incompatible first, then remove the reflection  
D) Turn trimming off for the assembly, then annotate the rest  

<details><summary>Answer</summary>

**A.** Source: Fixing trim warnings. Suppression is the last resort, only when you are certain that the code is safe.
</details>

**B10.** NVD rates a CVE as HIGH, the vendor of the distribution as LOW. What does Trivy show for the OS package?

A) HIGH, because NVD is its only source for severities  
B) HIGH, because it always shows the worst rating  
C) UNKNOWN, because the two sources disagree  
D) LOW, because it prefers the data of the vendor  

<details><summary>Answer</summary>

**D.** Source: Trivy, Vulnerability scanning. The vendor knows how the package was built, for example which options are on.
</details>

**B11.** What happened to Trivy in March 2026?

A) A bug in the scanner reported every image as clean  
B) The project stopped and was replaced by a commercial product  
C) Its vulnerability database was deleted for several days  
D) Attackers with stolen credentials published releases that contained malware  

<details><summary>Answer</summary>

**D.** Source: GHSA-69fq-xp46-6x23. Version 0.69.4 and most tags of the GitHub action were affected. People who referenced images by digest were not.
</details>

**B12.** What is the "Restricted" level of the Pod Security Standards?

A) The strictest policy, following current best practices for hardening pods  
B) A policy only for system workloads that are managed by trusted users  
C) A policy that limits how much CPU and memory a pod may use  
D) A policy that prevents known privilege escalations and allows the default pod  

<details><summary>Answer</summary>

**A.** Source: Pod Security Standards. Privileged is open, Baseline prevents known escalations, Restricted goes furthest.
</details>
