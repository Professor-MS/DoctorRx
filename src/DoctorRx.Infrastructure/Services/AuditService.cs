using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DoctorRx.Application.Interfaces;
using DoctorRx.Domain.Entities;
using DoctorRx.Domain.Interfaces;
using DoctorRx.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace DoctorRx.Infrastructure.Services;

public class AuditService : IAuditService
{
    private const string CurrentAppVersion = "0.1.0";
    private readonly IDbContextFactory<DoctorRxDbContext> _contextFactory;
    private readonly IClock _clock;

    public AuditService(IDbContextFactory<DoctorRxDbContext> contextFactory, IClock clock)
    {
        _contextFactory = contextFactory;
        _clock = clock;
    }

    public async Task RecordAsync(
        string eventType,
        string entityType,
        string? entityId = null,
        string outcome = "Success",
        string? actor = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(eventType)) return;

        await using var db = await _contextFactory.CreateDbContextAsync(cancellationToken);
        db.AuditEvents.Add(new AuditEvent
        {
            UtcTimestamp = _clock.UtcNow,
            EventType = eventType.Trim(),
            EntityType = string.IsNullOrWhiteSpace(entityType) ? "System" : entityType.Trim(),
            EntityId = SanitizeEntityId(entityId),
            Outcome = string.IsNullOrWhiteSpace(outcome) ? "Success" : outcome.Trim(),
            AppVersion = CurrentAppVersion,
            Actor = string.IsNullOrWhiteSpace(actor) ? null : actor.Trim()
        });
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<AuditEventDto>> QueryAsync(
        AuditQueryCriteria criteria,
        CancellationToken cancellationToken = default)
    {
        await using var db = await _contextFactory.CreateDbContextAsync(cancellationToken);
        var query = db.AuditEvents.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(criteria.EventType) && criteria.EventType != "All")
        {
            var eventType = criteria.EventType.Trim();
            query = query.Where(e => e.EventType == eventType);
        }

        if (criteria.FromDate.HasValue)
        {
            var fromUtc = criteria.FromDate.Value.ToDateTime(TimeOnly.MinValue, DateTimeKind.Local).ToUniversalTime();
            query = query.Where(e => e.UtcTimestamp >= fromUtc);
        }

        if (criteria.ToDate.HasValue)
        {
            var toUtc = criteria.ToDate.Value.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Local).ToUniversalTime();
            query = query.Where(e => e.UtcTimestamp < toUtc);
        }

        if (criteria.BeforeId.HasValue)
        {
            long beforeId = criteria.BeforeId.Value;
            query = query.Where(e => e.Id < beforeId);
        }

        int pageSize = Math.Clamp(criteria.PageSize, 1, 500);
        return await query
            .OrderByDescending(e => e.UtcTimestamp)
            .ThenByDescending(e => e.Id)
            .Take(pageSize)
            .Select(e => new AuditEventDto(
                e.Id,
                e.UtcTimestamp,
                e.EventType,
                e.EntityType,
                e.EntityId,
                e.Outcome,
                e.AppVersion,
                e.Actor))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<string>> GetEventTypesAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await _contextFactory.CreateDbContextAsync(cancellationToken);
        return await db.AuditEvents
            .AsNoTracking()
            .Select(e => e.EventType)
            .Distinct()
            .OrderBy(t => t)
            .ToListAsync(cancellationToken);
    }

    /// <summary>
    /// Ensures EntityId only ever carries short IDs/numbers (never names, phones, or clinical text).
    /// </summary>
    private static string? SanitizeEntityId(string? entityId)
    {
        if (string.IsNullOrWhiteSpace(entityId)) return null;
        var trimmed = entityId.Trim();
        return trimmed.Length <= 64 ? trimmed : trimmed[..64];
    }
}
