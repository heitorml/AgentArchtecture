using AgentArchtecture.Cache;

namespace AgentArchtecture.Rag;

/// <summary>
/// Módulo 6 — RAG híbrido: BM25 (lexical) + vetorial (semântico) + rerank.
/// Em produção, Azure AI Search faz isso pronto (hybrid + semantic ranker).
/// </summary>
public sealed record Document(string Id, string Title, string Text);
public sealed record RetrievedChunk(Document Document, double Score);

public sealed class HybridRag(IReadOnlyList<Document> documents)
{
    public IReadOnlyList<RetrievedChunk> Search(string query, int topK = 3)
    {
        var queryVector = SemanticCache.Embed(query);
        var queryTerms = queryVector.Keys.ToHashSet();

        var candidates = documents.Select(doc =>
        {
            var docVector = SemanticCache.Embed(doc.Title + " " + doc.Text);
            var vectorScore = SemanticCache.Cosine(queryVector, docVector);

            // BM25 simplificado: frequência dos termos da query no documento.
            var words = (doc.Title + " " + doc.Text).ToLowerInvariant()
                .Split([' ', '?', '.', ',', '!', ';', ':'], StringSplitOptions.RemoveEmptyEntries);
            var bm25 = queryTerms.Sum(term =>
            {
                var tf = words.Count(w => w == term);
                return tf == 0 ? 0 : tf / (tf + 1.2);
            });

            // Fusão dos dois rankings.
            return new RetrievedChunk(doc, vectorScore * 0.6 + bm25 * 0.4);
        })
        .Where(c => c.Score > 0.05)
        .OrderByDescending(c => c.Score)
        .Take(topK * 2)
        .ToList();

        // Rerank: bônus para termo exato no título (em produção, modelo reranker).
        return candidates
            .Select(c => c with
            {
                Score = c.Score + (queryTerms.Any(t => c.Document.Title.ToLowerInvariant().Contains(t)) ? 0.1 : 0)
            })
            .OrderByDescending(c => c.Score)
            .Take(topK)
            .ToList();
    }
}
