namespace AgentArchtecture.Mcp;

/// <summary>
/// Módulo 7 — Servidor de ferramentas estilo MCP: registro, escopos,
/// menor privilégio e auditoria. Em produção, exponha via protocolo MCP
/// com autenticação; a regra de autorização continua sendo esta.
/// </summary>
public enum ToolRisk { ReadOnly, ReversibleWrite, IrreversibleWrite }

public sealed record ToolDefinition(
    string Name,
    string Description,
    string RequiredScope,
    ToolRisk Risk,
    Func<string, string> Execute);

public sealed record AuditEntry(DateTimeOffset At, string UserId, string Tool, bool Allowed, string Detail);

public sealed class McpToolServer
{
    private readonly Dictionary<string, ToolDefinition> _tools = new();
    public List<AuditEntry> Audit { get; } = [];

    public void Register(ToolDefinition tool) => _tools[tool.Name] = tool;

    public IReadOnlyList<ToolDefinition> ListTools() => _tools.Values.ToList();

    public string Call(string userId, IReadOnlySet<string> scopes, string toolName, string argument)
    {
        if (!_tools.TryGetValue(toolName, out var tool))
        {
            Audit.Add(new(DateTimeOffset.UtcNow, userId, toolName, false, "ferramenta inexistente"));
            return "erro: ferramenta inexistente";
        }

        if (!scopes.Contains(tool.RequiredScope))
        {
            Audit.Add(new(DateTimeOffset.UtcNow, userId, toolName, false, $"sem escopo {tool.RequiredScope}"));
            return "erro: sem permissão para esta ferramenta";
        }

        var result = tool.Execute(argument);
        Audit.Add(new(DateTimeOffset.UtcNow, userId, toolName, true, "executada"));
        return result;
    }
}
