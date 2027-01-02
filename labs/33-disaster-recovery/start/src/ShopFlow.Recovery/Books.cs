namespace ShopFlow.Recovery;

/// <summary>What one service believes about one order. Payment knows no product, Inventory knows no amount.</summary>
public sealed record Line(Guid Id, string? Product, int? Quantity, decimal? Amount, DateTimeOffset OrderedAt);

public enum Finding { NotReserved, ReservedForNobody, NotCharged, ChargedForNobody, OtherQuantity, OtherAmount }

public sealed record Difference(Finding Finding, Line Line);

public static class Books
{
    /// <summary>Every order should be in all three books, with the same numbers. Ordering is right when two of them disagree: it has talked to the customer.</summary>
    public static IReadOnlyList<Difference> Compare(IEnumerable<Line> orders, IEnumerable<Line> reservations, IEnumerable<Line> charges)
    {
        // TODO Lab 33 (4): find all six kinds of differences. Ordering is right when two books disagree.
        return [];
    }
}

public sealed record Plan(IReadOnlyList<Line> Reserve, int ForPeople, string? Refused)
{
    /// <summary>Only what is safe to do by machine: reserve what was ordered. Money and orders without an owner are for people.</summary>
    public static Plan For(IReadOnlyList<Difference> differences, int max)
    {
        Line[] reserve = [.. differences.Where(d => d.Finding == Finding.NotReserved).Select(d => d.Line).OrderBy(l => l.OrderedAt)];
        var refused = reserve.Length > max ? $"{reserve.Length} corrections are more than the limit of {max}. Is this really a hole, or is Inventory only late? If you are sure: --max {reserve.Length}" : null;
        return new(reserve, differences.Count - reserve.Length, refused);
    }
}
