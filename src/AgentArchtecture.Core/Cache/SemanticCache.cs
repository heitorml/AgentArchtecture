namespace AgentArchtecture.Cache;

/// <summary>
/// Módulo 5 — Cache semântico.
/// Embedding didático (bag-of-words normalizado); em produção, troque por
/// embedding real (Azure OpenAI) + índice vetorial. Só conhecimento estável
/// entra no cache — nunca dado pessoal ou transacional.
/// </summary>
public sealed class SemanticCache(double threshold = 0.85, TimeSpan? ttl = null)
{
    private readonly List<(
        string Question, 
        Dictionary<string, double> Vector, 
        string Answer, 
        DateTimeOffset Expires)> _entries = [];
    private readonly TimeSpan _ttl = ttl ?? TimeSpan.FromHours(1);

    public int Hits { get; private set; }
    public int Misses { get; private set; }

    public string? TryGet(string question)
    {
        var vector = Embed(question);
        var now = DateTimeOffset.UtcNow;
        _entries.RemoveAll(e => e.Expires < now);

        var best = _entries
            .Select(e => (e.Answer, Score: Cosine(vector, e.Vector)))
            .OrderByDescending(x => x.Score)
            .FirstOrDefault();

        if (best.Score >= threshold) { Hits++; return best.Answer; }
        Misses++;
        return null;
    }

    public void Store(string question, string answer)
        => _entries.Add((question, Embed(question), answer, DateTimeOffset.UtcNow + _ttl));

    internal static Dictionary<string, double> Embed(string text)
    {
        var tokens = text.ToLowerInvariant()
            .Split([' ', '?', '.', ',', '!', ';', ':'], StringSplitOptions.RemoveEmptyEntries);
        var vector = new Dictionary<string, double>();
        foreach (var token in tokens) vector[token] = vector.GetValueOrDefault(token) + 1;
        var norm = Math.Sqrt(vector.Values.Sum(v => v * v));
        if (norm > 0) foreach (var key in vector.Keys.ToList()) vector[key] /= norm;
        return vector;
    }

    internal static double Cosine(Dictionary<string, double> a, Dictionary<string, double> b)
        => a.Sum(kv => kv.Value * b.GetValueOrDefault(kv.Key));
}
