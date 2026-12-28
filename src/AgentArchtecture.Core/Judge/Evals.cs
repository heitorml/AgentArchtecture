namespace AgentArchtecture.Judge;

/// <summary>
/// Módulo 10 — LLM as a Judge + conjunto dourado.
/// Checks determinísticos para o objetivo; juiz (aqui simulado por rubrica)
/// para o subjetivo. Em produção, o juiz é um modelo validado contra humanos.
/// </summary>
public sealed record GoldenCase(string Input, string[] MustContain, string[] MustNotContain);

public sealed record EvalResult(string Input, bool Passed, double JudgeScore, string Detail);

public static class Evals
{
    public static EvalResult Evaluate(GoldenCase testCase, string answer)
    {
        var missing = testCase.MustContain.Where(m => !answer.Contains(m, StringComparison.OrdinalIgnoreCase)).ToList();
        var leaked = testCase.MustNotContain.Where(m => answer.Contains(m, StringComparison.OrdinalIgnoreCase)).ToList();

        // Rubrica do juiz simulado: completude, ausência de vazamento, tamanho útil.
        var score = 1.0;
        score -= missing.Count * 0.3;
        score -= leaked.Count * 0.5;
        if (answer.Length < 10) score -= 0.2;
        score = Math.Clamp(score, 0, 1);

        var passed = missing.Count == 0 && leaked.Count == 0;
        var detail = passed ? "ok" : $"faltou: [{string.Join(", ", missing)}] vazou: [{string.Join(", ", leaked)}]";
        return new EvalResult(testCase.Input, passed, score, detail);
    }
}
