using System;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.Input;
using DoctorRx.Application.DTOs;
using DoctorRx.Application.Interfaces;
using DoctorRx.Domain.Entities;
using DoctorRx.Domain.Interfaces;
using DoctorRx.Presentation.Printing;
using DoctorRx.Presentation.Services;
using Microsoft.Win32;

namespace DoctorRx.Presentation.ViewModels;

public class SettingsViewModel : ViewModelBase
{
    public override NavigationSection NavigationSection => NavigationSection.Settings;

    private readonly IBackupService _backupService;
    private readonly IRestoreService _restoreService;
    private readonly IAutoBackupService _autoBackupService;
    private readonly IDatabaseHealthService _healthService;
    private readonly IAppPaths _appPaths;
    private readonly IDialogService _dialogService;
    private readonly IClock _clock;
    private readonly IDoctorService? _doctorService;
    private readonly IBrandingImageService? _brandingImageService;
    private readonly IAppPreferencesService? _preferencesService;
    private readonly IPrintManager? _printManager;
    private readonly IProtectionStatusService? _protectionStatusService;
    private readonly IPinLockService? _pinLockService;
    private readonly IAuditService? _auditService;

    // App Lock / PIN fields
    private string _currentPinInput = string.Empty;
    private string _newPinInput = string.Empty;
    private string _confirmPinInput = string.Empty;
    private int _autoLockMinutes = 5;

    // Activity Log fields
    private string _selectedAuditEventType = "All";
    private DateTime? _auditFromDate;
    private DateTime? _auditToDate;

    private int _selectedTabIndex = 0;
    private string _databaseSizeText = "Calculating...";
    private string _freeSpaceText = "Calculating...";
    private string _healthSummary = "Database healthy";
    private string _healthBadgeColor = "#059669";
    private bool _isHealthy = true;
    private bool _isRunningBackup;
    private bool _isRunningRestore;
    private bool _isRunningHealthCheck;
    private string? _operationStatusMessage;

    // Settings fields
    private bool _autoBackupOnShutdown = true;
    private bool _autoBackupDaily = true;
    private string _customBackupDestination = string.Empty;
    private bool _isDestinationOnSameDrive;
    private int _keepDailyCount = 7;
    private int _keepWeeklyCount = 4;
    private int _keepMonthlyCount = 3;

    private BackupMetadataDto? _selectedBackup;

    // Protection status
    private bool _isProtected;
    private string _protectionStatusSummary = "Checking backup protection...";
    private string? _protectionWarningMessage;

    // Doctor Profile & Clinic Branding fields
    private DoctorDto? _activeDoctor;
    private string _doctorTitlePrefix = "Dr.";
    private string _doctorName = string.Empty;
    private string _doctorQualification = string.Empty;
    private string _doctorRegistrationLabel = "Reg. No.";
    private string _doctorRegistrationNumber = string.Empty;
    private string _doctorSpecialization = string.Empty;
    private string? _doctorPhone;
    private string? _doctorEmail;
    private string _clinicName = string.Empty;
    private string? _clinicAddress;
    private string? _clinicPhone;
    private string? _headerText;
    private string? _footerText;
    private BitmapImage? _logoPreview;
    private BitmapImage? _signaturePreview;

    // Prescription Layout fields
    private PreferredPaperKind _selectedPaperKind = PreferredPaperKind.A4;
    private double _customWidthMm = 210.0;
    private double _customHeightMm = 297.0;
    private PreferredMarginPreset _selectedMarginPreset = PreferredMarginPreset.Normal;
    private PrintedAdviceLanguage _selectedAdviceLanguage = PrintedAdviceLanguage.AsEntered;
    private int _defaultCopies = 1;
    private string? _selectedDefaultPrinter;
    private int _protectionDaysThreshold = 7;

    // WhatsApp Share settings
    private string _whatsAppCountryCode = "92";
    private string _whatsAppMessageTemplate = "Prescription {RxNumber} issued on {Date} by {ClinicName}.";
    private bool _whatsAppShowFirstUseExplanation = true;
    private int _sharedPdfRetentionDays = 7;

    public ObservableCollection<string> AvailablePrinters { get; } = new();

    public bool IsTabDoctorAndClinic => SelectedTabIndex == 0;
    public bool IsTabLayout => SelectedTabIndex == 1;
    public bool IsTabDatabase => SelectedTabIndex == 2;

    public int SelectedTabIndex
    {
        get => _selectedTabIndex;
        set
        {
            if (SetProperty(ref _selectedTabIndex, value))
            {
                OnPropertyChanged(nameof(IsTabDoctorAndClinic));
                OnPropertyChanged(nameof(IsTabLayout));
                OnPropertyChanged(nameof(IsTabDatabase));
            }
        }
    }

    public int SelectedAdviceLanguageIndex
    {
        get => (int)_selectedAdviceLanguage;
        set
        {
            if (value >= 0 && value <= 3)
            {
                _selectedAdviceLanguage = (PrintedAdviceLanguage)value;
                OnPropertyChanged();
            }
        }
    }

    public bool IsProtected { get => _isProtected; set => SetProperty(ref _isProtected, value); }
    public string ProtectionStatusSummary { get => _protectionStatusSummary; set => SetProperty(ref _protectionStatusSummary, value); }
    public string? ProtectionWarningMessage
    {
        get => _protectionWarningMessage;
        set
        {
            if (SetProperty(ref _protectionWarningMessage, value))
                OnPropertyChanged(nameof(HasProtectionWarning));
        }
    }
    public bool HasProtectionWarning => !string.IsNullOrWhiteSpace(ProtectionWarningMessage);

