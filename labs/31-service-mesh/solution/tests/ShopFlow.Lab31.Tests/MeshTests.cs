namespace ShopFlow.Lab31.Tests;

/// <summary>What the auditors ask for: everything encrypted, nobody let in with plain text, and no code for it.</summary>
public sealed class MeshTests
{
    private static readonly Node[] Mesh = Node.Read(Lab.File("k8s/mesh.yaml"));

    [Fact]
    public void The_whole_namespace_is_in_the_mesh() =>
        Mesh.Single(d => d["kind"].Text == "Namespace")["metadata"]["labels"]["istio.io/dataplane-mode"].Text.ShouldBe("ambient", "then a pod that somebody adds tomorrow is in it too");

    [Fact]
    public void Plain_text_is_refused_in_the_whole_mesh()
    {
        var rule = Mesh.SingleOrDefault(d => d["kind"].Text == "PeerAuthentication") ?? new Node(null);
        rule.Exists.ShouldBeTrue("without it the mesh encrypts where it can, and still accepts plain text from everybody");
        rule["spec"]["mtls"]["mode"].Text.ShouldBe("STRICT");
        rule["metadata"]["namespace"].Text.ShouldBe("istio-system", "in the root namespace it counts for the whole mesh");
        rule["spec"]["selector"].Exists.ShouldBeFalse();
    }

    [Fact]
    public void The_services_still_speak_plain_http()
    {
        // No certificate in a service: nothing to renew by hand, and the same for C#, Python and PostgreSQL.
        Lab.File("k8s/apps.yaml").ShouldNotContain("https://");
        Lab.File("src/ShopFlow.Ordering/Program.cs").ShouldNotContain("Certificate");
    }

    [Fact]
    public void The_database_finds_out_that_a_client_is_gone()
    {
        // Joining the mesh breaks the open connections, and PostgreSQL hears nothing of it. Its default is to ask after two hours.
        var postgres = Node.Read(Lab.File("k8s/apps.yaml")).Single(d => d["kind"].Text == "Deployment" && d["metadata"]["name"].Text == "postgres");
        var idle = postgres["spec"]["template"]["spec"]["containers"][0]["args"].Items.Select(a => a.Text!.Split('=')).SingleOrDefault(a => a[0] == "tcp_keepalives_idle");
        idle.ShouldNotBeNull();
        int.Parse(idle[1]).ShouldBeInRange(5, 300);
    }

    [Fact]
    public void Every_workload_has_an_identity_of_its_own()
    {
        var accounts = Access.Workloads.Select(w => w.Account).ToList();
        accounts.ShouldNotContain((string?)null, "the account \"default\" is shared by everybody who forgets this line");
        accounts.ShouldBeUnique();
    }
}
