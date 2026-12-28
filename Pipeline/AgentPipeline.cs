using System.ComponentModel;
using AgentArchtecture.Agent;
using AgentArchtecture.Budget;
using AgentArchtecture.Cache;
using AgentArchtecture.Guardrails;
using AgentArchtecture.Hitl;
using AgentArchtecture.Mcp;
using AgentArchtecture.Rag;
using AgentArchtecture.Router;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;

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
    private readonly ITokenBudget _budget =
        Environment.GetEnvironmentVariable("REDIS_CONNECTION") is { Length: > 0 } redis
            ? new RedisTokenBudget(redis, 2_000, TimeSpan.FromHours(1))
            : new SlidingWindowTokenBudget(2_000, TimeSpan.FromHours(1));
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
        if (!_processedMessageIds.Add(messageId))
            return "(duplicada ignorada — idempotência)";

        // Módulo 2 — guardrail de entrada
        var input = _guardrails.CheckInput(text);
        if (!input.Allowed)
            return $"Não posso ajudar com isso ({input.Reason}). Posso ajudar com atendimento e credenciamento.";

        // Módulo 5 — cache semântico (só conhecimento estável)
        var cached = _cache.TryGet(input.SanitizedText);
        if (cached is not null) return cached + " (cache semântico)";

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

        // Módulo 4 — agente do Microsoft Agent Framework
        AIAgent agent = new FakeChatClient(decision.Route.ToString()).AsAIAgent(
            instructions: "Você é a Eva, assistente de atendimento. Responda só com fatos do contexto ou das ferramentas. Se não souber, diga que não sabe e escale para humano.",
            name: "Eva",
            tools: [AIFunctionFactory.Create(ConsultarStatus)]);

        var response = await agent.RunAsync(prompt);
        var answer = response.Text;

        _budget.RegisterUsage(userId, estimated);

        // Módulo 2 — guardrail de saída
        var output = _guardrails.CheckOutput(answer);
        if (!output.Allowed)
            return "Não consegui formular uma resposta segura. Um atendente humano vai te ajudar.";

        // Cacheia só resposta institucional curta (conhecimento estável)
        if (decision.Route == ModelRoute.Mini)
            _cache.Store(input.SanitizedText, output.SanitizedText);

        return output.SanitizedText + $" [rota: {decision.Route} — {decision.Reason}]";
    }

    /// <summary>Módulos 7 + 8 — ferramenta irreversível via MCP só com aprovação humana.</summary>
    public string RequestCardReissue(string userId, IReadOnlySet<string> scopes, bool humanApproves)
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