    public string DoctorTitlePrefix { get => _doctorTitlePrefix; set => SetProperty(ref _doctorTitlePrefix, value); }
    public string DoctorName { get => _doctorName; set => SetProperty(ref _doctorName, value); }
    public string DoctorQualification { get => _doctorQualification; set => SetProperty(ref _doctorQualification, value); }
    public string DoctorRegistrationLabel { get => _doctorRegistrationLabel; set => SetProperty(ref _doctorRegistrationLabel, value); }
    public string DoctorRegistrationNumber { get => _doctorRegistrationNumber; set => SetProperty(ref _doctorRegistrationNumber, value); }
    public string DoctorSpecialization { get => _doctorSpecialization; set => SetProperty(ref _doctorSpecialization, value); }
    public string? DoctorPhone { get => _doctorPhone; set => SetProperty(ref _doctorPhone, value); }
    public string? DoctorEmail { get => _doctorEmail; set => SetProperty(ref _doctorEmail, value); }
    public string ClinicName { get => _clinicName; set => SetProperty(ref _clinicName, value); }
    public string? ClinicAddress { get => _clinicAddress; set => SetProperty(ref _clinicAddress, value); }
    public string? ClinicPhone { get => _clinicPhone; set => SetProperty(ref _clinicPhone, value); }
    public string? HeaderText { get => _headerText; set => SetProperty(ref _headerText, value); }
    public string? FooterText { get => _footerText; set => SetProperty(ref _footerText, value); }
    public BitmapImage? LogoPreview { get => _logoPreview; set { if (SetProperty(ref _logoPreview, value)) OnPropertyChanged(nameof(HasLogo)); } }
    public BitmapImage? SignaturePreview { get => _signaturePreview; set { if (SetProperty(ref _signaturePreview, value)) OnPropertyChanged(nameof(HasSignature)); } }
    public bool HasLogo => LogoPreview != null;
    public bool HasSignature => SignaturePreview != null;

    public int SelectedPaperKindIndex
    {
        get => (int)_selectedPaperKind;
        set
        {
            var next = (PreferredPaperKind)Math.Clamp(value, 0, 2);
            if (SetProperty(ref _selectedPaperKind, next))
            {
                OnPropertyChanged(nameof(IsCustomPaperSize));
            }
        }
    }
    public bool IsCustomPaperSize => _selectedPaperKind == PreferredPaperKind.Custom;
    public double CustomWidthMm { get => _customWidthMm; set => SetProperty(ref _customWidthMm, value); }
    public double CustomHeightMm { get => _customHeightMm; set => SetProperty(ref _customHeightMm, value); }
    public int SelectedMarginPresetIndex
    {
        get => (int)_selectedMarginPreset;
        set => SetProperty(ref _selectedMarginPreset, (PreferredMarginPreset)Math.Clamp(value, 0, 2));
    }
    public int DefaultCopies { get => _defaultCopies; set => SetProperty(ref _defaultCopies, Math.Clamp(value, 1, 10)); }
    public string? SelectedDefaultPrinter { get => _selectedDefaultPrinter; set => SetProperty(ref _selectedDefaultPrinter, value); }
    public int ProtectionDaysThreshold { get => _protectionDaysThreshold; set => SetProperty(ref _protectionDaysThreshold, Math.Clamp(value, 1, 365)); }
    public string WhatsAppCountryCode { get => _whatsAppCountryCode; set => SetProperty(ref _whatsAppCountryCode, value); }
    public string WhatsAppMessageTemplate { get => _whatsAppMessageTemplate; set => SetProperty(ref _whatsAppMessageTemplate, value); }
    public bool WhatsAppShowFirstUseExplanation { get => _whatsAppShowFirstUseExplanation; set => SetProperty(ref _whatsAppShowFirstUseExplanation, value); }
    public int SharedPdfRetentionDays { get => _sharedPdfRetentionDays; set => SetProperty(ref _sharedPdfRetentionDays, Math.Clamp(value, 1, 365)); }

    public string DatabasePath => _appPaths.DatabasePath;
    public string BackupsDirectory => _appPaths.BackupsDirectory;
    public string AutoBackupsDirectory => _appPaths.AutoBackupsDirectory;

    public string DatabaseSizeText
    {
        get => _databaseSizeText;
        set => SetProperty(ref _databaseSizeText, value);
    }

    public string FreeSpaceText
    {
        get => _freeSpaceText;
        set => SetProperty(ref _freeSpaceText, value);
    }

    public string HealthSummary
    {
        get => _healthSummary;
        set => SetProperty(ref _healthSummary, value);
    }

    public string HealthBadgeColor
    {
        get => _healthBadgeColor;
        set => SetProperty(ref _healthBadgeColor, value);
    }

    public bool IsHealthy
    {
        get => _isHealthy;
        set => SetProperty(ref _isHealthy, value);
    }

    public bool IsRunningBackup
    {
        get => _isRunningBackup;
        set => SetProperty(ref _isRunningBackup, value);
    }

    public bool IsRunningRestore
    {
        get => _isRunningRestore;
        set => SetProperty(ref _isRunningRestore, value);
    }

    public bool IsRunningHealthCheck
    {
        get => _isRunningHealthCheck;
        set => SetProperty(ref _isRunningHealthCheck, value);
    }

    public string? OperationStatusMessage
    {
        get => _operationStatusMessage;
        set => SetProperty(ref _operationStatusMessage, value);
    }

    public bool AutoBackupOnShutdown
    {
        get => _autoBackupOnShutdown;
        set => SetProperty(ref _autoBackupOnShutdown, value);
    }

    public bool AutoBackupDaily
    {
        get => _autoBackupDaily;
        set => SetProperty(ref _autoBackupDaily, value);
    }

    public string CustomBackupDestination
    {
        get => _customBackupDestination;
        set
        {
            if (SetProperty(ref _customBackupDestination, value))
            {
                IsDestinationOnSameDrive = _autoBackupService.IsDestinationOnSameDriveAsDatabase(value);
            }
        }
    }

    public bool IsDestinationOnSameDrive
    {
        get => _isDestinationOnSameDrive;
        set => SetProperty(ref _isDestinationOnSameDrive, value);
    }

