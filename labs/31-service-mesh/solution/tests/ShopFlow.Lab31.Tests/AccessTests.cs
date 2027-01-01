namespace ShopFlow.Lab31.Tests;

/// <summary>Who gets an answer from whom. The same table as "lab.ps1 who", in milliseconds and without a cluster.</summary>
public sealed class AccessTests
{
    private const string Ordering = "cluster.local/ns/shop/sa/ordering", Payment = "cluster.local/ns/shop/sa/payment", Reports = "cluster.local/ns/shop/sa/reports", Gateway = "cluster.local/ns/entrance/sa/shop-istio";
    private const string Order = "/charges/3f2504e0-4f89-41d3-9a0c-0305e82c3301", Refund = "/refunds/3f2504e0-4f89-41d3-9a0c-0305e82c3301";

    [Theory]
    [InlineData(Ordering, "PUT", Order, true)]
    [InlineData(Ordering, "POST", Refund, false)]
    [InlineData(Ordering, "GET", "/charges/summary", false)]
    [InlineData(Reports, "GET", "/charges/summary", true)]
    [InlineData(Reports, "PUT", Order, false)]
    [InlineData(Reports, "POST", Refund, false)]
    [InlineData(Gateway, "GET", "/charges/summary", false)]
    public void Payment_answers_only_what_it_has_to(string who, string method, string path, bool allowed) =>
        Access.MayCall(who, "payment", method, path).ShouldBe(allowed);

    [Theory]
    [InlineData(Ordering)]
    [InlineData(Reports)]
    public void The_address_of_a_pod_is_no_way_around_the_waypoint(string who) => Access.MayReachPod(who, "payment").ShouldBeFalse();

    [Theory]
    [InlineData(Gateway, "ordering", true)]
    [InlineData(Reports, "ordering", false)]
    [InlineData(Payment, "postgres", true)]
    [InlineData(Ordering, "postgres", false)]
    [InlineData(Reports, "postgres", false)]
    [InlineData(Payment, "ordering", false)]
    public void Everybody_else_has_a_list_too(string who, string service, bool allowed) => Access.MayCall(who, service, "GET", "/").ShouldBe(allowed);

    [Fact]
    public void A_service_that_somebody_adds_tomorrow_is_closed() =>
        Access.MayReachPod(Ordering, "a-service-that-nobody-has-thought-of").ShouldBeFalse();

    [Fact]
    public void Every_name_in_the_rules_exists()
    {
        // Istio accepts a name with a typo. It simply never matches, and somebody is locked out.
        var known = Access.Workloads.Select(w => $"cluster.local/ns/shop/sa/{w.Account}")
            .Concat(Access.Waypoints.Select(w => $"cluster.local/ns/shop/sa/{w["metadata"]["name"].Text}")).Append(Gateway).ToArray();
        var used = Access.Policies.SelectMany(p => p["spec"]["rules"].Items).SelectMany(r => r["from"].Items).SelectMany(f => f["source"]["principals"].Items).Select(p => p.Text!).ToArray();
        used.ShouldNotBeEmpty();
        used.ShouldBeSubsetOf(known);
    }

    [Fact]
    public void Rules_about_http_are_given_to_somebody_who_can_read_http()
    {
        // With a selector the rule goes to ztunnel, and "DENY POST /refunds" becomes "DENY": nobody can pay any more.
        foreach (var policy in Access.Policies.Where(p => p["spec"]["rules"].Items.Any(r => r["to"].Items.Any(t => t["operation"]["methods"].Exists || t["operation"]["paths"].Exists))))
            policy["spec"]["targetRefs"].Exists.ShouldBeTrue($"{policy["metadata"]["name"].Text} needs targetRefs");
    }
}
