using System;
using System.Threading;
using System.Threading.Tasks;

namespace DoctorRx.Domain.Interfaces;

public interface IUnitOfWork : IAsyncDisposable, IDisposable
{
    IPatientRepository Patients { get; }
    IPrescriptionRepository Prescriptions { get; }
    IMedicineRepository Medicines { get; }
    IDoctorRepository Doctors { get; }
    IDraftRepository Drafts { get; }
    IInvestigationRepository Investigations { get; }

    Task<int> CommitAsync(CancellationToken cancellationToken = default);
    Task<IDbTransactionScope> BeginWriteTransactionAsync(CancellationToken cancellationToken = default);

    void RecordAuditEvent(string eventType, string entityType, string? entityId = null, string outcome = "Success") { }
}