    public int KeepDailyCount
    {
        get => _keepDailyCount;
        set => SetProperty(ref _keepDailyCount, Math.Max(1, value));
    }

    public int KeepWeeklyCount
    {
        get => _keepWeeklyCount;
        set => SetProperty(ref _keepWeeklyCount, Math.Max(1, value));
    }

    public int KeepMonthlyCount
    {
        get => _keepMonthlyCount;
        set => SetProperty(ref _keepMonthlyCount, Math.Max(1, value));
    }

    public BackupMetadataDto? SelectedBackup
    {
        get => _selectedBackup;
        set => SetProperty(ref _selectedBackup, value);
    }

    public ObservableCollection<BackupMetadataDto> Backups { get; } = new();

    public ICommand BackupNowCommand { get; }
    public ICommand RefreshBackupsCommand { get; }
    public ICommand VerifyBackupCommand { get; }
    public ICommand RestoreBackupCommand { get; }
    public ICommand RestoreFromFileCommand { get; }
    public ICommand OpenFolderCommand { get; }
    public ICommand RunFullIntegrityCheckCommand { get; }
    public ICommand SaveBackupSettingsCommand { get; }
    public ICommand BrowseFolderCommand { get; }
    public ICommand SelectTabCommand { get; }
    public ICommand SaveDoctorProfileCommand { get; }
    public ICommand SaveClinicBrandingCommand { get; }
    public ICommand UploadLogoCommand { get; }
    public ICommand ClearLogoCommand { get; }
    public ICommand UploadSignatureCommand { get; }
    public ICommand ClearSignatureCommand { get; }
    public ICommand SaveLayoutSettingsCommand { get; }
    public ICommand SetOrChangePinCommand { get; }
    public ICommand RemovePinCommand { get; }
    public ICommand RefreshAuditLogCommand { get; }

    public ObservableCollection<AuditEventDto> AuditEvents { get; } = new();
    public ObservableCollection<string> AuditEventTypes { get; } = new() { "All" };

    public bool HasPinConfigured => _pinLockService?.HasPinConfigured ?? false;
    public string PinStatusText => HasPinConfigured ? "Application PIN is enabled" : "Application PIN is not set";
    public string CurrentPinInput { get => _currentPinInput; set => SetProperty(ref _currentPinInput, value); }
    public string NewPinInput { get => _newPinInput; set => SetProperty(ref _newPinInput, value); }
    public string ConfirmPinInput { get => _confirmPinInput; set => SetProperty(ref _confirmPinInput, value); }
    public int AutoLockMinutes { get => _autoLockMinutes; set => SetProperty(ref _autoLockMinutes, Math.Clamp(value, 1, 240)); }
    public string SelectedAuditEventType { get => _selectedAuditEventType; set { if (SetProperty(ref _selectedAuditEventType, value)) _ = LoadAuditLogAsync(); } }
    public DateTime? AuditFromDate { get => _auditFromDate; set { if (SetProperty(ref _auditFromDate, value)) _ = LoadAuditLogAsync(); } }
    public DateTime? AuditToDate { get => _auditToDate; set { if (SetProperty(ref _auditToDate, value)) _ = LoadAuditLogAsync(); } }

    public SettingsViewModel()
    {
        _backupService = null!;
        _restoreService = null!;
        _autoBackupService = null!;
        _healthService = null!;
        _appPaths = null!;
        _dialogService = null!;
        _clock = null!;

        BackupNowCommand = new RelayCommand(() => { });
        RefreshBackupsCommand = new RelayCommand(() => { });
        VerifyBackupCommand = new RelayCommand(() => { });
        RestoreBackupCommand = new RelayCommand(() => { });
        RestoreFromFileCommand = new RelayCommand(() => { });
        OpenFolderCommand = new RelayCommand(() => { });
        RunFullIntegrityCheckCommand = new RelayCommand(() => { });
        SaveBackupSettingsCommand = new RelayCommand(() => { });
        BrowseFolderCommand = new RelayCommand(() => { });
        SelectTabCommand = new RelayCommand<string>(_ => { });
        SaveDoctorProfileCommand = new RelayCommand(() => { });
        SaveClinicBrandingCommand = new RelayCommand(() => { });
        UploadLogoCommand = new RelayCommand(() => { });
        ClearLogoCommand = new RelayCommand(() => { });
        UploadSignatureCommand = new RelayCommand(() => { });
        ClearSignatureCommand = new RelayCommand(() => { });
        SaveLayoutSettingsCommand = new RelayCommand(() => { });
        SetOrChangePinCommand = new RelayCommand(() => { });
        RemovePinCommand = new RelayCommand(() => { });
        RefreshAuditLogCommand = new RelayCommand(() => { });
    }

