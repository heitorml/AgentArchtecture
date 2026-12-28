using AgentArchtecture.Telemetry;
using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace AgentArchtecture.Telemetry;

/// <summary>
/// Observabilidade genérica via OpenTelemetry: o código emite traces, métricas
/// e logs no padrão OTLP e quem decide o destino é a configuração, não o código.
/// O mesmo binário integra com Datadog, Application Insights ou Kibana/Elastic
/// apontando OTEL_EXPORTER_OTLP_ENDPOINT para o coletor/agente de cada um.
/// Nunca registre pergunta, resposta ou dado pessoal em atributo de span —
/// telemetria também é superfície de vazamento (LGPD).
/// </summary>
public static class AgentTelemetry
{
    public const string SourceName = "AgentArchtecture";

    public static readonly ActivitySource ActivitySource = new(SourceName);
    private static readonly Meter Meter = new(SourceName);

    public static readonly Counter<long> Messages =
        Meter.CreateCounter<long>("agent.messages", description: "Mensagens processadas");
    public static readonly Counter<long> GuardrailBlocks =
        Meter.CreateCounter<long>("agent.guardrail.blocks", description: "Bloqueios de guardrail");
    public static readonly Counter<long> CacheHits =
        Meter.CreateCounter<long>("agent.cache.hits", description: "Hits do cache semântico");
    public static readonly Counter<long> Tokens =
        Meter.CreateCounter<long>("agent.tokens", description: "Tokens estimados consumidos");
    public static readonly Histogram<double> Latency =
        Meter.CreateHistogram<double>("agent.latency.ms", description: "Latência do pipeline");
}