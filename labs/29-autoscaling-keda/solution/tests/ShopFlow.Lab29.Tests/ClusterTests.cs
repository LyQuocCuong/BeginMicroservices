using System.Text.RegularExpressions;

namespace ShopFlow.Lab29.Tests;

/// <summary>Reads k8s/. An autoscaler is a handful of numbers in different files, and nobody complains if they do not fit together.</summary>
public sealed class ClusterTests
{
    private static Node[] Read(string file) => Node.Read(Lab.File($"k8s/{file}.yaml"));
    private static Node Find(string file, string kind, string? name = null) =>
        Read(file).FirstOrDefault(n => n["kind"].Text == kind && (name is null || n["metadata"]["name"].Text == name)) ?? throw new ShouldAssertException($"k8s/{file}.yaml has no {kind} {name}");

    private static int Number(Node node, string what) => int.TryParse(node.Text, out var number) ? number : throw new ShouldAssertException($"{what} is missing");
    private static Node Pod(string service) => Find(service, "Deployment")["spec"]["template"]["spec"]["containers"][0];
    private static string Variable(string name) => Pod("shipping")["env"].Items.First(e => e["name"].Text == name)["value"].Text!;
    private static Node Scaler => Find("shipping", "ScaledObject")["spec"];
    private static Node Trigger => Scaler["triggers"].Items.Single(t => t["type"].Text == "kafka")["metadata"];

    [Fact]
    public void Shipping_is_scaled_by_what_waits_and_by_nothing_else()
    {
        Read("shipping").ShouldAllBe(n => n["kind"].Text != "HorizontalPodAutoscaler", "two autoscalers for one Deployment fight");
        Scaler["scaleTargetRef"]["name"].Text.ShouldBe("shipping");
        Trigger["topic"].Text.ShouldBe("orders");
        Trigger["consumerGroup"].Text.ShouldBe("shipping");
    }

    [Fact]
    public void KEDA_and_the_consumer_agree_where_a_new_group_starts() => Trigger["offsetResetPolicy"].Text.ShouldBe("earliest");

    [Fact]
    public void No_pod_without_a_partition() =>
        Number(Scaler["maxReplicaCount"], "maxReplicaCount").ShouldBeLessThanOrEqualTo(Number(Find("kafka", "ConfigMap")["data"]["partitions"], "partitions"));

    [Fact]
    public void All_pods_together_leave_room_in_the_database()
    {
        var all = int.Parse(Regex.Match(string.Join(' ', Find("postgres", "Deployment")["spec"]["template"]["spec"]["containers"][0]["args"].Items.Select(a => a.Text)), @"max_connections=(\d+)").Groups[1].Value);
        var pool = Regex.Match(Variable("Shipping__Database"), @"Maximum Pool Size=(\d+)");
        pool.Success.ShouldBeTrue("without a limit Npgsql opens up to 100 connections for each pod");
        // Shipping is one service of many. It gets half.
        (Number(Scaler["maxReplicaCount"], "maxReplicaCount") * int.Parse(pool.Groups[1].Value)).ShouldBeLessThanOrEqualTo(all / 2);
        int.Parse(pool.Groups[1].Value).ShouldBeGreaterThanOrEqualTo(int.Parse(Variable("Shipping__Parallelism")), "otherwise the pod waits for itself");
    }

    [Fact]
    public void The_threshold_is_about_a_minute_of_work()
    {
        var perSecond = int.Parse(Variable("Shipping__Parallelism")) / TimeSpan.Parse(Variable("Shipping__CarrierTime")).TotalSeconds;
        var seconds = Number(Trigger["lagThreshold"], "lagThreshold") / perSecond;
        seconds.ShouldBeInRange(20, 120, "too low: all pods come for nothing. Too high: they come when it is too late.");
    }

    [Fact]
    public void At_night_there_are_no_pods_but_a_short_break_does_not_send_them_home()
    {
        Number(Scaler["minReplicaCount"], "minReplicaCount").ShouldBe(0);
        Number(Scaler["cooldownPeriod"], "cooldownPeriod").ShouldBeGreaterThanOrEqualTo(30);
    }

    [Fact]
    public void A_blind_autoscaler_does_not_mean_no_pods()
    {
        Number(Scaler["fallback"]["replicas"], "fallback.replicas").ShouldBeGreaterThan(0);
        Scaler["fallback"]["behavior"].Text.ShouldBe("currentReplicasIfHigher", "otherwise the fallback sends pods home that are working");
    }

    [Theory, InlineData("shipping"), InlineData("catalog")]
    public void The_number_of_pods_belongs_to_the_autoscaler(string service) =>
        Find(service, "Deployment")["spec"]["replicas"].Exists.ShouldBeFalse("every kubectl apply would set it back");

    [Fact]
    public void Catalog_can_be_scaled_by_CPU()
    {
        var target = Find("catalog", "HorizontalPodAutoscaler")["spec"]["metrics"][0]["resource"];
        target["name"].Text.ShouldBe("cpu");
        target["target"]["averageUtilization"].Exists.ShouldBeTrue();
        Pod("catalog")["resources"]["requests"]["cpu"].Exists.ShouldBeTrue("a percentage of what?");
    }
}
