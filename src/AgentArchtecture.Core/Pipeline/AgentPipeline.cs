using AgentArchtecture.Agent;
using AgentArchtecture.Budget;
using AgentArchtecture.Cache;
using AgentArchtecture.Guardrails;
using AgentArchtecture.Hitl;
using AgentArchtecture.Mcp;
using AgentArchtecture.Rag;
using AgentArchtecture.Router;
using AgentArchtecture.Telemetry;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using System.ComponentModel;
using System.Diagnostics;

namespace AgentArchtecture.Pipeline;

/// <summary>
/// O diagrama inteiro em um pipeline:
/// Usuário → Guardrails → Token budget → Cache semântico → Router →
/// Agente (Microsoft Agent Framework) com RAG + ferramentas MCP →
/// Human in the Loop (ação irreversível) → Guardrails de saída.
/// </summary>
public sealed class AgentPipeline
{
    private readonly Guardrails.Guardrails _guardrails = new();
    // Com REDIS_CONNECTION (docker-compose), o budget é real no Redis;
    // sem a variável, cai para a versão em memória e roda em qualquer lugar.
    // Orçamento por usuário/hora. Padrão generoso para demonstração;
    // em produção, TOKEN_BUDGET é decisão de custo por plano/cliente.
    private static readonly int TokenBudgetLimit =
        int.TryParse(Environment.GetEnvironmentVariable("TOKEN_BUDGET"), out var limit) ? limit : 20_000;
    private readonly ITokenBudget _budget =
        Environment.GetEnvironmentVariable("REDIS_CONNECTION") is { Length: > 0 } redis
            ? new RedisTokenBudget(redis, TokenBudgetLimit, TimeSpan.FromHours(1))
            : new SlidingWindowTokenBudget(TokenBudgetLimit, TimeSpan.FromHours(1));
    private readonly SemanticCache _cache = new();
    private readonly LlmRouter _router = new();
    private readonly McpToolServer _mcp = new();
    private readonly HybridRag _rag;
    private readonly HashSet<string> _processedMessageIds = [];

    public AgentPipeline()
    {
        _rag = new HybridRag(
        [
            new("doc-1", "Horário de atendimento", "Atendemos de segunda a sexta, das 8h às 18h, pelo WhatsApp."),
            new("doc-2", "Credenciamento", "Para credenciamento, envie documento com foto e comprovante de endereço. A análise leva até 2 dias úteis."),
            new("doc-3", "Reemissão de cartão", "A reemissão de cartão exige confirmação do cliente e aprovação de um atendente antes da execução."),
            new("doc-4", "Elegibilidade", "A elegibilidade é consultada na API oficial em tempo real; nunca responda de memória."),
        ]);

        _mcp.Register(new ToolDefinition(
            "consultar_status", "Consulta o status de um pedido (somente leitura)",
            "status:read", ToolRisk.ReadOnly,
            pedido => $"Pedido {pedido}: em análise."));

        _mcp.Register(new ToolDefinition(
            "reemitir_cartao", "Reemite o cartão do cliente (irreversível)",
            "cartao:write", ToolRisk.IrreversibleWrite,
            cliente => $"Cartão reemitido para {cliente}."));
    }

    public McpToolServer Mcp => _mcp;
    public SemanticCache Cache => _cache;

