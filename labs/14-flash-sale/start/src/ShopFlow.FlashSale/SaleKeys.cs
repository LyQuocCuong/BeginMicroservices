using StackExchange.Redis;

namespace ShopFlow.FlashSale;

/// <summary>
/// The keys of one sale. The braces are a hash tag: in Redis Cluster all of them live on the same node, and only then can one script use them.
/// </summary>
public sealed class SaleKeys(SaleSettings settings)
{
    private RedisKey Key(string name) => $"sale:{{{settings.Item}}}:{name}";

    public RedisKey Stock => Key("stock");         // string: phones left
    public RedisKey Buyers => Key("buyers");       // set: customers who were told "yours"
    public RedisKey Orders => Key("orders");       // stream: purchases on their way to PostgreSQL
    public RedisKey Closed => Key("closed");       // exists: nobody buys right now
    public RedisKey Lock => Key("lock");           // string: the owner of the lock, with a time limit
    public RedisKey Fence => Key("fence");         // string: counter, one number per lock that was granted
    public RedisKey Queue => Key("queue");         // hash: customer -> number in the waiting room
    public RedisKey QueueLast => Key("queue:last");
    public RedisKey QueueOpened => Key("queue:opened");   // Unix time in ms
    public RedisKey QueueOver => Key("queue:over");       // exists: sold out, go home

    public RedisKey[] All => [Stock, Buyers, Orders, Closed, Lock, Fence, Queue, QueueLast, QueueOpened, QueueOver];
}
