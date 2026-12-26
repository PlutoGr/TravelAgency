namespace TravelAgency.Supplier.Adapters.DemoAggregator;

/// <summary>Детерминированный хеш без случайного зерна процесса.</summary>
internal static class StableHash
{
    public static uint Of(int seed, string text)
    {
        unchecked
        {
            var hash = 2166136261u;
            hash = (hash ^ (uint)seed) * 16777619u;
            foreach (var c in text)
                hash = (hash ^ c) * 16777619u;
            return hash;
        }
    }

    public static int Mod(int seed, string text, int modulo)
        => (int)(Of(seed, text) % (uint)modulo);
}
