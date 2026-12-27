using ShopFlow.Capacity;

namespace ShopFlow.Lab22.Tests;

public sealed class CapacityPlanTests
{
    private static readonly Resource Cpu = new("shop CPU", 0.012, 0.5, Scales: true);
    private static readonly Resource Database = new("PostgreSQL CPU", 0.003, 1, Scales: false);
    private static readonly Resource LongLock = new("invoice counter row", 0.024, 1, Scales: false);
    private static readonly Resource ShortLock = LongLock with { Demand = 0.0002 };
    private static readonly Policy Policy = new(Target: 0.6, Spare: 1);

    [Theory]
    [InlineData(10, 2)]                               // 0.4 replicas would do, but nobody can buy 0.4, and one may be missing
    [InlineData(25, 2)]                               // exactly 1, plus the spare one
    [InlineData(26, 3)]
    [InlineData(100, 5)]
    public void Replicas_keep_the_cpu_below_the_target_even_when_one_is_missing(double peak, int replicas)
    {
        var plan = CapacityPlan.For(peak, [Cpu, Database, ShortLock], Policy);

        plan.Replicas.ShouldBe(replicas);
        plan.Possible.ShouldBeTrue();
        Laws.Utilisation(peak, Cpu.Demand, Cpu.Units * (replicas - Policy.Spare)).ShouldBeLessThanOrEqualTo(Policy.Target + 0.0001);
    }

    [Fact]
    public void No_number_of_replicas_helps_against_one_shared_row()
    {
        var plan = CapacityPlan.For(100, [Cpu, Database, LongLock], Policy);

        plan.Possible.ShouldBeFalse();
        plan.Limit.ShouldBe(LongLock);
        plan.LimitAt.ShouldBe(25, 0.001);             // 60% of 41.7
    }

    [Fact]
    public void After_the_row_the_database_is_the_next_limit()
    {
        var plan = CapacityPlan.For(100, [Cpu, Database, ShortLock], Policy);

        plan.Limit.ShouldBe(Database);
        plan.LimitAt.ShouldBe(200, 0.001);
    }

    [Fact]
    public void The_first_to_break_moves_when_replicas_are_added()
    {
        CapacityPlan.FirstToBreak([Cpu, Database, LongLock], 2).ShouldSatisfyAllConditions(x => x.Resource.ShouldBe(LongLock), x => x.At.ShouldBe(41.67, 0.01));
        CapacityPlan.FirstToBreak([Cpu, Database, ShortLock], 1).ShouldSatisfyAllConditions(x => x.Resource.ShouldBe(Cpu), x => x.At.ShouldBe(41.67, 0.01));
        CapacityPlan.FirstToBreak([Cpu, Database, ShortLock], 20).ShouldSatisfyAllConditions(x => x.Resource.ShouldBe(Database), x => x.At.ShouldBe(333.3, 0.1));
    }
}
