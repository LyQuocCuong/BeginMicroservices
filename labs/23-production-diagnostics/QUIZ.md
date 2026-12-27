# Lab 23 — Quiz (30 questions)

> Take it **after** finishing the lab and reading the 📚 links. Open it in **Markdown preview** so the answers stay hidden.
> **Part A** (18 questions): lab knowledge · **Part B** (12 questions): from the 📚 links, each with its source.
> Scoring: **≥ 25/30** pass · 20–24: reread what you missed · < 20: redo the lab.

## Part A — Lab knowledge

**A1.** A service answers slowly, its CPU is at 3%, and nothing else on the machine is busy. What does that tell you?

A) The garbage collector is running too often  
B) Requests are waiting for something  
C) The CPU measurement must be wrong  
D) The machine has too few processors  

<details><summary>Answer</summary>

**B.** Low CPU together with high latency means waiting, not working. The next question is what everybody waits for: threads, connections, locks or another service. 📖 README, bước 1
</details>

**A2.** Which first observation separates a memory leak from thread pool starvation?

A) In starvation, the CPU is always close to 100%  
B) In starvation, restarting the service does not help  
C) In a leak, memory grows while pages are still fast  
D) In a leak, the first pages after a restart are slow  

<details><summary>Answer</summary>

**C.** The leak costs nothing until the limit comes near. Starvation hurts at once when the load rises, and the CPU stays almost idle. 📖 README, bước 1
</details>

**A3.** Release `blue` calls another service with `.Result`. That call always needs 200 ms. Why does the page need 10 seconds?

A) The other service slows down under load  
B) Every page blocks a thread while it waits  
C) `.Result` sends each request twice  
D) The HTTP client opens one connection at a time  

<details><summary>Answer</summary>

**B.** The answers arrive in time, but no thread is free to read them. New pages take every thread that the pool adds. 📖 README, lời giải blue
</details>

**A4.** Why was `blue` fine in the afternoon, with 30 pages per second?

A) The pages came from a cache at that time  
B) The other service was faster in the afternoon  
C) The thread pool is only used after a warm-up  
D) Few enough threads were blocked at a time  

<details><summary>Answer</summary>

**D.** 30 pages per second × 0.2 s = 6 blocked threads (Little's law, Lab 22). In the evening it is 24, and the pool cannot follow quickly enough. 📖 README, lời giải blue
</details>

**A5.** Which tool shows within seconds what all threads of a running process are doing?

A) `dotnet-counters`  
B) `dotnet-gcdump`  
C) `dotnet-monitor`  
D) `dotnet-stack`  

<details><summary>Answer</summary>

**D.** It prints the managed stack of every thread. When a hundred of them end in the same method, you are done. 📖 README, bước 3
</details>

**A6.** Release `coral` fails with p50 = 5,006 ms. Why is such a round number a good clue?

A) It is a timeout from the configuration  
B) It is the time of one garbage collection  
C) It is the time the database needs for the query  
D) It is the time until the load test gives up  

<details><summary>Answer</summary>

**A.** Nature does not make round numbers. `Timeout=5` in the connection string is how long a page waits for a free connection. 📖 README, lời giải coral
</details>

**A7.** Only one page in a hundred leaks a connection in `coral`. Why does everything fail in the end?

A) PostgreSQL blocks clients that open too many  
B) Leaked connections never come back to the pool  
C) Every leaked connection keeps a CPU busy  
D) The leaking page is retried by the browser  

<details><summary>Answer</summary>

**B.** The pool has 20 places. After 20 visits to the rare page all of them are gone, for every other page too. 📖 README, lời giải coral
</details>

**A8.** Why is `dotnet-stack` of little help with `coral`?

A) The tool cannot see threads of the pool  
B) The stacks of Npgsql are hidden by the runtime  
C) The process has already crashed at that time  
D) Waiting with `await` does not occupy a thread  

<details><summary>Answer</summary>

**D.** The pages wait asynchronously, so there is no stack to look at. The metrics of the pool show the problem instead. 📖 README, lời giải coral
</details>

**A9.** Which statement repairs the leak in `coral` for every way out of the method?

A) `connection.Close()` before the last `return`  
B) `await using var connection = …`  
C) `GC.Collect()` at the end of each request  
D) `Maximum Pool Size=100` in the connection string  

<details><summary>Answer</summary>

