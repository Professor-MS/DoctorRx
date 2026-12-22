using System;
using System.Threading;
using System.Threading.Tasks;

namespace DoctorRx.Application.Interfaces;

public record ProtectionStatusReport(
    bool IsProtected,
    bool IsLiveDataInCloudSyncFolder,
    bool IsBackupTargetOnSameDrive,
    bool IsBackupTargetUnavailable,
    bool ShouldShowStartupReminder,
    DateTime? LatestVerifiedExternalBackupUtc,
    string StatusSummary,
    string? WarningMessage
);

public interface IProtectionStatusService
{
    Task<ProtectionStatusReport> EvaluateAsync(CancellationToken cancellationToken = default);
    bool IsPathInCloudSyncFolder(string? path);
}
