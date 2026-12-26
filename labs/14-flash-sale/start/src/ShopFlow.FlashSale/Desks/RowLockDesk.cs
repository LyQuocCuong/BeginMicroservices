namespace ShopFlow.FlashSale.Desks;

/// <summary>Version 1, pessimistic: a row lock. Everybody stands in one line in front of one row, connection in hand.</summary>
public sealed class RowLockDesk(SaleDatabase database, ITrouble trouble) : ISaleDesk
{
    public Task<BuyOutcome> BuyAsync(long customerId, CancellationToken ct)
    {
        // TODO Lab 14 (1): NaiveDesk is the starting point. Read the stock in a way that makes the next customer wait until this one has committed.
        //   A row lock lives as long as its transaction, so the transaction has to begin BEFORE the read.
        //   Keep the two trouble steps: BeforeWrite after the stock check, BeforeCommit right before the commit.
        throw new NotImplementedException("TODO Lab 14 (1)");
    }
}