**B.** It also covers the early return, an exception and a cancelled request. A larger pool only delays the evening's failure. 📖 ADR-024
</details>

**A10.** In `amber`, who keeps the objects of finished requests alive?

A) The large object heap  
B) The event of a singleton  
C) The dependency injection container  
D) The thread that created them  

<details><summary>Answer</summary>

**B.** `feed.Changed += OnChanged` puts a reference to the object into a list that lives as long as the service. 📖 README, lời giải amber
</details>

**A11.** Besides memory, `amber` uses more and more CPU. Why?

A) The compiler optimizes the methods again and again  
B) The database has more rows to search each minute  
C) Each price change calls every forgotten subscriber  
D) The pages become longer with every price change  

<details><summary>Answer</summary>

**C.** The number of subscribers grows with every page, and the feed calls all of them, thousands of times per second. 📖 README, lời giải amber
</details>

**A12.** You have two gcdumps of `amber`, taken 30 seconds apart. What do you compare?

A) Which types take most bytes in the first  
B) Which methods appear in both of them  
C) Which types have grown in number  
D) Which thread has created most objects  

<details><summary>Answer</summary>

**C.** One dump shows what is large, and that may be normal. Growth between two dumps shows what is leaking. 📖 README, bước 3
</details>

**A13.** The memory of `dune` goes up and down, and it never crashes. What is the real problem?

A) The history is lost at every collection  
B) The lock lets one page in at a time  
C) The price feed is slower than the pages  
D) Each page copies the whole history  

<details><summary>Answer</summary>

**D.** The copy grows all day. It is far above 85,000 bytes, so it goes to the large object heap, and only a full collection cleans that. 📖 README, lời giải dune
</details>

**A14.** What does the repaired `PriceHistory` guarantee that the old one did not?

A) A memory limit that can be calculated  
B) That readers never wait for a writer  
C) That no price change is ever forgotten  
D) That the history survives a restart  

<details><summary>Answer</summary>

**A.** 1,000 products × 20 changes, whatever the time of day. Anything in memory that only grows is a leak with a different name. 📖 README, lời giải dune
</details>

**A15.** The service is ill, and customers are complaining. What do you do first?

A) Leave it running until the cause is clear  
B) Deploy a version with more log messages  
C) Restart at once, and look at the logs later  
D) Collect evidence for a minute, then restart  

<details><summary>Answer</summary>

**D.** A restart heals the customers and destroys the evidence. Counters, stacks and a dump take a minute, and they are the only witnesses. 📖 README, bước 2
</details>

**A16.** Why does the drill limit the heap and the number of processors?

A) To behave like a small container in production  
B) To keep the laptop from becoming too hot  
C) Because the tools need the rest of the memory  
D) Because .NET uses one processor by default  

<details><summary>Answer</summary>

**A.** On 32 processors the thread pool starts with 32 threads, and the fault of `blue` hides much longer. That is one reason why nobody saw it on a laptop. 📖 README, vì sao
</details>

**A17.** What does `dotnet-monitor` add in this lab?

A) It draws flame graphs of the last week  
B) It repairs a leak while the service runs  
C) It collects evidence when nobody is watching  
D) It restarts the service when memory is low  

<details><summary>Answer</summary>

**C.** A rule says: if this counter stays above that value, take a dump. The incident at 3 a.m. then leaves its evidence behind. 📖 README, bước 5
</details>

**A18.** Which sentence belongs in a blameless postmortem?

A) "The review had no way to see that this event is never released."  
B) "Everybody has to be more careful with events from now on, in all teams."  
C) "The developer forgot to release the event, which is a beginner's mistake."  
D) "The service was unstable, and it recovered after the restart that evening."  

<details><summary>Answer</summary>

**A.** It names a gap in the system that can be closed, for example with an analyzer or a soak test. Blame and good intentions prevent nothing. 📖 README, bước 4
</details>

## Part B — From the 📚 links

**B1.** What are the key signals of thread pool starvation, according to Microsoft's tutorial?

A) CPU at 100%, and the number of threads stays the same  
B) Many full collections, and memory grows without a limit  
C) The number of threads falls, while the queue stays empty  
D) Threads increase slowly and steadily, CPU well below 100%  

<details><summary>Answer</summary>

**D.** The pool answers blocked threads by adding new ones, one or two per second, while the processors have little to do. 📖 Debug ThreadPool starvation
</details>

