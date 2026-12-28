namespace ShopFlow.Lab26.Tests;

/// <summary>What Argo CD is told to do.</summary>
public sealed class GitOpsTests
{
    private static Node Only(string path) => Node.Read(Deploy.File(path)).Single();

    [Fact]
    public void Changes_by_hand_are_undone() =>
        Only("argocd/apps/services.yaml")["spec"]["template"]["spec"]["syncPolicy"]["automated"]["selfHeal"].Text.ShouldBe("true");

    [Fact]
    public void What_is_deleted_in_Git_is_deleted_in_the_cluster() =>
        Only("argocd/apps/services.yaml")["spec"]["template"]["spec"]["syncPolicy"]["automated"]["prune"].Text.ShouldBe("true");

    [Fact]
    public void But_never_the_disk_with_the_orders()
    {
        var disk = Node.Read(Deploy.File("databases/postgres.yaml")).Single(d => d["kind"].Text == "PersistentVolumeClaim");
        var options = (disk["metadata"]["annotations"]["argocd.argoproj.io/sync-options"].Text ?? "").Split(',');
        options.ShouldContain("Prune=false", "somebody deletes the file");
        options.ShouldContain("Delete=false", "somebody deletes the Application");
    }

    [Fact]
    public void The_shop_may_touch_only_its_own_namespaces()
    {
        var project = Only("argocd/apps/project.yaml")["spec"];
        project["destinations"].Items.Select(d => d["namespace"].Text).ShouldBe(["staging", "production"]);
        project["sourceRepos"].Items.Select(r => r.Text).ShouldNotContain("*");
        project["clusterResourceWhitelist"].Items.ShouldBeEmpty();
    }

    [Fact]
    public void The_project_exists_before_the_applications_that_need_it() =>
        int.Parse(Only("argocd/apps/project.yaml")["metadata"]["annotations"]["argocd.argoproj.io/sync-wave"].Text ?? "0").ShouldBeLessThan(0);

    [Fact]
    public void There_is_no_secret_in_Git() =>
        Directory.GetFiles(Deploy.Folder, "*.yaml", SearchOption.AllDirectories).Where(f => !f.Contains("templates"))
            .SelectMany(f => Node.Read(File.ReadAllText(f))).Select(d => d["kind"].Text).ShouldNotContain("Secret");
}
