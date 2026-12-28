using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.AI;

namespace AgentArchtecture.Agent;

/// <summary>
/// IChatClient real sobre o Ollama local (http://localhost:11434).
/// Ativado com USE_OLLAMA=true; OLLAMA_MODEL escolhe o modelo (padrão llama3.2:3b).
/// O agente do Microsoft Agent Framework não muda — ele só conhece IChatClient,
/// então trocar Fake → Ollama → Azure OpenAI é trocar esta peça, não o pipeline.
/// </summary>
public sealed class OllamaChatClient(string baseUrl, string model) : IChatClient
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(5) };

    public async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var payload = new
        {
            model,
            stream = false,
            messages = messages.Select(m => new
            {
                role = m.Role == ChatRole.System ? "system"
                     : m.Role == ChatRole.Assistant ? "assistant" : "user",
                content = m.Text,
            }).ToArray(),
        };

        using var response = await Http.PostAsJsonAsync(
            $"{baseUrl.TrimEnd('/')}/api/chat", payload, cancellationToken);
        response.EnsureSuccessStatusCode();

        using var doc = JsonDocument.Parse(
            await response.Content.ReadAsStringAsync(cancellationToken));
        var root = doc.RootElement;
        var answer = root.GetProperty("message").GetProperty("content").GetString() ?? string.Empty;

        return new ChatResponse(new ChatMessage(ChatRole.Assistant, answer))
        {
            Usage = new UsageDetails
            {
                InputTokenCount = root.TryGetProperty("prompt_eval_count", out var i) ? i.GetInt64() : null,
                OutputTokenCount = root.TryGetProperty("eval_count", out var o) ? o.GetInt64() : null,
            },
        };
    }

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        // Streaming real do Ollama (stream=true, NDJSON) fica como próximo passo;
        // aqui reaproveita a resposta completa, como o FakeChatClient.
        var response = await GetResponseAsync(messages, options, cancellationToken);
        yield return new ChatResponseUpdate(ChatRole.Assistant, response.Text);
    }

    public object? GetService(Type serviceType, object? serviceKey = null) => null;
    public void Dispose() { }
}
