using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace DoctorRx.Application.Interfaces;

public record AuditEventDto(
    long Id,
    DateTime UtcTimestamp,
    string EventType,
    string EntityType,
    string? EntityId,
    string Outcome,
    string AppVersion,
    string? Actor)
{
    public DateTime LocalTimestamp => UtcTimestamp.ToLocalTime();
}

public record AuditQueryCriteria(
    DateOnly? FromDate = null,
    DateOnly? ToDate = null,
    string? EventType = null,
    int PageSize = 100,
    long? BeforeId = null);

public interface IAuditService
{
    Task RecordAsync(
        string eventType,
        string entityType,
        string? entityId = null,
        string outcome = "Success",
        string? actor = null,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<AuditEventDto>> QueryAsync(
        AuditQueryCriteria criteria,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<string>> GetEventTypesAsync(CancellationToken cancellationToken = default);
}
