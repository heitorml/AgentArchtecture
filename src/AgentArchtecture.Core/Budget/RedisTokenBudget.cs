using StackExchange.Redis;

namespace AgentArchtecture.Budget;

/// <summary>
/// Módulo 3 (peça real) — Token budget com janela deslizante no Redis.
/// Sorted set por usuário: score = timestamp, membro = "guid:tokens".
/// Ativado quando a variável REDIS_CONNECTION existe (docker-compose).
/// </summary>
public sealed class RedisTokenBudget : ITokenBudget, IDisposable
{
    private readonly ConnectionMultiplexer _redis;
    private readonly IDatabase _db;
    private readonly int _limitPerWindow;
    private readonly TimeSpan _window;

    public RedisTokenBudget(string connectionString, int limitPerWindow, TimeSpan window)
    {
        _redis = ConnectionMultiplexer.Connect(connectionString);
        _db = _redis.GetDatabase();
        _limitPerWindow = limitPerWindow;
        _window = window;
    }

    private static string Key(string userId) => $"token-budget:{userId}";

    public bool TryReserve(string userId, int estimatedTokens)
        => UsedInWindow(userId) + estimatedTokens <= _limitPerWindow;

    public void RegisterUsage(string userId, int actualTokens)
    {
        var key = Key(userId);
        var now = DateTimeOffset.UtcNow;
        _db.SortedSetAdd(key, $"{Guid.NewGuid():N}:{actualTokens}", now.ToUnixTimeMilliseconds());
        _db.KeyExpire(key, _window);
    }

    public int UsedInWindow(string userId)
    {
        var key = Key(userId);
        var cutoff = DateTimeOffset.UtcNow - _window;
        _db.SortedSetRemoveRangeByScore(key, double.NegativeInfinity, cutoff.ToUnixTimeMilliseconds());

        return _db.SortedSetRangeByRank(key)
            .Select(member => member.ToString().Split(':').Last())
            .Select(int.Parse)
            .Sum();
    }

    public void Dispose() => _redis.Dispose();
}
