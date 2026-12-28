using Microsoft.Extensions.AI;

namespace AgentArchtecture.Agent;

/// <summary>
/// IChatClient falso para o projeto rodar sem chave de API nem custo.
/// Em produção, troque por Azure OpenAI/Foundry:
///   new AzureOpenAIClient(endpoint, credential).GetChatClient(deployment).AsIChatClient()
/// O agente do Microsoft Agent Framework não muda — ele só conhece IChatClient.
/// </summary>
public sealed class FakeChatClient(string routeName) : IChatClient
{
    public Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var prompt = messages.LastOrDefault()?.Text ?? string.Empty;
        var answer = ComposeAnswer(prompt);

        var response = new ChatResponse(new ChatMessage(ChatRole.Assistant, answer))
        {
            Usage = new UsageDetails
            {
                InputTokenCount = EstimateTokens(prompt),
                OutputTokenCount = EstimateTokens(answer),
            },
        };
        return Task.FromResult(response);
    }

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var response = await GetResponseAsync(messages, options, cancellationToken);
        yield return new ChatResponseUpdate(ChatRole.Assistant, response.Text);
    }

    public object? GetService(Type serviceType, object? serviceKey = null) => null;
    public void Dispose() { }

    private string ComposeAnswer(string prompt)
    {
        // Se o pipeline injetou contexto do RAG, responde ancorado nele.
        var marker = "[contexto]";
        var idx = prompt.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
        if (idx >= 0)
        {
            var context = prompt[(idx + marker.Length)..].Trim();
            var firstLine = context.Split('\n', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? context;
            return $"[{routeName}] Segundo a base de conhecimento: {firstLine}";
        }

        if (prompt.Contains("horário", StringComparison.OrdinalIgnoreCase))
            return $"[{routeName}] Nosso horário de atendimento é de segunda a sexta, das 8h às 18h.";

        return $"[{routeName}] Entendi. Posso ajudar com atendimento, credenciamento e status do seu pedido.";
    }

    internal static int EstimateTokens(string text) => Math.Max(1, text.Length / 4);
}
