namespace AgentArchtecture.Budget;

/// <summary>
/// Módulo 3 — Token budget com janela deslizante.
/// Aqui em memória para rodar sem infraestrutura; em produção, a mesma
/// interface é implementada com Redis (INCR + EXPIRE ou sorted sets).
/// </summary>
public interface ITokenBudget
{
    bool TryReserve(string userId, int estimatedTokens);
    void RegisterUsage(string userId, int actualTokens);
    int UsedInWindow(string userId);
}

public sealed class SlidingWindowTokenBudget(
    int limitPerWindow, 
    TimeSpan window) : ITokenBudget
{
    private readonly Dictionary<string, Queue<(DateTimeOffset At, int Tokens)>> _usage = new();
    private readonly Lock _lock = new();

    public bool TryReserve(string userId, int estimatedTokens)
        => UsedInWindow(userId) + estimatedTokens <= limitPerWindow;

    public void RegisterUsage(string userId, int actualTokens)
    {
        lock (_lock)
        {
            if (!_usage.TryGetValue(userId, out var queue))
                _usage[userId] = queue = new Queue<(DateTimeOffset, int)>();
            queue.Enqueue((DateTimeOffset.UtcNow, actualTokens));
        }
    }

    public int UsedInWindow(string userId)
    {
        lock (_lock)
        {
            if (!_usage.TryGetValue(userId, out var queue)) return 0;
            var cutoff = DateTimeOffset.UtcNow - window;
            while (queue.Count > 0 && queue.Peek().At < cutoff) queue.Dequeue();
            return queue.Sum(x => x.Tokens);
        }
    }
}