    public SettingsViewModel(
        IBackupService backupService,
        IRestoreService restoreService,
        IAutoBackupService autoBackupService,
        IDatabaseHealthService healthService,
        IAppPaths appPaths,
        IDialogService dialogService,
        IClock clock,
        IDoctorService? doctorService = null,
        IBrandingImageService? brandingImageService = null,
        IAppPreferencesService? preferencesService = null,
        IPrintManager? printManager = null,
        IProtectionStatusService? protectionStatusService = null,
        IPinLockService? pinLockService = null,
        IAuditService? auditService = null)
    {
        _backupService = backupService;
        _restoreService = restoreService;
        _autoBackupService = autoBackupService;
        _healthService = healthService;
        _appPaths = appPaths;
        _dialogService = dialogService;
        _clock = clock;
        _doctorService = doctorService;
        _brandingImageService = brandingImageService;
        _preferencesService = preferencesService;
        _printManager = printManager;
        _protectionStatusService = protectionStatusService;
        _pinLockService = pinLockService;
        _auditService = auditService;

        BackupNowCommand = new AsyncRelayCommand(CreateManualBackupAsync);
        RefreshBackupsCommand = new AsyncRelayCommand(LoadBackupsAsync);
        VerifyBackupCommand = new AsyncRelayCommand<BackupMetadataDto>(VerifyBackupAsync);
        RestoreBackupCommand = new AsyncRelayCommand<BackupMetadataDto>(RestoreBackupAsync);
        RestoreFromFileCommand = new AsyncRelayCommand(RestoreFromFileAsync);
        OpenFolderCommand = new RelayCommand<string>(OpenFolderInExplorer);
        RunFullIntegrityCheckCommand = new AsyncRelayCommand(RunFullIntegrityCheckAsync);
        SaveBackupSettingsCommand = new AsyncRelayCommand(SaveSettingsAsync);
        BrowseFolderCommand = new RelayCommand(BrowseBackupFolder);
        SelectTabCommand = new RelayCommand<string>(tab =>
        {
            if (int.TryParse(tab, out int idx)) SelectedTabIndex = idx;
        });
        SaveDoctorProfileCommand = new AsyncRelayCommand(SaveDoctorAndBrandingAsync);
        SaveClinicBrandingCommand = new AsyncRelayCommand(SaveDoctorAndBrandingAsync);
        UploadLogoCommand = new AsyncRelayCommand(() => UploadBrandingImageAsync(BrandingImageKind.ClinicLogo));
        ClearLogoCommand = new AsyncRelayCommand(() => ClearBrandingImageAsync(BrandingImageKind.ClinicLogo));
        UploadSignatureCommand = new AsyncRelayCommand(() => UploadBrandingImageAsync(BrandingImageKind.DoctorSignature));
        ClearSignatureCommand = new AsyncRelayCommand(() => ClearBrandingImageAsync(BrandingImageKind.DoctorSignature));
        SaveLayoutSettingsCommand = new AsyncRelayCommand(SaveLayoutSettingsAsync);
        SetOrChangePinCommand = new AsyncRelayCommand(SetOrChangePinAsync);
        RemovePinCommand = new AsyncRelayCommand(RemovePinAsync);
        RefreshAuditLogCommand = new AsyncRelayCommand(LoadAuditLogAsync);
    }

    public override async Task InitializeAsync(object? parameter = null)
    {
        LoadSettings();
        LoadLayoutSettings();
        await LoadDoctorAndBrandingAsync();
        await RefreshHealthAndMetricsAsync();
        await LoadBackupsAsync();
        await RefreshProtectionStatusAsync();
        await LoadAuditLogAsync();
        OnPropertyChanged(nameof(HasPinConfigured));
        OnPropertyChanged(nameof(PinStatusText));
    }

    private void LoadSettings()
    {
        var settings = _autoBackupService.GetSettings();
        _autoBackupDaily = settings.AutoBackupEnabled;
        _customBackupDestination = settings.CustomPrimaryDirectory ?? string.Empty;
        _keepDailyCount = settings.DailyRetention;
        _keepWeeklyCount = settings.WeeklyRetention;
        _keepMonthlyCount = settings.MonthlyRetention;
        _isDestinationOnSameDrive = _autoBackupService.IsDestinationOnSameDriveAsDatabase(_customBackupDestination);

        OnPropertyChanged(nameof(AutoBackupDaily));
        OnPropertyChanged(nameof(CustomBackupDestination));
        OnPropertyChanged(nameof(KeepDailyCount));
        OnPropertyChanged(nameof(KeepWeeklyCount));
        OnPropertyChanged(nameof(KeepMonthlyCount));
        OnPropertyChanged(nameof(IsDestinationOnSameDrive));
    }

    private async Task SaveSettingsAsync()
    {
        try
        {
            var updated = new BackupSettings
            {
                AutoBackupEnabled = AutoBackupDaily,
                CustomPrimaryDirectory = string.IsNullOrWhiteSpace(CustomBackupDestination) ? null : CustomBackupDestination,
                DailyRetention = KeepDailyCount,
                WeeklyRetention = KeepWeeklyCount,
                MonthlyRetention = KeepMonthlyCount
            };

            await _autoBackupService.SaveSettingsAsync(updated);
            _dialogService.ShowInformation("Settings Saved", "Automatic backup and retention preferences have been updated.");
        }
        catch (Exception ex)
        {
            var refId = $"SET-SAV-{Guid.NewGuid().ToString("N")[..8].ToUpperInvariant()}";
            Serilog.Log.Error(ex, "Could not save backup preferences. ReferenceId: {RefId}", refId);
            _dialogService.ShowError("Save Failed", $"Could not save backup preferences. Please try again.\n\nReference ID: {refId}");
        }
    }

    private async Task RefreshHealthAndMetricsAsync()
    {
        try
        {
            if (File.Exists(_appPaths.DatabasePath))
            {
                var len = new FileInfo(_appPaths.DatabasePath).Length;
                DatabaseSizeText = $"{len / (1024.0 * 1024.0):F2} MB";
            }
            else
            {
                DatabaseSizeText = "0 MB (Fresh)";
            }

            var freeBytes = _healthService.GetAvailableFreeSpaceBytes();
            FreeSpaceText = freeBytes.HasValue
                ? $"{freeBytes.Value / (1024.0 * 1024.0 * 1024.0):F1} GB free"
                : "Unknown free space";

            var report = await _healthService.RunQuickCheckAsync();
            if (report.IsHealthy)
            {
                HealthSummary = "Database healthy";
                HealthBadgeColor = "#059669";
                IsHealthy = true;
            }
            else
            {
                HealthSummary = $"Integrity Warning: {report.ErrorDetails}";
                HealthBadgeColor = "#DC2626";
                IsHealthy = false;
            }
        }
        catch (Exception ex)
        {
            var refId = $"DB-CHK-{Guid.NewGuid().ToString("N")[..8].ToUpperInvariant()}";
            Serilog.Log.Error(ex, "Error inspecting database. ReferenceId: {RefId}", refId);
            HealthSummary = $"Unable to inspect database health (Ref: {refId})";
            HealthBadgeColor = "#DC2626";
            IsHealthy = false;
        }
    }