**B2.** What has changed for blocking calls such as `Task.Result` since .NET 6?

A) The pool adds threads much faster  
B) They no longer occupy a thread  
C) The compiler turns them into `await`  
D) They throw an exception in ASP.NET Core  

<details><summary>Answer</summary>

**A.** Starvation can still occur, but it is shorter than with older versions. Other ways of blocking, like Thread.Sleep, do not profit from it. 📖 Debug ThreadPool starvation
</details>

**B3.** The blocking happens only for moments, every few minutes. What does the tutorial recommend?

A) Record a trace with `dotnet-trace`  
B) Take one snapshot with `dotnet-stack`  
C) Raise the minimum number of threads  
D) Compare two dumps in Visual Studio  

<details><summary>Answer</summary>

**A.** A snapshot would miss it. A trace over a period contains the wait events, with the stacks that caused them. 📖 Debug ThreadPool starvation
</details>

**B4.** What does collecting a gcdump do to the running process?

A) It stops the process until the file is copied  
B) It triggers a full collection, which can pause it  
C) It has no effect, because it only reads metrics  
D) It restarts the process in diagnostic mode  

<details><summary>Answer</summary>

**B.** To walk the heap, the tool triggers a generation 2 collection. With a large heap the pause can be long. 📖 dotnet-gcdump
</details>

**B5.** From which size on is an object a large object?

A) 8,192 bytes  
B) 1 megabyte  
C) 64 kilobytes  
D) 85,000 bytes  

<details><summary>Answer</summary>

**D.** The threshold was found by performance tuning. Such objects go to the large object heap directly. 📖 Large object heap
</details>

**B6.** When are objects on the large object heap collected?

A) When the request that made them ends  
B) Only when `GC.Collect()` is called  
C) During a generation 2 collection  
D) During every generation 0 collection  

<details><summary>Answer</summary>

**C.** Large objects belong logically to generation 2. Many short-lived large objects therefore cause many full collections. 📖 Large object heap
</details>

**B7.** Why should nobody be able to reach the diagnostic port from outside?

A) It exposes secrets, and can change the program  
B) It answers slowly when many clients connect  
C) It stops working after the first connection  
D) It needs a license for use in production  

<details><summary>Answer</summary>

**A.** A dump contains everything in memory, passwords included. By default only the same user account can connect. 📖 Diagnostic port
</details>

**B8.** The tools run in a sidecar container. What must it share with the target?

A) The CPU limit and the memory limit  
B) The network port and `/var/log`  
C) The process namespace and `/tmp`  
D) The image and its entry point  

<details><summary>Answer</summary>

**C.** The tools have to see the process, and the socket of the diagnostic port lives in `/tmp`. 📖 Diagnostics in containers
</details>

**B9.** What does `dotnet-dump` need inside a Linux container?

A) An open port to the host  
B) The .NET SDK in the image  
C) Permission to use `ptrace`  
D) A second processor  

<details><summary>Answer</summary>

**C.** The helper process that writes the dump calls `ptrace`. A common way is `--cap-add=SYS_PTRACE`. 📖 dotnet-dump
</details>

**B10.** What does AsyncGuidance say about code that is only partly asynchronous?

A) It is faster, because fewer tasks are created  
B) It can be worse than entirely synchronous code  
C) It is fine as long as the calls are short  
D) It is the best choice for old applications  

<details><summary>Answer</summary>

**B.** Asynchrony is viral: the callers should be async too, up to the top. Otherwise the efforts amount to nothing. 📖 AsyncGuidance
</details>

**B11.** Which command of `dotnet-dump` tells why an object is still in memory?

A) `gcroot`  
B) `dumpheap -stat`  
C) `syncblk`  
D) `threadpool`  

<details><summary>Answer</summary>

**A.** It prints the chain of references from a root to the object. `dumpheap -stat` only says how many there are. 📖 dotnet-dump
</details>

**B12.** What must a postmortem focus on to be truly blameless?

A) The time line of the team, without any causes  
B) The cost of the incident, without any details  
C) The contributing causes, without accusing anyone  
D) The person who made the change, without a name  

<details><summary>Answer</summary>

**C.** It assumes that everybody had good intentions, and did the right thing with the information they had. 📖 Postmortem Culture – Google SRE
</details>
