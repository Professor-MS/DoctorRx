using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DoctorRx.Application.Interfaces;
using DoctorRx.Domain.Interfaces;
using Microsoft.Extensions.Logging;

namespace DoctorRx.Infrastructure.Services;

public class ProtectionStatusService : IProtectionStatusService
{
    private static readonly string[] CloudFolderMarkers =
    [
        "OneDrive",
        "Google Drive",
        "GoogleDrive",
        "Dropbox",
        "My Drive"
    ];

    private readonly IAppPaths _appPaths;
    private readonly IBackupService _backupService;
    private readonly IAutoBackupService _autoBackupService;
    private readonly IAppPreferencesService _preferencesService;
    private readonly IClock _clock;
    private readonly ILogger<ProtectionStatusService> _logger;

    public ProtectionStatusService(
        IAppPaths appPaths,
        IBackupService backupService,
        IAutoBackupService autoBackupService,
        IAppPreferencesService preferencesService,
        IClock clock,
        ILogger<ProtectionStatusService> logger)
    {
        _appPaths = appPaths;
        _backupService = backupService;
        _autoBackupService = autoBackupService;
        _preferencesService = preferencesService;
        _clock = clock;
        _logger = logger;
    }

    public bool IsPathInCloudSyncFolder(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        return CloudFolderMarkers.Any(marker =>
            path.Contains(marker, StringComparison.OrdinalIgnoreCase));
    }

    public async Task<ProtectionStatusReport> EvaluateAsync(CancellationToken cancellationToken = default)
    {
        var prefs = _preferencesService.GetPreferences();
        var backupSettings = _autoBackupService.GetSettings();
        int thresholdDays = Math.Max(1, prefs.ProtectionDaysThreshold);
        var cutoffUtc = _clock.UtcNow.AddDays(-thresholdDays);

        bool isLiveInCloud = IsPathInCloudSyncFolder(_appPaths.BaseDirectory) ||
                             IsPathInCloudSyncFolder(_appPaths.DatabasePath);

        string dbRoot = SafeGetPathRoot(_appPaths.DatabasePath);
        string targetDir = string.IsNullOrWhiteSpace(backupSettings.CustomPrimaryDirectory)
            ? _appPaths.BackupsDirectory
            : backupSettings.CustomPrimaryDirectory;

        bool isSameDrive = IsSameDrive(targetDir, dbRoot);
        bool isUnavailable = false;
        DateTime? latestExternalVerifiedUtc = null;

        try
        {
            if (!Directory.Exists(targetDir))
            {
                // Unplugged USB drive or missing folder
                string targetRoot = SafeGetPathRoot(targetDir);
                if (!string.IsNullOrEmpty(targetRoot) && !Directory.Exists(targetRoot))
                {
                    isUnavailable = true;
                }
            }
            else if (!isSameDrive)
            {
                var backups = await _backupService.GetAvailableBackupsAsync(targetDir, cancellationToken);
                foreach (var b in backups.OrderByDescending(x => x.CreatedAtUtc))
                {
                    if (b.CreatedAtUtc < cutoffUtc) break;

                    var verify = await _backupService.VerifyBackupAsync(b.FilePath, cancellationToken);
                    if (verify.IsValid)
                    {
                        latestExternalVerifiedUtc = b.CreatedAtUtc;
                        break;
                    }
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Backup protection check could not access destination directory.");
            isUnavailable = true;
        }

        bool isProtected = latestExternalVerifiedUtc.HasValue;
        bool isSnoozed = prefs.BackupReminderSnoozeUntilUtc.HasValue &&
                         prefs.BackupReminderSnoozeUntilUtc.Value > _clock.UtcNow;
        bool shouldShowReminder = !isProtected && !isSnoozed;

        string summary = isProtected
            ? $"Protected • Verified external backup on {latestExternalVerifiedUtc!.Value.ToLocalTime():dd MMM yyyy HH:mm}"
            : "Not Protected • No recent verified backup on a separate drive or cloud-synced folder";

        var warnings = new List<string>();
        if (isLiveInCloud)
        {
            warnings.Add("Warning: Your live database folder is inside a cloud-synced folder (OneDrive/Dropbox/Google Drive). SQLite databases should stay on a local drive; only backups should be placed in cloud-synced folders.");
        }
        if (isUnavailable)
        {
            warnings.Add("Backup drive or folder is currently unavailable (for example, an unplugged USB drive).");
        }
        else if (!isProtected)
        {
            warnings.Add(isSameDrive
                ? $"Backups are currently saved on the same drive ({dbRoot}) as your database. Choose a folder on another drive, USB stick, or cloud-synced folder."
                : $"No verified backup found within the last {thresholdDays} days in the external backup folder.");
        }

        return new ProtectionStatusReport(
            IsProtected: isProtected,
            IsLiveDataInCloudSyncFolder: isLiveInCloud,
            IsBackupTargetOnSameDrive: isSameDrive,
            IsBackupTargetUnavailable: isUnavailable,
            ShouldShowStartupReminder: shouldShowReminder,
            LatestVerifiedExternalBackupUtc: latestExternalVerifiedUtc,
            StatusSummary: summary,
            WarningMessage: warnings.Count > 0 ? string.Join(" ", warnings) : null
        );
    }

    private static string SafeGetPathRoot(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return string.Empty;
        try
        {
            return Path.GetPathRoot(Path.GetFullPath(path)) ?? string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }

    private static bool IsSameDrive(string? targetDir, string dbRoot)
    {
        string targetRoot = SafeGetPathRoot(targetDir);
        if (string.IsNullOrEmpty(targetRoot) || string.IsNullOrEmpty(dbRoot)) return false;
        return string.Equals(targetRoot, dbRoot, StringComparison.OrdinalIgnoreCase);
    }
}
