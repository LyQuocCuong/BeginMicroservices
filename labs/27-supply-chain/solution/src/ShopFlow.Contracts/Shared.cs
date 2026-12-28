using System.Reflection;

namespace ShopFlow.Contracts;

public readonly record struct Money(long Dong)
{
    public override string ToString() => $"{Dong:N0} VND";
}

/// <summary>The commit this program was built from. The pipeline passes it in, and the compiler writes it into the assembly.</summary>
public static class Build
{
    public static string Commit { get; } = Assembly.GetEntryAssembly()?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+').ElementAtOrDefault(1) ?? "unknown";
}
