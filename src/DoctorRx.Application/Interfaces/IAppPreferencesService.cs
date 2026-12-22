using System;
using System.Threading;
using System.Threading.Tasks;

namespace DoctorRx.Application.Interfaces;

public enum PreferredPaperKind
{
    A4 = 0,
    A5 = 1,
    Custom = 2
}

public enum PreferredMarginPreset
{
    Normal = 0,
    Narrow = 1,
    Wide = 2
}

public enum PrintedAdviceLanguage
{
    AsEntered = 0,
    UrduAndEnglish = 1,
    UrduOnly = 2,
    EnglishOnly = 3
}

public class AppPreferences
{
    // Prescription Layout / Print Defaults
    public PreferredPaperKind PaperKind { get; set; } = PreferredPaperKind.A4;
    public double CustomWidthMm { get; set; } = 210.0;
    public double CustomHeightMm { get; set; } = 297.0;
    public PreferredMarginPreset MarginPreset { get; set; } = PreferredMarginPreset.Normal;
    public int DefaultCopies { get; set; } = 1;
    public string? DefaultPrinterName { get; set; }
    public PrintedAdviceLanguage PrintedAdviceLanguage { get; set; } = PrintedAdviceLanguage.AsEntered;

    // Disaster Recovery & Reminder Settings
    public int ProtectionDaysThreshold { get; set; } = 7;
    public DateTime? BackupReminderSnoozeUntilUtc { get; set; }

    // WhatsApp Share Settings (Part F)
    public string WhatsAppCountryCode { get; set; } = "92";
    public string WhatsAppMessageTemplate { get; set; } = "Prescription {RxNumber} issued on {Date} by {ClinicName}.";
    public bool WhatsAppShowFirstUseExplanation { get; set; } = true;
    public int SharedPdfRetentionDays { get; set; } = 7;

    // Application PIN / Auto-Lock Settings (Part I)
    public string? PinHash { get; set; }
    public string? RecoveryCodeHash { get; set; }
    public int AutoLockMinutes { get; set; } = 5;
}

public interface IAppPreferencesService
{
    AppPreferences GetPreferences();
    Task SavePreferencesAsync(AppPreferences preferences, CancellationToken cancellationToken = default);
}