    /// <summary>Módulo 1 — idempotência: mesma mensagem nunca processa duas vezes.</summary>
    public async Task<string> HandleMessageAsync(string messageId, string userId, string text)
    {
        using var activity = AgentTelemetry.ActivitySource.StartActivity("agent.handle_message");
        var stopwatch = Stopwatch.StartNew();
        AgentTelemetry.Messages.Add(1);

        if (!_processedMessageIds.Add(messageId))
            return "(duplicada ignorada — idempotência)";

        // Módulo 2 — guardrail de entrada
        var input = _guardrails.CheckInput(text);
        if (!input.Allowed)
        {
            AgentTelemetry.GuardrailBlocks.Add(1, 
                new KeyValuePair<string, object?>("stage", "input"));

            return $"Não posso ajudar com isso ({input.Reason}). Posso ajudar com atendimento e credenciamento.";
        }

        // Módulo 5 — cache semântico (só conhecimento estável)
        var cached = _cache.TryGet(input.SanitizedText);
        if (cached is not null) 
        { 
            AgentTelemetry.CacheHits.Add(1);
            return cached + " (cache semântico)"; 
        }

        // Módulo 3 — token budget
        var estimated = FakeChatClient.EstimateTokens(input.SanitizedText) + 200;
        if (!_budget.TryReserve(userId, estimated))
            return "Você atingiu o limite de uso desta hora. Um atendente humano pode continuar daqui.";

        // Módulo 9 — router de LLMs
        var decision = _router.Route(input.SanitizedText);

        // Módulo 6 — RAG híbrido injeta contexto ancorado
        var chunks = _rag.Search(input.SanitizedText);
        var prompt = chunks.Count == 0
            ? input.SanitizedText
            : $"{input.SanitizedText}\n[contexto]\n" +
              string.Join("\n", chunks.Select(c => $"- ({c.Document.Title}) {c.Document.Text}"));

        // Módulo 4 — agente do Microsoft Agent Framework.
        // USE_OLLAMA=true troca o modelo falso pelo Ollama local de verdade;
        // o pipeline inteiro (guardrails, budget, cache, RAG) continua igual.
        IChatClient chatClient =
            Environment.GetEnvironmentVariable("USE_OLLAMA") == "true"
                ? new OllamaChatClient(
                    Environment.GetEnvironmentVariable("OLLAMA_URL") ?? "http://localhost:11434",
                    Environment.GetEnvironmentVariable("OLLAMA_MODEL") ?? "llama3.2:3b")
                : new FakeChatClient(decision.Route.ToString());
        
        AIAgent agent = chatClient.AsAIAgent(
            instructions: "Você é um assistente de atendimento a clientes. Responda só com fatos do contexto ou das ferramentas. Se não souber, diga que não sabe e escale para humano.",
            name: "Eva",
            tools: [AIFunctionFactory.Create(ConsultarStatus)]);

        var response = await agent.RunAsync(prompt);
        var answer = response.Text;

        _budget.RegisterUsage(userId, estimated);
        AgentTelemetry.Tokens.Add(estimated,
                new KeyValuePair<string, object?>("route", decision.Route.ToString()));
                activity?.SetTag("agent.route", decision.Route.ToString());

        // Módulo 2 — guardrail de saída
        var output = _guardrails.CheckOutput(answer);
        if (!output.Allowed)
        {
            AgentTelemetry.GuardrailBlocks.Add(1,
                new KeyValuePair<string, object?>("stage", "output"));
            return "Não consegui formular uma resposta segura. Um atendente humano vai te ajudar.";
        }

        // Cacheia só resposta institucional curta (conhecimento estável)
        if (decision.Route == ModelRoute.Mini)
            _cache.Store(input.SanitizedText, output.SanitizedText);

        AgentTelemetry.Latency.Record(stopwatch.Elapsed.TotalMilliseconds);
        return output.SanitizedText + $" [rota: {decision.Route} — {decision.Reason}]";
    }


    /// <summary>
    /// Versão streaming para a API: emite a resposta em pedaços (SSE).
    /// Decisão de segurança: o guardrail de saída valida a resposta COMPLETA
    /// antes do primeiro pedaço sair — streaming token a token do modelo
    /// vazaria dado pessoal antes da validação. Em produção, a alternativa
    /// é guardrail incremental com janela de retenção.
    /// </summary>
    public async IAsyncEnumerable<string> HandleMessageStreamAsync(
        string messageId, 
        string userId, 
        string text, 
        CancellationToken cancellationToken = default)
    {
        var answer = await HandleMessageAsync(messageId, userId, text);
        foreach (var word in answer.Split(' '))
        {
            cancellationToken.ThrowIfCancellationRequested();
            yield return word + " ";
            await Task.Delay(10, cancellationToken);
        }
    }

    /// <summary>Módulos 7 + 8 — ferramenta irreversível via MCP só com aprovação humana.</summary>
    public string RequestCardReissue(
        string userId, 
        IReadOnlySet<string> scopes, 
        bool humanApproves)
    {
        var approval = new ApprovalRequest(
            "reemitir_cartao",
            $"Reemitir cartão do cliente {userId}",
            TimeSpan.FromMinutes(10));

        if (humanApproves) approval.Approve("atendente-42");
        else approval.Reject("atendente-42");

        var result = approval.ExecuteOnce(
            () => _mcp.Call(userId, scopes, "reemitir_cartao", userId));

        return result ?? $"Ação não executada (status: {approval.Status}).";
    }

    [Description("Consulta o status de um pedido pelo código.")]
    private string ConsultarStatus([Description("Código do pedido")] string pedido)
        => _mcp.Call("agente", new HashSet<string> { "status:read" }, "consultar_status", pedido);
}
