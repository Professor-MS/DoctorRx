using System;
using System.Collections.Generic;

namespace DoctorRx.Application.DTOs;

public record BackupManifest(
    int FormatVersion,
    string AppVersion,
    string LatestMigrationId,
    DateTime CreatedAtUtc,
    Dictionary<string, int> TableRowCounts,
    string DatabaseSha256,
    long DatabaseSizeBytes
);

public record BackupResult(
    bool Success,
    string? BackupFilePath,
    string? ErrorMessage,
    BackupManifest? Manifest,
    bool IsVerified
);

public record BackupVerificationResult(
    bool IsValid,
    string StatusSummary,
    string? ErrorMessage,
    string? CheckedIntegrityPragma,
    string? CheckedForeignKeyPragma,
    bool HashMatched,
    bool RowCountsMatched
);

public record BackupMetadataDto(
    string FilePath,
    string FileName,
    long FileSizeBytes,
    DateTime CreatedAtUtc,
    bool IsVerified,
    BackupManifest? Manifest
)
{
    public DateTime CreatedAtLocal => CreatedAtUtc.ToLocalTime();
}

public record BackupContentSummary(
    bool IsValid,
    string? ErrorMessage,
    string? DoctorName,
    string? ClinicName,
    int PatientCount,
    int PrescriptionCount,
    DateTime CreatedAtUtc,
    string AppVersion
);