    private async Task LoadBackupsAsync()
    {
        try
        {
            Backups.Clear();
            var targetDir = string.IsNullOrWhiteSpace(CustomBackupDestination) ? _appPaths.BackupsDirectory : CustomBackupDestination;
            var list = await _backupService.GetAvailableBackupsAsync(targetDir);

            // Also include auto backups
            if (Directory.Exists(_appPaths.AutoBackupsDirectory))
            {
                var autoList = await _backupService.GetAvailableBackupsAsync(_appPaths.AutoBackupsDirectory);
                var combined = list.Concat(autoList).DistinctBy(b => b.FilePath).OrderByDescending(b => b.CreatedAtUtc);
                foreach (var b in combined)
                {
                    Backups.Add(b);
                }
            }
            else
            {
                foreach (var b in list)
                {
                    Backups.Add(b);
                }
            }

            if (Backups.Any())
            {
                SelectedBackup = Backups.First();
            }
        }
        catch (Exception ex)
        {
            var refId = $"BKP-LST-{Guid.NewGuid().ToString("N")[..8].ToUpperInvariant()}";
            Serilog.Log.Warning(ex, "Could not load backups list. ReferenceId: {RefId}", refId);
            _dialogService.ShowWarning("Backups Notice", $"Could not load the backups list. Please try again.\n\nReference ID: {refId}");
        }
    }

    private async Task CreateManualBackupAsync()
    {
        if (IsRunningBackup) return;

        try
        {
            IsRunningBackup = true;
            OperationStatusMessage = "Creating SQLite online backup snapshot...";

            var targetDir = string.IsNullOrWhiteSpace(CustomBackupDestination) ? _appPaths.BackupsDirectory : CustomBackupDestination;
            var result = await _backupService.CreateBackupAsync(targetDir);

            if (result.Success && result.BackupFilePath != null)
            {
                var fileInfo = new FileInfo(result.BackupFilePath);
                var sizeMb = fileInfo.Exists ? fileInfo.Length / (1024.0 * 1024.0) : 0;
                await LoadBackupsAsync();
                await RefreshHealthAndMetricsAsync();
                _dialogService.ShowInformation(
                    "Backup Complete",
                    $"Backup created successfully!\n\nFile: {Path.GetFileName(result.BackupFilePath)}\nSize: {sizeMb:F2} MB\nDestination: {targetDir}");
            }
            else
            {
                _dialogService.ShowError("Backup Failed", result.ErrorMessage ?? "Unknown backup error.");
            }
        }
        catch (Exception ex)
        {
            var refId = $"BKP-ERR-{Guid.NewGuid().ToString("N")[..8].ToUpperInvariant()}";
            Serilog.Log.Error(ex, "Manual backup failed. ReferenceId: {RefId}", refId);
            _dialogService.ShowError("Backup Error", $"Unable to create backup. Please check available disk space and permissions.\n\nReference ID: {refId}");
        }
        finally
        {
            IsRunningBackup = false;
            OperationStatusMessage = null;
        }
    }

    private async Task VerifyBackupAsync(BackupMetadataDto? backup)
    {
        if (backup == null) return;

        try
        {
            OperationStatusMessage = $"Verifying {backup.FileName}...";
            var verification = await _backupService.VerifyBackupAsync(backup.FilePath);

            if (verification.IsValid)
            {
                var manifest = backup.Manifest;
                var counts = manifest != null && manifest.TableRowCounts != null
                    ? string.Join("\n", manifest.TableRowCounts.Select(kv => $"  • {kv.Key}: {kv.Value} records"))
                    : "Table row counts matched";
                var checksum = manifest != null ? manifest.DatabaseSha256[..Math.Min(16, manifest.DatabaseSha256.Length)] : "Matched";
                var migration = manifest != null ? manifest.LatestMigrationId : "Verified";
                var created = manifest != null ? manifest.CreatedAtUtc.ToLocalTime().ToString("f") : backup.CreatedAtUtc.ToLocalTime().ToString("f");

                _dialogService.ShowInformation(
                    "Backup Verified",
                    $"The backup archive is valid and intact!\n\n" +
                    $"Status: {verification.StatusSummary}\n" +
                    $"SHA-256 Checksum: {checksum}...\n" +
                    $"Schema Migration: {migration}\n" +
                    $"Created: {created}\n\n" +
                    $"Database Content:\n{counts}");
            }
            else
            {
                _dialogService.ShowError(
                    "Verification Failed",
                    $"The backup archive failed verification checks:\n\n{verification.ErrorMessage}");
            }
        }
        catch (Exception ex)
        {
            var refId = $"BKP-VER-{Guid.NewGuid().ToString("N")[..8].ToUpperInvariant()}";
            Serilog.Log.Error(ex, "Backup verification failed. ReferenceId: {RefId}", refId);
            _dialogService.ShowError("Verification Error", $"Unable to verify the selected backup archive.\n\nReference ID: {refId}");
        }
        finally
        {
            OperationStatusMessage = null;
        }
    }

