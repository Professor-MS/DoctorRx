using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.Input;
using DoctorRx.Application.DTOs;
using DoctorRx.Application.Interfaces;
using DoctorRx.Domain.Entities;
using DoctorRx.Presentation.Printing;
using DoctorRx.Presentation.Services;
using Microsoft.Win32;

namespace DoctorRx.Presentation.ViewModels;

public class FirstRunWizardViewModel : ViewModelBase
{
    private readonly IDoctorService _doctorService;
    private readonly IBrandingImageService _brandingImageService;
    private readonly IAppPreferencesService _preferencesService;
    private readonly IAutoBackupService _autoBackupService;
    private readonly IBackupService _backupService;
    private readonly IRestoreService _restoreService;
    private readonly IPrintManager _printManager;
    private readonly IDialogService _dialogService;
    private readonly IAppPaths _appPaths;
    private readonly IPinLockService? _pinLockService;
    private readonly IAuditService? _auditService;

    private string _optionalPin = string.Empty;
    private string _optionalPinConfirm = string.Empty;
    private bool _skipBackupChosen;

    private int _currentStep = 0; // 0=Welcome, 1=Doctor/Clinic, 2=Logo/Sig, 3=Layout, 4=Backup, 5=RestoreConfirm
    private string? _errorMessage;

    // Step 1: Doctor & Clinic
    public string TitlePrefix { get; set; } = "Dr.";
    public string DoctorName { get; set; } = string.Empty;
    public string Qualification { get; set; } = string.Empty;
    public string RegistrationLabel { get; set; } = "Reg. No.";
    public string RegistrationNumber { get; set; } = string.Empty;
    public string Specialization { get; set; } = string.Empty;
    public string ClinicName { get; set; } = string.Empty;
    public string? ClinicPhone { get; set; }
    public string? ClinicAddress { get; set; }

    // Step 2: Optional Logo & Signature
    private byte[]? _pendingLogoBytes;
    private string? _pendingLogoFileName;
    private byte[]? _pendingSigBytes;
    private string? _pendingSigFileName;
    private BitmapImage? _logoPreview;
    private BitmapImage? _signaturePreview;

    // Step 3: Layout
    private int _selectedPaperKindIndex = 0;
    private string? _selectedDefaultPrinter;
    public ObservableCollection<string> AvailablePrinters { get; } = new();

    // Step 4: Backup
    private string _backupFolder = string.Empty;
    private string _backupLocationNote = "Choose a folder on another drive, USB stick, or a cloud-synced folder (OneDrive, Google Drive, Dropbox).";

    // Step 5: Restore from backup
    private string? _selectedBackupFilePath;
    private BackupContentSummary? _backupSummary;

    public event Action<bool>? WizardCompleted;

    public int CurrentStep
    {
        get => _currentStep;
        set
        {
            if (SetProperty(ref _currentStep, value))
            {
                OnPropertyChanged(nameof(IsStepWelcome));
                OnPropertyChanged(nameof(IsStepDoctor));
                OnPropertyChanged(nameof(IsStepBranding));
                OnPropertyChanged(nameof(IsStepLayout));
                OnPropertyChanged(nameof(IsStepBackup));
                OnPropertyChanged(nameof(IsStepRestore));
                OnPropertyChanged(nameof(IsStepPin));
            }
        }
    }

    public bool IsStepWelcome => CurrentStep == 0;
    public bool IsStepDoctor => CurrentStep == 1;
    public bool IsStepBranding => CurrentStep == 2;
    public bool IsStepLayout => CurrentStep == 3;
    public bool IsStepBackup => CurrentStep == 4;
    public bool IsStepRestore => CurrentStep == 5;
    public bool IsStepPin => CurrentStep == 6;

    public string OptionalPin { get => _optionalPin; set => SetProperty(ref _optionalPin, value); }
    public string OptionalPinConfirm { get => _optionalPinConfirm; set => SetProperty(ref _optionalPinConfirm, value); }

