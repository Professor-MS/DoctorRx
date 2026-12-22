using System;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using DoctorRx.Application.Interfaces;
using DoctorRx.Domain.Interfaces;
using Microsoft.Extensions.Logging;

namespace DoctorRx.Infrastructure.Services;

public class AppPreferencesService : IAppPreferencesService
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly IFileSystem _fileSystem;
    private readonly ILogger<AppPreferencesService> _logger;
    private readonly string _filePath;

    public AppPreferencesService(
        IAppPaths appPaths,
        IFileSystem fileSystem,
        ILogger<AppPreferencesService> logger)
    {
        _fileSystem = fileSystem;
        _logger = logger;
        _filePath = Path.Combine(appPaths.BaseDirectory, "print-settings.json");
    }

    public AppPreferences GetPreferences()
    {
        try
        {
            if (_fileSystem.FileExists(_filePath))
            {
                var json = _fileSystem.ReadAllText(_filePath);
                var prefs = JsonSerializer.Deserialize<AppPreferences>(json);
                if (prefs != null)
                {
                    if (prefs.DefaultCopies < 1) prefs.DefaultCopies = 1;
                    if (prefs.ProtectionDaysThreshold < 1) prefs.ProtectionDaysThreshold = 7;
                    if (prefs.SharedPdfRetentionDays < 1) prefs.SharedPdfRetentionDays = 7;
                    if (string.IsNullOrWhiteSpace(prefs.WhatsAppCountryCode)) prefs.WhatsAppCountryCode = "92";
                    if (string.IsNullOrWhiteSpace(prefs.WhatsAppMessageTemplate))
                        prefs.WhatsAppMessageTemplate = "Prescription {RxNumber} issued on {Date} by {ClinicName}.";
                    return prefs;
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not load print/app preferences. Using defaults.");
        }

        return new AppPreferences();
    }

    public Task SavePreferencesAsync(AppPreferences preferences, CancellationToken cancellationToken = default)
    {
        if (preferences == null) throw new ArgumentNullException(nameof(preferences));
        var dir = Path.GetDirectoryName(_filePath);
        if (!string.IsNullOrEmpty(dir))
        {
            _fileSystem.CreateDirectory(dir);
        }

        var json = JsonSerializer.Serialize(preferences, JsonOptions);
        _fileSystem.WriteAllText(_filePath, json);
        _logger.LogInformation("Application print and sharing preferences saved.");
        return Task.CompletedTask;
    }
}
