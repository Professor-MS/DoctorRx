using System;
using System.Threading;
using System.Threading.Tasks;
using DoctorRx.Domain.Interfaces;
using DoctorRx.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Data.Sqlite;

namespace DoctorRx.Infrastructure.Repositories;

public class UnitOfWork : IUnitOfWork
{
    private readonly DoctorRxDbContext _context;

    public IPatientRepository Patients { get; }
    public IPrescriptionRepository Prescriptions { get; }
    public IMedicineRepository Medicines { get; }
    public IDoctorRepository Doctors { get; }
    public IDraftRepository Drafts { get; }
    public IInvestigationRepository Investigations { get; }

    public UnitOfWork(
        DoctorRxDbContext context,
        IPatientRepository patients,
        IPrescriptionRepository prescriptions,
        IMedicineRepository medicines,
        IDoctorRepository doctors,
        IDraftRepository drafts,
        IInvestigationRepository? investigations = null)
    {
        _context = context;
        Patients = patients;
        Prescriptions = prescriptions;
        Medicines = medicines;
        Doctors = doctors;
        Drafts = drafts;
        Investigations = investigations ?? new InvestigationRepository(context);
    }

    public async Task<int> CommitAsync(CancellationToken cancellationToken = default)
    {
        return await _context.SaveChangesAsync(cancellationToken);
    }

    public void RecordAuditEvent(string eventType, string entityType, string? entityId = null, string outcome = "Success")
    {
        if (string.IsNullOrWhiteSpace(eventType)) return;
        _context.AuditEvents.Add(new DoctorRx.Domain.Entities.AuditEvent
        {
            UtcTimestamp = DateTime.UtcNow,
            EventType = eventType.Trim(),
            EntityType = string.IsNullOrWhiteSpace(entityType) ? "System" : entityType.Trim(),
            EntityId = string.IsNullOrWhiteSpace(entityId) ? null : (entityId.Trim().Length <= 64 ? entityId.Trim() : entityId.Trim()[..64]),
            Outcome = string.IsNullOrWhiteSpace(outcome) ? "Success" : outcome.Trim(),
            AppVersion = "0.1.0"
        });
    }

    public async Task<IDbTransactionScope> BeginWriteTransactionAsync(CancellationToken cancellationToken = default)
    {
        if (_context.Database.IsRelational())
        {
            var rawConn = _context.Database.GetDbConnection();
            if (rawConn is SqliteConnection sqliteConn)
            {
                if (sqliteConn.State != System.Data.ConnectionState.Open)
                {
                    await sqliteConn.OpenAsync(cancellationToken);
                }
                var sqliteTx = sqliteConn.BeginTransaction(deferred: false);
                var efTx = await _context.Database.UseTransactionAsync(sqliteTx, cancellationToken);
                if (efTx is null)
                {
                    throw new InvalidOperationException("Failed to bind SQLite transaction to EF Core DbContext.");
                }
                return new EfTransactionScope(efTx);
            }

            var tx = await _context.Database.BeginTransactionAsync(cancellationToken);
            return new EfTransactionScope(tx);
        }

        return new NoOpTransactionScope();
    }

    public async ValueTask DisposeAsync()
    {
        await _context.DisposeAsync();
        GC.SuppressFinalize(this);
    }

    public void Dispose()
    {
        _context.Dispose();
        GC.SuppressFinalize(this);
    }
}

internal sealed class NoOpTransactionScope : IDbTransactionScope
{
    public Task CommitAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    public Task RollbackAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    public void Dispose() { }
}