    public string? ErrorMessage
    {
        get => _errorMessage;
        set { if (SetProperty(ref _errorMessage, value)) OnPropertyChanged(nameof(HasError)); }
    }
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);

    public BitmapImage? LogoPreview { get => _logoPreview; set { if (SetProperty(ref _logoPreview, value)) OnPropertyChanged(nameof(HasLogo)); } }
    public BitmapImage? SignaturePreview { get => _signaturePreview; set { if (SetProperty(ref _signaturePreview, value)) OnPropertyChanged(nameof(HasSignature)); } }
    public bool HasLogo => LogoPreview != null;
    public bool HasSignature => SignaturePreview != null;

    public int SelectedPaperKindIndex { get => _selectedPaperKindIndex; set => SetProperty(ref _selectedPaperKindIndex, value); }
    public string? SelectedDefaultPrinter { get => _selectedDefaultPrinter; set => SetProperty(ref _selectedDefaultPrinter, value); }

    public string BackupFolder
    {
        get => _backupFolder;
        set
        {
            if (SetProperty(ref _backupFolder, value))
            {
                UpdateBackupLocationNote();
            }
        }
    }
    public string BackupLocationNote { get => _backupLocationNote; set => SetProperty(ref _backupLocationNote, value); }

    public BackupContentSummary? BackupSummary
    {
        get => _backupSummary;
        set => SetProperty(ref _backupSummary, value);
    }
    public string? SelectedBackupFilePath { get => _selectedBackupFilePath; set => SetProperty(ref _selectedBackupFilePath, value); }

    public ICommand StartNewClinicCommand { get; }
    public ICommand ChooseBackupFileCommand { get; }
    public ICommand ConfirmRestoreCommand { get; }
    public ICommand BackToWelcomeCommand { get; }
    public ICommand NextFromDoctorCommand { get; }
    public ICommand UploadLogoCommand { get; }
    public ICommand UploadSignatureCommand { get; }
    public ICommand NextFromBrandingCommand { get; }
    public ICommand SkipBrandingCommand { get; }
    public ICommand NextFromLayoutCommand { get; }
    public ICommand SkipLayoutCommand { get; }
    public ICommand BrowseBackupFolderCommand { get; }
    public ICommand FinishWizardCommand { get; }
    public ICommand SkipBackupAndFinishCommand { get; }
    public ICommand NextFromBackupCommand { get; }
    public ICommand SkipBackupToPinCommand { get; }
    public ICommand SkipPinAndFinishCommand { get; }

    public FirstRunWizardViewModel(
        IDoctorService doctorService,
        IBrandingImageService brandingImageService,
        IAppPreferencesService preferencesService,
        IAutoBackupService autoBackupService,
        IBackupService backupService,
        IRestoreService restoreService,
        IPrintManager printManager,
        IDialogService dialogService,
        IAppPaths appPaths,
        IPinLockService? pinLockService = null,
        IAuditService? auditService = null)
    {
        _doctorService = doctorService;
        _brandingImageService = brandingImageService;
        _preferencesService = preferencesService;
        _autoBackupService = autoBackupService;
        _backupService = backupService;
        _restoreService = restoreService;
        _printManager = printManager;
        _dialogService = dialogService;
        _appPaths = appPaths;
        _pinLockService = pinLockService;
        _auditService = auditService;

        AvailablePrinters.Add("(System Print Dialog)");
        foreach (var p in _printManager.GetAvailablePrinters())
        {
            AvailablePrinters.Add(p);
        }
        SelectedDefaultPrinter = AvailablePrinters[0];

        StartNewClinicCommand = new RelayCommand(() => { ErrorMessage = null; CurrentStep = 1; });
        BackToWelcomeCommand = new RelayCommand(() => { ErrorMessage = null; CurrentStep = 0; });
        ChooseBackupFileCommand = new AsyncRelayCommand(PickAndInspectBackupAsync);
        ConfirmRestoreCommand = new AsyncRelayCommand(ExecuteRestoreAsync);

        NextFromDoctorCommand = new RelayCommand(ValidateAndAdvanceFromDoctor);
        UploadLogoCommand = new AsyncRelayCommand(() => PickImageAsync(BrandingImageKind.ClinicLogo));
        UploadSignatureCommand = new AsyncRelayCommand(() => PickImageAsync(BrandingImageKind.DoctorSignature));
        NextFromBrandingCommand = new RelayCommand(() => { ErrorMessage = null; CurrentStep = 3; });
        SkipBrandingCommand = new RelayCommand(() =>
        {
            _pendingLogoBytes = null;
            _pendingSigBytes = null;
            LogoPreview = null;
            SignaturePreview = null;
            ErrorMessage = null;
            CurrentStep = 3;
        });

        NextFromLayoutCommand = new RelayCommand(() => { ErrorMessage = null; CurrentStep = 4; });
        SkipLayoutCommand = new RelayCommand(() =>
        {
            SelectedPaperKindIndex = 0;
            SelectedDefaultPrinter = AvailablePrinters[0];
            ErrorMessage = null;
            CurrentStep = 4;
        });

        BrowseBackupFolderCommand = new RelayCommand(PickBackupFolder);
        FinishWizardCommand = new AsyncRelayCommand(() => CompleteNewClinicAsync(_skipBackupChosen));
        SkipBackupAndFinishCommand = new AsyncRelayCommand(SkipBackupWithWarningAsync);
        NextFromBackupCommand = new RelayCommand(() =>
        {
            if (string.IsNullOrWhiteSpace(BackupFolder))
            {
                ErrorMessage = "Please choose an external or cloud-synced backup folder, or click 'Skip for Now'.";
                return;
            }
            ErrorMessage = null;
            _skipBackupChosen = false;
            CurrentStep = 6;
        });
        SkipBackupToPinCommand = new RelayCommand(() =>
        {
            bool confirmed = _dialogService.ShowConfirmation(
                "Skip External Backup?",
                "Without an external or cloud-synced backup folder, your clinic data is only stored on this PC's drive. If this PC fails, data could be lost.\n\nAre you sure you want to skip?");
            if (!confirmed) return;
            ErrorMessage = null;
            _skipBackupChosen = true;
            CurrentStep = 6;
        });
        SkipPinAndFinishCommand = new AsyncRelayCommand(async () =>
        {
            OptionalPin = string.Empty;
            OptionalPinConfirm = string.Empty;
            await CompleteNewClinicAsync(_skipBackupChosen);
        });
    }

    private void ValidateAndAdvanceFromDoctor()
    {
        ErrorMessage = null;
        if (string.IsNullOrWhiteSpace(DoctorName)) { ErrorMessage = "Doctor Name is required."; return; }
        if (string.IsNullOrWhiteSpace(Qualification)) { ErrorMessage = "Qualification is required."; return; }
        if (string.IsNullOrWhiteSpace(RegistrationNumber)) { ErrorMessage = "Registration Number is required."; return; }
        if (string.IsNullOrWhiteSpace(Specialization)) { ErrorMessage = "Specialization is required."; return; }
        if (string.IsNullOrWhiteSpace(ClinicName)) { ErrorMessage = "Clinic Name is required."; return; }

        CurrentStep = 2;
    }

    private async Task PickImageAsync(BrandingImageKind kind)
    {
        var dlg = new OpenFileDialog
        {
            Filter = "Image Files (*.png;*.jpg;*.jpeg)|*.png;*.jpg;*.jpeg",
            Title = kind == BrandingImageKind.ClinicLogo ? "Select Clinic Logo" : "Select Doctor Signature"
        };
        if (dlg.ShowDialog() != true) return;

        var bytes = await File.ReadAllBytesAsync(dlg.FileName);
        if (!BrandingImageService.IsSupportedImageFormat(bytes, dlg.FileName))
        {
            ErrorMessage = "Only PNG and JPG images are supported.";
            return;
        }

        ErrorMessage = null;
        if (kind == BrandingImageKind.ClinicLogo)
        {
            _pendingLogoBytes = bytes;
            _pendingLogoFileName = dlg.FileName;
            LogoPreview = ToBitmap(bytes);
        }
        else
        {
            _pendingSigBytes = bytes;
            _pendingSigFileName = dlg.FileName;
            SignaturePreview = ToBitmap(bytes);
        }
    }

    private void PickBackupFolder()
    {
        var dlg = new OpenFolderDialog { Title = "Select External or Cloud-Synced Backup Folder" };
        if (dlg.ShowDialog() == true)
        {
            BackupFolder = dlg.FolderName;
        }
    }

    private void UpdateBackupLocationNote()
    {
        if (string.IsNullOrWhiteSpace(BackupFolder))
        {
            BackupLocationNote = "Choose a folder on another drive, USB stick, or a cloud-synced folder (OneDrive, Google Drive, Dropbox).";
            return;
        }

        bool sameDrive = _autoBackupService.IsDestinationOnSameDriveAsDatabase(BackupFolder);
        BackupLocationNote = sameDrive
            ? "Warning: This folder is on the same drive as your database. For disaster recovery, choose another drive or a cloud-synced folder."
            : "Good choice: This backup folder is separate from your database drive.";
    }

    private async Task SkipBackupWithWarningAsync()
    {
        bool confirmed = _dialogService.ShowConfirmation(
            "Skip Backup Setup?",
            "Skipping backup setup means all patient and prescription records will exist only on this PC. If this PC fails, your records cannot be recovered.\n\nAre you sure you want to skip backup setup for now?",
            confirmText: "Skip for Now",
            cancelText: "Choose Folder");

        if (!confirmed) return;
        await CompleteNewClinicAsync(skipBackup: true);
    }

    public async Task<bool> CompleteNewClinicAsync(bool skipBackup)
    {
        ErrorMessage = null;
        if (!skipBackup && string.IsNullOrWhiteSpace(BackupFolder))
        {
            ErrorMessage = "Please select a backup folder, or click 'Skip for Now'.";
            return false;
        }

        try
        {
            IsBusy = true;

            var createResult = await _doctorService.CreateDoctorAsync(new CreateDoctorDto
            {
                TitlePrefix = string.IsNullOrWhiteSpace(TitlePrefix) ? "Dr." : TitlePrefix.Trim(),
                Name = DoctorName.Trim(),
                Qualification = Qualification.Trim(),
                RegistrationLabel = string.IsNullOrWhiteSpace(RegistrationLabel) ? "Reg. No." : RegistrationLabel.Trim(),
                RegistrationNumber = RegistrationNumber.Trim(),
                Specialization = Specialization.Trim(),
                ClinicName = ClinicName.Trim(),
                ClinicPhone = ClinicPhone?.Trim(),
                ClinicAddress = ClinicAddress?.Trim()
            });

            if (!createResult.IsSuccess || createResult.Value == null)
            {
                ErrorMessage = createResult.ErrorMessage ?? "Unable to create doctor profile.";
                return false;
            }

            int doctorId = createResult.Value.Id;
            if (_pendingLogoBytes != null && _pendingLogoFileName != null)
            {
                await _brandingImageService.SaveDoctorImageAsync(doctorId, BrandingImageKind.ClinicLogo, _pendingLogoBytes, _pendingLogoFileName);
            }
            if (_pendingSigBytes != null && _pendingSigFileName != null)
            {
                await _brandingImageService.SaveDoctorImageAsync(doctorId, BrandingImageKind.DoctorSignature, _pendingSigBytes, _pendingSigFileName);
            }

            // Optional PIN setup (Part I)
            if (!string.IsNullOrWhiteSpace(OptionalPin) && _pinLockService != null)
            {
                if (OptionalPin.Trim() != OptionalPinConfirm.Trim())
                {
                    ErrorMessage = "PIN and confirmation do not match.";
                    return false;
                }
                var pinRes = await _pinLockService.SetPinAsync(OptionalPin.Trim());
                if (!pinRes.Success)
                {
                    ErrorMessage = pinRes.ErrorMessage;
                    return false;
                }
                if (!string.IsNullOrWhiteSpace(pinRes.RecoveryCode))
                {
                    _dialogService.ShowInformation(
                        "Save Your One-Time Recovery Code",
                        $"Your application PIN is set.\n\nSave this one-time recovery code in a safe place:\n\n{pinRes.RecoveryCode}\n\nNote: The PIN protects access to the DoctorRx app UI, not the underlying database file.");
                }
            }

            if (_auditService != null)
            {
                await _auditService.RecordAsync("FirstRunCompleted", "System", doctorId.ToString());
            }

            var prefs = _preferencesService.GetPreferences();
            prefs.PaperKind = (PreferredPaperKind)Math.Clamp(SelectedPaperKindIndex, 0, 2);
            prefs.DefaultPrinterName = string.IsNullOrWhiteSpace(SelectedDefaultPrinter) || SelectedDefaultPrinter == "(System Print Dialog)"
                ? null
                : SelectedDefaultPrinter;
            await _preferencesService.SavePreferencesAsync(prefs);

            if (!skipBackup && !string.IsNullOrWhiteSpace(BackupFolder))
            {
                var backupSettings = _autoBackupService.GetSettings();
                backupSettings.AutoBackupEnabled = true;
                backupSettings.CustomPrimaryDirectory = BackupFolder;
                await _autoBackupService.SaveSettingsAsync(backupSettings);
            }

            WizardCompleted?.Invoke(true);
            return true;
        }
        catch (Exception ex)
        {
            var refId = $"WIZ-ERR-{Guid.NewGuid().ToString("N")[..8].ToUpperInvariant()}";
            Serilog.Log.Error(ex, "First-run wizard setup failed. ReferenceId: {RefId}", refId);
            ErrorMessage = $"Unable to complete setup. Please check your entries and try again. (Ref: {refId})";
            return false;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task PickAndInspectBackupAsync()
    {
        var dlg = new OpenFileDialog
        {
            Title = "Select DoctorRx Backup Archive",
            Filter = "DoctorRx Backups (*.drxbackup)|*.drxbackup|All Files (*.*)|*.*"
        };
        if (dlg.ShowDialog() != true) return;

        await InspectBackupFileAsync(dlg.FileName);
    }

    public async Task<bool> InspectBackupFileAsync(string filePath)
    {
        ErrorMessage = null;
        try
        {
            IsBusy = true;
            var validation = await _restoreService.ValidateBackupForRestoreAsync(filePath);
            if (!validation.CanRestore)
            {
                ErrorMessage = validation.Reason ?? "Backup file could not be validated.";
                return false;
            }

            var summary = await _backupService.InspectBackupSummaryAsync(filePath);
            if (!summary.IsValid)
            {
                ErrorMessage = summary.ErrorMessage ?? "Unable to inspect backup archive.";
                return false;
            }

            SelectedBackupFilePath = filePath;
            BackupSummary = summary;
            CurrentStep = 5;
            return true;
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task<bool> ExecuteRestoreAsync()
    {
        if (string.IsNullOrWhiteSpace(SelectedBackupFilePath)) return false;

        ErrorMessage = null;
        try
        {
            IsBusy = true;
            var result = await _restoreService.RestoreFromBackupAsync(SelectedBackupFilePath);
            if (!result.Success)
            {
                ErrorMessage = result.ErrorMessage ?? "Restore failed.";
                return false;
            }

            WizardCompleted?.Invoke(true);
            return true;
        }
        catch (Exception ex)
        {
            var refId = $"RST-WIZ-{Guid.NewGuid().ToString("N")[..8].ToUpperInvariant()}";
            Serilog.Log.Error(ex, "Wizard restore failed. ReferenceId: {RefId}", refId);
            ErrorMessage = $"Unable to restore backup. Please verify the file and try again. (Ref: {refId})";
            return false;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private static BitmapImage? ToBitmap(byte[] bytes)
    {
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
