namespace AgentArchtecture.Hitl;

/// <summary>
/// Módulo 8 — Human in the Loop: ação irreversível só executa com aprovação
/// humana registrada, uma única vez (idempotência).
/// </summary>
public enum ApprovalStatus { Pending, Approved, Rejected, Executed, Expired }

public sealed class ApprovalRequest(string action, string summary, TimeSpan timeout)
{
    public Guid Id { get; } = Guid.NewGuid();
    public string Action { get; } = action;
    public string Summary { get; } = summary;
    public ApprovalStatus Status { get; private set; } = ApprovalStatus.Pending;
    public string? DecidedBy { get; private set; }
    public DateTimeOffset ExpiresAt { get; } = DateTimeOffset.UtcNow + timeout;

    public void Approve(string humanId)
    {
        if (Status != ApprovalStatus.Pending) return;
        if (DateTimeOffset.UtcNow > ExpiresAt) { Status = ApprovalStatus.Expired; return; }
        Status = ApprovalStatus.Approved;
        DecidedBy = humanId;
    }

    public void Reject(string humanId)
    {
        if (Status != ApprovalStatus.Pending) return;
        Status = ApprovalStatus.Rejected;
        DecidedBy = humanId;
    }

    /// <summary>Executa só se aprovado; segunda chamada não executa de novo.</summary>
    public string? ExecuteOnce(Func<string> action)
    {
        if (Status != ApprovalStatus.Approved) return null;
        Status = ApprovalStatus.Executed;
        return action();
    }
}
