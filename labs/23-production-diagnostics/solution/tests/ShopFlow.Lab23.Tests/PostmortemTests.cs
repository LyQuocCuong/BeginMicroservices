namespace ShopFlow.Lab23.Tests;

/// <summary>An incident is over when others can learn from it.</summary>
public sealed class PostmortemTests
{
    [Theory]
    [InlineData("amber")]
    [InlineData("blue")]
    [InlineData("coral")]
    [InlineData("dune")]
    public void The_postmortem_is_written(string release)
    {
        var text = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "postmortems", $"{release}.md"));

        foreach (var heading in new[] { "## Tóm tắt", "## Ảnh hưởng", "## Bằng chứng", "## Nguyên nhân", "## Việc cần làm" }) text.ShouldContain(heading);
        text.ShouldNotContain("TODO", Case.Sensitive);
    }
}
