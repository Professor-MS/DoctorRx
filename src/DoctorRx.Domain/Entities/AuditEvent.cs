using System;

namespace DoctorRx.Domain.Entities;

/// <summary>
/// Sealed, append-only audit trail entry recording operational events using IDs and timestamps only.
/// Never stores patient names, phone numbers, diagnoses, or medicine details.
/// </summary>
public class AuditEvent
{
    public long Id { get; set; }
    public DateTime UtcTimestamp { get; set; }
    public string EventType { get; set; } = string.Empty;
    public string EntityType { get; set; } = string.Empty;
    public string? EntityId { get; set; }
    public string Outcome { get; set; } = "Success";
    public string AppVersion { get; set; } = "0.1.0";
    public string? Actor { get; set; }
}