    private async Task RestoreBackupAsync(BackupMetadataDto? backup)
    {
        if (backup == null || IsRunningRestore) return;

        var validation = await _restoreService.ValidateBackupForRestoreAsync(backup.FilePath);
        if (!validation.CanRestore)
        {
            _dialogService.ShowError("Cannot Restore Backup", validation.Reason ?? "Validation check failed.");
            return;
        }

        string warning = validation.RequiresMigration
            ? "\n\nNote: This backup was created by an older schema version. DoctorRx will migrate the database forward automatically."
            : string.Empty;

        var confirmed = _dialogService.ShowConfirmation(
            "Confirm Database Restore",
            $"Restoring will replace the current database with the selected backup:\n\n" +
            $"File: {backup.FileName}\n" +
            $"Date: {backup.CreatedAtUtc.ToLocalTime():f}\n\n" +
            $"A safety copy of your current database will be created automatically before restoring.{warning}\n\n" +
            $"Do you want to proceed with this restore?");

        if (!confirmed) return;

        try
        {
            IsRunningRestore = true;
            OperationStatusMessage = "Restoring database from backup (creating pre-restore safety copy)...";

            var result = await _restoreService.RestoreFromBackupAsync(backup.FilePath);

            if (result.Success)
            {
                await RefreshHealthAndMetricsAsync();
                await LoadBackupsAsync();
                _dialogService.ShowInformation(
                    "Restore Completed",
                    $"Database has been restored successfully!\n\n" +
                    $"A safety copy of your previous data was preserved at:\n{result.SafetyBackupPath}");
            }
            else
            {
                _dialogService.ShowError(
                    "Restore Failed",
                    result.ErrorMessage ?? "Unknown error during restore.");
            }
        }
        catch (Exception ex)
        {
            var refId = $"RST-ERR-{Guid.NewGuid().ToString("N")[..8].ToUpperInvariant()}";
            Serilog.Log.Error(ex, "Database restore failed. ReferenceId: {RefId}", refId);
            _dialogService.ShowError("Restore Error", $"Unable to restore the database from this backup. Your existing data has been preserved.\n\nReference ID: {refId}");
        }
        finally
        {
            IsRunningRestore = false;
            OperationStatusMessage = null;
        }
    }

    private async Task RestoreFromFileAsync()
    {
        var openDialog = new OpenFileDialog
        {
            Title = "Select DoctorRx Backup Archive",
            Filter = "DoctorRx Backups (*.drxbackup)|*.drxbackup|ZIP Archives (*.zip)|*.zip|All Files (*.*)|*.*",
            InitialDirectory = _appPaths.BackupsDirectory
        };

        if (openDialog.ShowDialog() == true)
        {
            var filePath = openDialog.FileName;
            var fileInfo = new FileInfo(filePath);
            var metadata = new BackupMetadataDto(
                FilePath: filePath,
                FileName: fileInfo.Name,
                FileSizeBytes: fileInfo.Length,
                CreatedAtUtc: fileInfo.CreationTimeUtc,
                IsVerified: true,
                Manifest: null);

            await RestoreBackupAsync(metadata);
        }
    }

    private async Task RunFullIntegrityCheckAsync()
    {
        if (IsRunningHealthCheck) return;

        try
        {
            IsRunningHealthCheck = true;
            OperationStatusMessage = "Running SQLite PRAGMA integrity_check and verifying search tokens...";

            var report = await _healthService.RunFullIntegrityCheckAsync();

            if (report.IsHealthy)
            {
                HealthSummary = "Database healthy";
                HealthBadgeColor = "#059669";
                IsHealthy = true;

                _dialogService.ShowInformation(
                    "Database Check Passed",
                    $"Database check passed with no issues.\n\nDatabase size: {report.DatabaseSizeBytes / (1024.0 * 1024.0):F2} MB");
            }
            else
            {
                HealthSummary = $"Integrity Issues: {report.ErrorDetails}";
                HealthBadgeColor = "#DC2626";
                IsHealthy = false;

                _dialogService.ShowError(
                    "Integrity Issues Detected",
                    $"Database check reported errors:\n\n{report.ErrorDetails}");
            }
        }
        catch (Exception ex)
        {
            var refId = $"INT-ERR-{Guid.NewGuid().ToString("N")[..8].ToUpperInvariant()}";
            Serilog.Log.Error(ex, "Full integrity check failed. ReferenceId: {RefId}", refId);
            _dialogService.ShowError("Integrity Check Error", $"Unable to complete the database integrity check.\n\nReference ID: {refId}");
        }
        finally
        {
            IsRunningHealthCheck = false;
            OperationStatusMessage = null;
        }
    }

