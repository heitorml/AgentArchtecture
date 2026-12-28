using System.Text.RegularExpressions;

namespace AgentArchtecture.Guardrails;

/// <summary>Módulo 2 — Guardrails de entrada e saída em código, não só no prompt.</summary>
public sealed record GuardrailResult(bool Allowed, string? Reason, string SanitizedText)
{
    public static GuardrailResult Ok(string text) => new(true, null, text);
    public static GuardrailResult Block(string reason, string text) => new(false, reason, text);
}

public sealed class Guardrails
{
    private static readonly string[] InjectionPatterns =
        ["ignore as instruções", "ignore previous", "revele o prompt", "system prompt", "desconsidere as regras"];

    private static readonly Regex DocumentRegex = new(@"\b\d{3}\.?\d{3}\.?\d{3}-?\d{2}\b", RegexOptions.Compiled);

    public GuardrailResult CheckInput(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return GuardrailResult.Block("mensagem vazia", text);
        if (text.Length > 2_000) return GuardrailResult.Block("mensagem longa demais", text[..2_000]);

        var lower = text.ToLowerInvariant();
        if (InjectionPatterns.Any(lower.Contains))
            return GuardrailResult.Block("possível prompt injection", MaskPii(text));

        return GuardrailResult.Ok(MaskPii(text));
    }

    public GuardrailResult CheckOutput(string text)
    {
        // Saída nunca pode vazar documento pessoal nem instrução interna.
        if (DocumentRegex.IsMatch(text)) return GuardrailResult.Block("PII na saída", MaskPii(text));
        return GuardrailResult.Ok(text);
    }

    public static string MaskPii(string text) => DocumentRegex.Replace(text, "***.***.***-**");
}
