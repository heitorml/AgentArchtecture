namespace AgentArchtecture.Router;

/// <summary>
/// Módulo 9 — Router de LLMs: classifica a tarefa e escolhe a rota.
/// Começa determinístico; só vira modelo quando a regra não der conta.
/// Meça custo/qualidade por rota (bakeoff) antes de otimizar.
/// </summary>
public enum ModelRoute { Mini, Main, Local }

public sealed record RouteDecision(ModelRoute Route, string Reason);

public sealed class LlmRouter
{
    private static readonly string[] SimpleSignals = ["horário", "onde fica", "obrigado", "oi", "bom dia"];
    private static readonly string[] SensitiveSignals = ["documento", "cpf", "senha", "dados pessoais"];

    public RouteDecision Route(string message)
    {
        var lower = message.ToLowerInvariant();

        if (SensitiveSignals.Any(lower.Contains))
            return new(ModelRoute.Local, "conteúdo sensível não sai da máquina");

        if (message.Length < 60 && SimpleSignals.Any(lower.Contains))
            return new(ModelRoute.Mini, "tarefa simples e curta: modelo barato");

        return new(ModelRoute.Main, "atendimento com raciocínio/ferramentas");
    }
}
