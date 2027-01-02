namespace ShopFlow.Lab33.Tests;

public sealed class BackupTests
{
    private static Node Document(string file, string kind) => Node.Read(Lab.File($"k8s/{file}")).SingleOrDefault(d => d["kind"].Text == kind) ?? new Node(null);

    [Fact]
    public void The_log_goes_to_the_archive_all_the_time()
    {
        var store = Document("inventory-db.yaml", "ObjectStore");
        var plugin = Document("inventory-db.yaml", "Cluster")["spec"]["plugins"].Items.SingleOrDefault(p => p["isWALArchiver"].Text == "true");
        plugin.ShouldNotBeNull("a nightly backup alone loses up to a day");
        plugin["parameters"]["barmanObjectName"].Text.ShouldBe(store["metadata"]["name"].Text);
    }

    [Fact]
    public void There_is_a_backup_to_begin_with()
    {
        var backup = Document("inventory-db.yaml", "ScheduledBackup")["spec"];
        backup["cluster"]["name"].Text.ShouldBe("inventory-db");
        backup["immediate"].Text.ShouldBe("true", "the log alone is useless until the first full backup");
        backup["schedule"].Text!.Split(' ').Length.ShouldBe(6, "this schedule begins with seconds");
    }

    [Fact]
    public void A_restore_stops_before_the_accident() => Document("restore.yaml", "Cluster")["spec"]["bootstrap"]["recovery"]["recoveryTarget"]["targetTime"].Text.ShouldBe("TARGET");

    [Fact]
    public void A_restored_database_has_an_archive_again() => Document("restore.yaml", "Cluster")["spec"]["plugins"].Items.ShouldContain(p => p["isWALArchiver"].Text == "true");

    [Fact]
    public void Restore_has_a_name_of_its_own() => Document("restore.yaml", "Cluster")["metadata"]["name"].Text.ShouldBe("NAME", "never into the old database");
}
