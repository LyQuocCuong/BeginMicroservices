// A search that is honest work for the CPU: it compares the words of the customer with each of 16,000 products, letter by letter.
var builder = WebApplication.CreateSlimBuilder(args);
// TODO Lab 29 (5): new pods need half a minute. Until then the old ones have to stay alive, so let them say no at once
//   to what they cannot do in time (AddRateLimiter with a concurrency limiter, only for /search, see Lab 22).
var app = builder.Build();

string[] things = ["tea cup", "tea pot", "rice bowl", "soup spoon", "kitchen knife", "cutting board", "table lamp", "desk chair", "floor mat", "wall clock"];
string[] colours = ["red", "blue", "green", "white", "black", "yellow", "grey", "brown"];
var products = (from thing in things from colour in colours from size in Enumerable.Range(1, 200) select $"{colour} {thing} {size}").ToArray();

app.MapGet("/health/ready", () => "ok");
app.MapGet("/search", (string q) => products.Select(name => new Hit(name, Distance(q, name))).OrderBy(hit => hit.Distance).Take(5));
app.Run();

// How many letters have to change (Levenshtein). "tee cup" still finds the tea cup.
static int Distance(string a, string b)
{
    Span<int> row = stackalloc int[b.Length + 1];
    for (var j = 0; j <= b.Length; j++) row[j] = j;
    for (var i = 1; i <= a.Length; i++)
    {
        var diagonal = row[0];
        row[0] = i;
        for (var j = 1; j <= b.Length; j++)
        {
            var above = row[j];
            row[j] = Math.Min(Math.Min(above, row[j - 1]) + 1, diagonal + (a[i - 1] == b[j - 1] ? 0 : 1));
            diagonal = above;
        }
    }
    return row[b.Length];
}

public sealed record Hit(string Name, int Distance);