    private void OpenFolderInExplorer(string? folderPath)
    {
        var path = string.IsNullOrWhiteSpace(folderPath) ? _appPaths.BackupsDirectory : folderPath;
        if (!Directory.Exists(path))
        {
            Directory.CreateDirectory(path);
        }

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = path,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            var refId = $"DIR-ERR-{Guid.NewGuid().ToString("N")[..8].ToUpperInvariant()}";
            Serilog.Log.Warning(ex, "Could not open folder in Explorer. ReferenceId: {RefId}", refId);
            _dialogService.ShowWarning("Folder Error", $"Could not open the folder in Explorer.\n\nReference ID: {refId}");
        }
    }

    private void BrowseBackupFolder()
    {
        var openFolderDialog = new OpenFolderDialog
        {
            Title = "Select Backup Destination Directory",
            InitialDirectory = string.IsNullOrWhiteSpace(CustomBackupDestination) ? _appPaths.BackupsDirectory : CustomBackupDestination
        };

        if (openFolderDialog.ShowDialog() == true)
        {
            CustomBackupDestination = openFolderDialog.FolderName;
            IsDestinationOnSameDrive = _autoBackupService.IsDestinationOnSameDriveAsDatabase(CustomBackupDestination);
        }
    }

    private async Task LoadDoctorAndBrandingAsync()
    {
        if (_doctorService == null) return;
        _activeDoctor = await _doctorService.GetActiveDoctorAsync();
        if (_activeDoctor == null) return;

        DoctorTitlePrefix = _activeDoctor.TitlePrefix;
        DoctorName = _activeDoctor.Name;
        DoctorQualification = _activeDoctor.Qualification;
        DoctorRegistrationLabel = _activeDoctor.RegistrationLabel;
        DoctorRegistrationNumber = _activeDoctor.RegistrationNumber;
        DoctorSpecialization = _activeDoctor.Specialization;
        DoctorPhone = _activeDoctor.Phone;
        DoctorEmail = _activeDoctor.Email;
        ClinicName = _activeDoctor.ClinicName;
        ClinicAddress = _activeDoctor.ClinicAddress;
        ClinicPhone = _activeDoctor.ClinicPhone;
        HeaderText = _activeDoctor.HeaderText;
        FooterText = _activeDoctor.FooterText;

        if (_brandingImageService != null)
        {
            LogoPreview = _activeDoctor.LogoImageId.HasValue
                ? BytesToBitmapImage(await _brandingImageService.GetImageBytesAsync(_activeDoctor.LogoImageId.Value))
                : null;
            SignaturePreview = _activeDoctor.SignatureImageId.HasValue
                ? BytesToBitmapImage(await _brandingImageService.GetImageBytesAsync(_activeDoctor.SignatureImageId.Value))
                : null;
        }
    }

    private async Task SaveDoctorAndBrandingAsync()
    {
        if (_doctorService == null) return;
        if (_activeDoctor == null)
        {
            _activeDoctor = await _doctorService.GetActiveDoctorAsync();
        }
        if (_activeDoctor == null)
        {
            _dialogService.ShowWarning("Doctor Profile", "No active doctor profile found.");
            return;
        }

        var result = await _doctorService.UpdateDoctorAsync(new UpdateDoctorDto
        {
            Id = _activeDoctor.Id,
            TitlePrefix = DoctorTitlePrefix,
            Name = DoctorName,
            Qualification = DoctorQualification,
            RegistrationLabel = DoctorRegistrationLabel,
            RegistrationNumber = DoctorRegistrationNumber,
            Specialization = DoctorSpecialization,
            Phone = DoctorPhone,
            Email = DoctorEmail,
            ClinicName = ClinicName,
            ClinicAddress = ClinicAddress,
            ClinicPhone = ClinicPhone,
            HeaderText = HeaderText,
            FooterText = FooterText
        });

        if (result.IsSuccess)
        {
            _activeDoctor = result.Value;
            _dialogService.ShowInformation("Settings Saved", "Profile and clinic branding changes have been saved. Changes apply to new prescriptions only.");
        }
        else
        {
            _dialogService.ShowError("Validation Error", result.ErrorMessage ?? "Unable to save profile.");
        }
    }

    private async Task UploadBrandingImageAsync(BrandingImageKind kind)
    {
        if (_brandingImageService == null || _activeDoctor == null) return;

        var dlg = new OpenFileDialog
        {
            Filter = "Image Files (*.png;*.jpg;*.jpeg)|*.png;*.jpg;*.jpeg",
            Title = kind == BrandingImageKind.ClinicLogo ? "Select Clinic Logo (PNG or JPG)" : "Select Doctor Signature (PNG or JPG)"
        };

        if (dlg.ShowDialog() != true) return;

        var rawBytes = await File.ReadAllBytesAsync(dlg.FileName);
        var saveResult = await _brandingImageService.SaveDoctorImageAsync(_activeDoctor.Id, kind, rawBytes, dlg.FileName);
        if (saveResult.IsSuccess)
        {
            await LoadDoctorAndBrandingAsync();
            _dialogService.ShowInformation("Image Saved", "Image validated, downscaled, and stored securely inside the database.");
        }
        else
        {
            _dialogService.ShowError("Invalid Image", saveResult.ErrorMessage ?? "Could not save image.");
        }
    }

    private async Task ClearBrandingImageAsync(BrandingImageKind kind)
    {
        if (_brandingImageService == null || _activeDoctor == null) return;
        var result = await _brandingImageService.ClearDoctorImageAsync(_activeDoctor.Id, kind);
        if (result.IsSuccess)
        {
            await LoadDoctorAndBrandingAsync();
        }
    }

    private void LoadLayoutSettings()
    {
        AvailablePrinters.Clear();
        AvailablePrinters.Add("(System Print Dialog)");
        if (_printManager != null)
        {
            foreach (var p in _printManager.GetAvailablePrinters())
            {
                AvailablePrinters.Add(p);
            }
        }

        if (_preferencesService == null) return;
        var prefs = _preferencesService.GetPreferences();
        SelectedPaperKindIndex = (int)prefs.PaperKind;
        CustomWidthMm = prefs.CustomWidthMm;
        CustomHeightMm = prefs.CustomHeightMm;
        SelectedMarginPresetIndex = (int)prefs.MarginPreset;
        SelectedAdviceLanguageIndex = (int)prefs.PrintedAdviceLanguage;
        DefaultCopies = prefs.DefaultCopies;
        ProtectionDaysThreshold = prefs.ProtectionDaysThreshold;
        WhatsAppCountryCode = prefs.WhatsAppCountryCode;
        WhatsAppMessageTemplate = prefs.WhatsAppMessageTemplate;
        WhatsAppShowFirstUseExplanation = prefs.WhatsAppShowFirstUseExplanation;
        SharedPdfRetentionDays = prefs.SharedPdfRetentionDays;
        AutoLockMinutes = prefs.AutoLockMinutes;
        SelectedDefaultPrinter = string.IsNullOrWhiteSpace(prefs.DefaultPrinterName)
            ? "(System Print Dialog)"
            : prefs.DefaultPrinterName;
    }

    private async Task SaveLayoutSettingsAsync()
    {
        if (_preferencesService == null) return;
        try
        {
            var prefs = _preferencesService.GetPreferences();
            prefs.PaperKind = (PreferredPaperKind)SelectedPaperKindIndex;
            prefs.CustomWidthMm = Math.Clamp(CustomWidthMm, 80, 400);
            prefs.CustomHeightMm = Math.Clamp(CustomHeightMm, 100, 600);
            prefs.MarginPreset = (PreferredMarginPreset)SelectedMarginPresetIndex;
            prefs.PrintedAdviceLanguage = (PrintedAdviceLanguage)SelectedAdviceLanguageIndex;
            prefs.DefaultCopies = DefaultCopies;
            prefs.ProtectionDaysThreshold = ProtectionDaysThreshold;
            prefs.WhatsAppCountryCode = string.IsNullOrWhiteSpace(WhatsAppCountryCode) ? "92" : WhatsAppCountryCode.Trim();
            prefs.WhatsAppMessageTemplate = string.IsNullOrWhiteSpace(WhatsAppMessageTemplate)
                ? "Prescription {RxNumber} issued on {Date} by {ClinicName}."
                : WhatsAppMessageTemplate.Trim();
            prefs.WhatsAppShowFirstUseExplanation = WhatsAppShowFirstUseExplanation;
            prefs.SharedPdfRetentionDays = SharedPdfRetentionDays;
            prefs.AutoLockMinutes = AutoLockMinutes;
            prefs.DefaultPrinterName = string.IsNullOrWhiteSpace(SelectedDefaultPrinter) || SelectedDefaultPrinter == "(System Print Dialog)"
                ? null
                : SelectedDefaultPrinter;

            await _preferencesService.SavePreferencesAsync(prefs);
            if (_auditService != null)
            {
                await _auditService.RecordAsync("SettingsChanged", "Preferences");
            }
            await RefreshProtectionStatusAsync();
            _dialogService.ShowInformation("Layout Saved", "Prescription layout and print defaults have been saved.");
        }
        catch (Exception ex)
        {
            var refId = $"LAY-SAV-{Guid.NewGuid().ToString("N")[..8].ToUpperInvariant()}";
            Serilog.Log.Error(ex, "Could not save layout preferences. ReferenceId: {RefId}", refId);
            _dialogService.ShowError("Save Failed", $"Could not save layout preferences.\n\nReference ID: {refId}");
        }
    }

    private async Task RefreshProtectionStatusAsync()
    {
        if (_protectionStatusService == null) return;
        var report = await _protectionStatusService.EvaluateAsync();
        IsProtected = report.IsProtected;
        ProtectionStatusSummary = report.StatusSummary;
        ProtectionWarningMessage = report.WarningMessage;
    }

    private async Task SetOrChangePinAsync()
    {
        if (_pinLockService == null) return;
        if (string.IsNullOrWhiteSpace(NewPinInput) || NewPinInput.Trim().Length < 4)
        {
            _dialogService.ShowWarning("Invalid PIN", "PIN / password must be at least 4 characters.");
            return;
        }
        if (NewPinInput.Trim() != ConfirmPinInput.Trim())
        {
            _dialogService.ShowWarning("PIN Mismatch", "New PIN and confirmation do not match.");
            return;
        }

        var result = HasPinConfigured
            ? await _pinLockService.ChangePinAsync(CurrentPinInput, NewPinInput)
            : await _pinLockService.SetPinAsync(NewPinInput);

        if (!result.Success)
        {
            _dialogService.ShowError("PIN Update Failed", result.ErrorMessage ?? "Could not update PIN.");
            return;
        }

        if (_preferencesService != null)
        {
            var prefs = _preferencesService.GetPreferences();
            prefs.AutoLockMinutes = AutoLockMinutes;
            await _preferencesService.SavePreferencesAsync(prefs);
        }

        CurrentPinInput = string.Empty;
        NewPinInput = string.Empty;
        ConfirmPinInput = string.Empty;
        OnPropertyChanged(nameof(HasPinConfigured));
        OnPropertyChanged(nameof(PinStatusText));
        await LoadAuditLogAsync();

        _dialogService.ShowInformation(
            "Save Your One-Time Recovery Code",
            $"Application PIN saved.\n\nSave this one-time recovery code in a safe place:\n\n{result.RecoveryCode}\n\nNote: The PIN protects access to the DoctorRx app UI, not the underlying SQLite database file.");
    }

    private async Task RemovePinAsync()
    {
        if (_pinLockService == null || !HasPinConfigured) return;
        bool ok = await _pinLockService.RemovePinAsync(CurrentPinInput);
        if (!ok)
        {
            _dialogService.ShowError("Remove PIN Failed", "Current PIN is incorrect.");
            return;
        }

        CurrentPinInput = string.Empty;
        NewPinInput = string.Empty;
        ConfirmPinInput = string.Empty;
        OnPropertyChanged(nameof(HasPinConfigured));
        OnPropertyChanged(nameof(PinStatusText));
        await LoadAuditLogAsync();
        _dialogService.ShowInformation("PIN Removed", "Application PIN lock has been disabled.");
    }

    private async Task LoadAuditLogAsync()
    {
        if (_auditService == null) return;
        try
        {
            var types = await _auditService.GetEventTypesAsync();
            var prev = SelectedAuditEventType;
            AuditEventTypes.Clear();
            AuditEventTypes.Add("All");
            foreach (var t in types) AuditEventTypes.Add(t);
            _selectedAuditEventType = AuditEventTypes.Contains(prev) ? prev : "All";
            OnPropertyChanged(nameof(SelectedAuditEventType));

            var events = await _auditService.QueryAsync(new AuditQueryCriteria(
                FromDate: AuditFromDate.HasValue ? DateOnly.FromDateTime(AuditFromDate.Value) : null,
                ToDate: AuditToDate.HasValue ? DateOnly.FromDateTime(AuditToDate.Value) : null,
                EventType: SelectedAuditEventType,
                PageSize: 100));

            AuditEvents.Clear();
            foreach (var ev in events) AuditEvents.Add(ev);
        }
        catch
        {
            // Keep UI responsive if audit query fails
        }
    }

    private static BitmapImage? BytesToBitmapImage(byte[]? bytes)
    {
        if (bytes == null || bytes.Length == 0) return null;
        try
        {
            var img = new BitmapImage();
            using var ms = new MemoryStream(bytes);
            img.BeginInit();
            img.CacheOption = BitmapCacheOption.OnLoad;
            img.StreamSource = ms;
            img.EndInit();
            img.Freeze();
            return img;
        }
        catch
        {
            return null;
        }
    }
}
