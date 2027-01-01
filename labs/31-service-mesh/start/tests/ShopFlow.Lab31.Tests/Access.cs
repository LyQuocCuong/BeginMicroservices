using System.Text.RegularExpressions;

namespace ShopFlow.Lab31.Tests;

/// <summary>
/// Answers "may A ask B for this?" from the files, by the rules of Istio: ztunnel looks at policies with a selector (or without any target)
/// and understands identities only; the waypoint looks at policies with targetRefs and understands HTTP too.
/// </summary>
public static class Access
{
    public sealed record Workload(string Name, string? Account);

    private static readonly Node[] Apps = Node.Read(Lab.File("k8s/apps.yaml"));
    private static readonly Node[] Rules = Node.Read(Lab.File("k8s/access.yaml"));

    public static IReadOnlyList<Workload> Workloads { get; } = Apps
        .Where(d => d["kind"].Text == "Deployment" && d["metadata"]["namespace"].Text == "shop")
        .Select(d => new Workload(d["metadata"]["name"].Text!, d["spec"]["template"]["spec"]["serviceAccountName"].Text)).ToList();

    public static Node[] Policies { get; } = Rules.Where(d => d["kind"].Text == "AuthorizationPolicy").ToArray();
    public static Node[] Waypoints { get; } = Rules.Where(d => d["kind"].Text == "Gateway" && d["spec"]["gatewayClassName"].Text == "istio-waypoint").ToArray();

    public static string? WaypointOf(string service)
    {
        var name = Apps.Single(d => d["kind"].Text == "Service" && d["metadata"]["name"].Text == service)["metadata"]["labels"]["istio.io/use-waypoint"].Text;
        // A name that does not exist is no error for Istio: the calls go straight to the pod.
        return Waypoints.Any(w => w["metadata"]["name"].Text == name) ? name : null;
    }

    /// <summary>A call to the name of a service, the normal way.</summary>
    public static bool MayCall(string principal, string service, string method, string path)
    {
        if (WaypointOf(service) is not { } waypoint) return MayReachPod(principal, service, method, path);
        var attached = Policies.Where(p => p["spec"]["targetRefs"].Items.Any(t => t["kind"].Text == "Service" && t["name"].Text == service)).ToArray();
        return Decide(attached, principal, method, path) && MayReachPod($"cluster.local/ns/shop/sa/{waypoint}", service, method, path);
    }

    /// <summary>A call to the address of a pod, past the waypoint.</summary>
    public static bool MayReachPod(string principal, string app, string method = "", string path = "")
    {
        var here = Policies.Where(p => !p["spec"]["targetRefs"].Exists
            && (!p["spec"]["selector"].Exists || p["spec"]["selector"]["matchLabels"]["app"].Text == app)).ToArray();
        // ztunnel cannot read HTTP. An ALLOW that asks for a method or a path never matches there, a DENY always does: both close the door.
        return Decide(here, principal, null, null);
    }

    private static bool Decide(Node[] policies, string principal, string? method, string? path)
    {
        bool Hit(Node policy) => policy["spec"]["rules"].Items.Any(rule => Matches(rule, principal, method, path, deny: policy["spec"]["action"].Text == "DENY"));
        if (policies.Any(p => p["spec"]["action"].Text == "DENY" && Hit(p))) return false;
        var allow = policies.Where(p => p["spec"]["action"].Text is null or "ALLOW").ToArray();
        return allow.Length == 0 || allow.Any(Hit);
    }

    private static bool Matches(Node rule, string principal, string? method, string? path, bool deny)
    {
        var who = !rule["from"].Exists || rule["from"].Items.Any(f => Fits(f["source"]["principals"], principal));
        var what = !rule["to"].Exists || (deny && method is null) || rule["to"].Items.Any(t => Fits(t["operation"]["methods"], method) && Fits(t["operation"]["paths"], path));
        return who && what;
    }

    private static bool Fits(Node patterns, string? value) =>
        !patterns.Exists || (value is not null && patterns.Items.Any(p => Regex.IsMatch(value, "^" + Regex.Escape(p.Text!).Replace("\\*", ".*") + "$")));
}
