using System.Diagnostics;
using System.Net.Http.Json;
using System.Text;

namespace ShopFlow.Lab24.Tests;

/// <summary>Builds the image once for all tests of the class.</summary>
public abstract class Image(string dockerfile, string tag) : IAsyncLifetime
{
    public string Name { get; } = $"sf24-catalog:{tag}";
    public string Token { get; } = $"feed-{Guid.NewGuid():N}";
    public async ValueTask InitializeAsync() => await Docker.Build(dockerfile, Name, Token);
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

public sealed class NormalImage() : Image("Dockerfile", "test");
public sealed class AotImage() : Image("Dockerfile.aot", "test-aot");

/// <summary>What both images must do. The thing that is tested is the thing that is shipped.</summary>
public abstract class EveryImage(Image image)
{
    [Fact]
    public async Task Sells_at_the_price_of_the_promotion()
    {
        await using var shop = await Running.Start(image.Name);
        (await shop.Http.GetFromJsonAsync<Page>("/products/PHONE-15", TestContext.Current.CancellationToken))!.Price.ShouldBe(26_991_000);
    }

    [Fact]
    public async Task Writes_money_and_time_the_Vietnamese_way()
    {
        await using var shop = await Running.Start(image.Name);
        var page = (await shop.Http.GetFromJsonAsync<Page>("/products/PHONE-15", TestContext.Current.CancellationToken))!;
        page.PriceText.ShouldMatch(@"^\d\d\.\d{3}\.000\s₫$");
        page.DealEndsText.ShouldBe("00:00 ngày 1/1/2027");      // stored as 17:00 UTC the day before
    }

    [Fact]
    public async Task Does_not_start_with_a_misspelled_promotion()
    {
        var done = await Docker.Try("run", "-d", "-e", "Promotion=YearEndSail", image.Name);
        var id = done.Output.Trim();
        try
        {
            var exit = Docker.Do("wait", id);
            (await Task.WhenAny(exit, Task.Delay(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken))).ShouldBe(exit, "the container is still running, with the wrong price");
            (await exit).ShouldNotBe("0");
        }
        finally { await Docker.Try("rm", "-f", id); }
    }

    [Fact]
    public async Task Runs_as_a_user_that_Kubernetes_can_recognise_as_not_root()
    {
        var user = await Docker.Do("image", "inspect", "-f", "{{.Config.User}}", image.Name);
        int.TryParse(user.Split(':')[0], out var id).ShouldBeTrue($"USER is '{user}', not a number");
        id.ShouldBeGreaterThan(0);
    }
}

public sealed class NormalImageTests(NormalImage image) : EveryImage(image), IClassFixture<NormalImage>
{
    private readonly Image _image = image;

    [Fact]
    public async Task Is_small()
    {
        var size = long.Parse(await Docker.Do("image", "inspect", "-f", "{{.Size}}", _image.Name));
        (size / 1_000_000).ShouldBeLessThan(300);
    }

    [Fact]
    public async Task Has_no_shell()
    {
        var shell = await Docker.Try("run", "--rm", "--entrypoint", "/bin/sh", _image.Name, "-c", "id");
        shell.ExitCode.ShouldNotBe(0, $"an attacker gets a shell: {shell.Output}");
    }

    [Fact]
    public async Task Contains_the_app_and_nothing_of_the_build()
    {
        var files = new List<string>();
        await Docker.ReadFiles(_image.Name, (path, _) => files.Add(path));
        files.ShouldContain("/app/ShopFlow.Catalog.dll");
        files.Where(f => f.EndsWith(".cs") || f.EndsWith("nuget.config") || f.Contains("/dotnet/sdk/") || f.Contains("/.nuget/")).Take(5).ShouldBeEmpty();
    }

    [Fact]
    public async Task Does_not_give_away_the_token_of_the_feed()
    {
        (await Docker.Do("history", "--no-trunc", _image.Name)).ShouldNotContain(_image.Token);
        var token = Encoding.UTF8.GetBytes(_image.Token);
        await Docker.ReadFiles(_image.Name, (path, bytes) => bytes.AsSpan().IndexOf(token).ShouldBe(-1, $"the token is in {path}"));
    }

    [Fact]
    public async Task Stops_when_it_is_asked_to()
    {
        await using var shop = await Running.Start(_image.Name);
        var watch = Stopwatch.StartNew();
        await Docker.Do("stop", shop.Id);
        watch.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(5));       // Docker kills after 10 seconds
        (await Docker.Do("inspect", "-f", "{{.State.ExitCode}}", shop.Id)).ShouldBe("0");
    }

    [Fact]
    public async Task Changing_one_line_of_code_does_not_download_the_packages_again()
    {
        var folder = Docker.CopyOfLab();
        try
        {
            await Docker.Build("Dockerfile", "sf24-catalog:test-cache", "same-token", folder);
            await File.AppendAllTextAsync(Path.Combine(folder, "src", "ShopFlow.Catalog", "Products.cs"), $"// {Guid.NewGuid()}", TestContext.Current.CancellationToken);
            var log = await Docker.Build("Dockerfile", "sf24-catalog:test-cache", "same-token", folder);

            var restore = log.Split('\n').FirstOrDefault(l => l.Contains("dotnet restore"));
            restore.ShouldNotBeNull("restore has no step of its own");
            log.Split('\n').ShouldContain(l => l.Trim() == $"{restore.Split(' ')[0]} CACHED");
        }
        finally { Directory.Delete(folder, recursive: true); }
    }
}

public sealed class AotImageTests(AotImage image) : EveryImage(image), IClassFixture<AotImage>
{
    private readonly Image _image = image;

    [Fact]
    public async Task Runs_without_the_JIT()
    {
        await using var shop = await Running.Start(_image.Name);
        (await shop.Http.GetFromJsonAsync<AboutPage>("/about", TestContext.Current.CancellationToken))!.Jit.ShouldBeFalse();
    }
}

public sealed class BuildTests
{
    [Fact]
    public async Task Code_that_AOT_cannot_follow_does_not_build()
    {
        var folder = Docker.CopyOfLab();
        try
        {
            await File.WriteAllTextAsync(Path.Combine(folder, "src", "ShopFlow.Catalog", "Sneaky.cs"),
                "public static class Sneaky { public static object? Make(string name) => System.Activator.CreateInstance(System.Type.GetType(name)!); }",
                TestContext.Current.CancellationToken);
            var build = await Docker.Run("dotnet", folder, null, "build", "src/ShopFlow.Catalog", "-nologo");
            build.ExitCode.ShouldNotBe(0, "the build is green, and the AOT image will fail in production");
            build.Output.ShouldContain("Sneaky.cs");
            build.Output.ShouldContain("error IL2057");
        }
        finally { Directory.Delete(folder, recursive: true); }
    }
}
