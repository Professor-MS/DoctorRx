using System;
using System.Threading.Tasks;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using DoctorRx.Application.Common;
using DoctorRx.Application.DTOs;
using DoctorRx.Application.Interfaces;
using DoctorRx.Presentation.Services;

namespace DoctorRx.Presentation.ViewModels;

public class MainWindowViewModel : ViewModelBase
{
    private readonly INavigationService _navigationService;
    private readonly IDoctorService _doctorService;
    private readonly IDialogService _dialogService;
    private readonly IDraftService _draftService;
    private readonly IWindowPlacementService? _windowPlacementService;
    private ViewModelBase? _currentView;
    private string _currentViewTitle = "Dashboard";
    private DoctorDto? _activeDoctor;
    private NavigationDestination _selectedDestination = NavigationDestination.Dashboard;

    private bool _isSidebarCollapsed;
    private bool _hasExplicitSidebarOverride;

    public bool IsSidebarCollapsed
    {
        get => _isSidebarCollapsed;
        set
        {
            if (SetProperty(ref _isSidebarCollapsed, value))
            {
                OnPropertyChanged(nameof(SidebarWidth));
            }
        }
    }

    public bool HasExplicitSidebarOverride => _hasExplicitSidebarOverride;

    public double SidebarWidth => IsSidebarCollapsed 
        ? LayoutBreakpoints.SidebarCollapsedWidth 
        : LayoutBreakpoints.SidebarExpandedWidth;

    public ICommand ToggleSidebarCommand { get; }
    public ICommand HandleEscapeCommand { get; }

    // Doctor profile setup modal/drawer
    private bool _isDoctorSetupOpen;
    private string _doctorSetupTitlePrefix = "Dr.";
    private string _doctorSetupName = string.Empty;
    private string _doctorSetupQualification = string.Empty;
    private string _doctorSetupRegistrationLabel = "Reg. No.";
    private string _doctorSetupRegistrationNumber = string.Empty;
    private string _doctorSetupSpecialization = string.Empty;
    private string _doctorSetupClinicName = string.Empty;
    private string? _doctorSetupClinicAddress;
    private string? _doctorSetupPhone;
    private string? _doctorSetupEmail;
    private string? _doctorSetupClinicPhone;
    private string? _doctorSetupHeaderText;
    private string? _doctorSetupFooterText;
    private string? _doctorSetupErrorMessage;

    public ViewModelBase? CurrentView
    {
        get => _currentView;
        private set => SetProperty(ref _currentView, value);
    }

    public string CurrentViewTitle
    {
        get => _currentViewTitle;
        private set => SetProperty(ref _currentViewTitle, value);
    }

    public DoctorDto? ActiveDoctor
    {
        get => _activeDoctor;
        private set
        {
            if (SetProperty(ref _activeDoctor, value))
            {
                OnPropertyChanged(nameof(HasActiveDoctor));
                OnPropertyChanged(nameof(DoctorBannerText));
            }
        }
    }

    public bool HasActiveDoctor => ActiveDoctor != null;
    public string DoctorBannerText => HasActiveDoctor 
        ? string.Empty 
        : "Doctor profile not set up. Please set up your physician & clinic details to enable prescription issuing.";

    public NavigationDestination SelectedDestination
    {
        get => _selectedDestination;
        set => SetProperty(ref _selectedDestination, value);
    }

    public NavigationSection CurrentSection => CurrentView?.NavigationSection ?? NavigationSection.Dashboard;

    public bool IsDashboardSection => CurrentSection == NavigationSection.Dashboard;
    public bool IsNewPrescriptionSection => CurrentSection == NavigationSection.NewPrescription;
    public bool IsPatientsSection => CurrentSection == NavigationSection.Patients;
    public bool IsPrescriptionHistorySection => CurrentSection == NavigationSection.PrescriptionHistory;
    public bool IsMedicinesSection => CurrentSection == NavigationSection.Medicines;
    public bool IsInvestigationsSection => CurrentSection == NavigationSection.Investigations;
    public bool IsSettingsSection => CurrentSection == NavigationSection.Settings;

    public string CurrentDateFormatted => DateTime.Today.ToString("dddd, dd MMMM yyyy");

    // Doctor Setup Form Properties
    public bool IsDoctorSetupOpen
    {
        get => _isDoctorSetupOpen;
        set => SetProperty(ref _isDoctorSetupOpen, value);
    }

    public string DoctorSetupTitlePrefix
    {
        get => _doctorSetupTitlePrefix;
        set => SetProperty(ref _doctorSetupTitlePrefix, value);
    }

    public string DoctorSetupName
    {
        get => _doctorSetupName;
        set => SetProperty(ref _doctorSetupName, value);
    }

    public string DoctorSetupQualification
    {
        get => _doctorSetupQualification;
        set => SetProperty(ref _doctorSetupQualification, value);
    }

    public string DoctorSetupRegistrationLabel
    {
        get => _doctorSetupRegistrationLabel;
        set => SetProperty(ref _doctorSetupRegistrationLabel, value);
    }

    public string DoctorSetupRegistrationNumber
    {
        get => _doctorSetupRegistrationNumber;
        set => SetProperty(ref _doctorSetupRegistrationNumber, value);
    }

    public string DoctorSetupSpecialization
    {
        get => _doctorSetupSpecialization;
        set => SetProperty(ref _doctorSetupSpecialization, value);
    }

    public string DoctorSetupClinicName
    {
        get => _doctorSetupClinicName;
        set => SetProperty(ref _doctorSetupClinicName, value);
    }

    public string? DoctorSetupClinicAddress
    {
        get => _doctorSetupClinicAddress;
        set => SetProperty(ref _doctorSetupClinicAddress, value);
    }

    public string? DoctorSetupPhone
    {
        get => _doctorSetupPhone;
        set => SetProperty(ref _doctorSetupPhone, value);
    }

    public string? DoctorSetupEmail
    {
        get => _doctorSetupEmail;
        set => SetProperty(ref _doctorSetupEmail, value);
    }

    public string? DoctorSetupClinicPhone
    {
        get => _doctorSetupClinicPhone;
        set => SetProperty(ref _doctorSetupClinicPhone, value);
    }

    public string? DoctorSetupHeaderText
    {
        get => _doctorSetupHeaderText;
        set => SetProperty(ref _doctorSetupHeaderText, value);
    }

    public string? DoctorSetupFooterText
    {
        get => _doctorSetupFooterText;
        set => SetProperty(ref _doctorSetupFooterText, value);
    }

    public string? DoctorSetupErrorMessage
    {
        get => _doctorSetupErrorMessage;
        set
        {
            if (SetProperty(ref _doctorSetupErrorMessage, value))
            {
                OnPropertyChanged(nameof(HasDoctorSetupError));
            }
        }
    }

    public bool HasDoctorSetupError => !string.IsNullOrWhiteSpace(DoctorSetupErrorMessage);

    public ICommand NavigateToDashboardCommand { get; }
    public ICommand NavigateToNewPrescriptionCommand { get; }
    public ICommand NavigateToPatientsCommand { get; }
    public ICommand NavigateToHistoryCommand { get; }
    public ICommand NavigateToMedicinesCommand { get; }
    public ICommand NavigateToInvestigationsCommand { get; }
    public ICommand NavigateToSettingsCommand { get; }

    public ICommand OpenDoctorSetupCommand { get; }
    public ICommand CloseDoctorSetupCommand { get; }
    public ICommand SaveDoctorSetupCommand { get; }
    public ICommand ToggleHelpOverlayCommand { get; }
    public ICommand SaveCurrentDraftCommand { get; }
    public ICommand LockApplicationCommand { get; }
    public ICommand UnlockApplicationCommand { get; }
    public ICommand ToggleRecoveryModeCommand { get; }
    public ICommand ResetPinWithRecoveryCommand { get; }

    private readonly IPinLockService? _pinLockService;
    private bool _isAppLocked;
    private string _lockPinInput = string.Empty;
    private string? _lockErrorMessage;
    private bool _isRecoveryMode;
    private string _recoveryCodeInput = string.Empty;
    private string _recoveryNewPinInput = string.Empty;

    public bool IsAppLocked { get => _isAppLocked; set => SetProperty(ref _isAppLocked, value); }
    public string LockPinInput { get => _lockPinInput; set => SetProperty(ref _lockPinInput, value); }
    public string? LockErrorMessage { get => _lockErrorMessage; set { if (SetProperty(ref _lockErrorMessage, value)) OnPropertyChanged(nameof(HasLockError)); } }
    public bool HasLockError => !string.IsNullOrWhiteSpace(LockErrorMessage);
    public bool IsRecoveryMode { get => _isRecoveryMode; set => SetProperty(ref _isRecoveryMode, value); }
    public string RecoveryCodeInput { get => _recoveryCodeInput; set => SetProperty(ref _recoveryCodeInput, value); }
    public string RecoveryNewPinInput { get => _recoveryNewPinInput; set => SetProperty(ref _recoveryNewPinInput, value); }

    private bool _isHelpOverlayOpen;
    public bool IsHelpOverlayOpen
    {
        get => _isHelpOverlayOpen;
        set => SetProperty(ref _isHelpOverlayOpen, value);
    }

    public MainWindowViewModel(
        INavigationService navigationService,
        IDoctorService doctorService,
        IDialogService dialogService,
        IDraftService draftService,
        IWindowPlacementService? windowPlacementService = null,
        IPinLockService? pinLockService = null)
    {
        _navigationService = navigationService;
        _doctorService = doctorService;
        _dialogService = dialogService;
        _draftService = draftService;
        _windowPlacementService = windowPlacementService;
        _pinLockService = pinLockService;

        _navigationService.CurrentViewModelChanged += OnCurrentViewModelChanged;

        ToggleSidebarCommand = new RelayCommand(ToggleSidebar);

        NavigateToDashboardCommand = new RelayCommand(() => _navigationService.NavigateTo(NavigationDestination.Dashboard));
        NavigateToNewPrescriptionCommand = new RelayCommand(() =>
        {
            if (!HasActiveDoctor)
            {
                _dialogService.ShowWarning("Doctor Profile Required", "Please configure your doctor profile before creating prescriptions.");
                OpenDoctorSetup();
                return;
            }
            _navigationService.NavigateTo(NavigationDestination.NewPrescription);
        });
        NavigateToPatientsCommand = new RelayCommand(() => _navigationService.NavigateTo(NavigationDestination.Patients));
        NavigateToHistoryCommand = new RelayCommand(() => _navigationService.NavigateTo(NavigationDestination.PrescriptionHistory));
        NavigateToMedicinesCommand = new RelayCommand(() => _navigationService.NavigateTo(NavigationDestination.Medicines));
        NavigateToInvestigationsCommand = new RelayCommand(() => _navigationService.NavigateTo(NavigationDestination.Investigations));
        NavigateToSettingsCommand = new RelayCommand(() => _navigationService.NavigateTo(NavigationDestination.Settings));

        OpenDoctorSetupCommand = new RelayCommand(OpenDoctorSetup);
        CloseDoctorSetupCommand = new RelayCommand(() => IsDoctorSetupOpen = false);
        SaveDoctorSetupCommand = new AsyncRelayCommand(SaveDoctorSetupAsync);

        ToggleHelpOverlayCommand = new RelayCommand(() => IsHelpOverlayOpen = !IsHelpOverlayOpen);
        HandleEscapeCommand = new RelayCommand(HandleEscape);
        SaveCurrentDraftCommand = new AsyncRelayCommand(async () =>
        {
            if (CurrentView is NewPrescriptionViewModel newRxVm)
            {
                await newRxVm.SaveDraftInternalAsync(explicitUserSave: true);
            }
        });
        LockApplicationCommand = new AsyncRelayCommand(LockApplicationAsync);
        UnlockApplicationCommand = new AsyncRelayCommand(UnlockApplicationAsync);
        ToggleRecoveryModeCommand = new RelayCommand(() =>
        {
            LockErrorMessage = null;
            IsRecoveryMode = !IsRecoveryMode;
        });
        ResetPinWithRecoveryCommand = new AsyncRelayCommand(ResetPinWithRecoveryAsync);
    }

    public async Task LockApplicationAsync()
    {
        if (_pinLockService == null || !_pinLockService.HasPinConfigured || IsAppLocked)
            return;

        if (CurrentView is NewPrescriptionViewModel newRxVm && newRxVm.HasUnsavedChanges)
        {
            await newRxVm.SaveDraftInternalAsync(explicitUserSave: false);
        }

        _pinLockService.Lock();
        LockPinInput = string.Empty;
        LockErrorMessage = null;
        IsRecoveryMode = false;
        IsAppLocked = true;
    }

    private async Task UnlockApplicationAsync()
    {
        if (_pinLockService == null) return;
        var res = await _pinLockService.VerifyPinAsync(LockPinInput);
        if (res.Success)
        {
            LockPinInput = string.Empty;
            LockErrorMessage = null;
            IsAppLocked = false;
        }
        else
        {
            LockErrorMessage = res.ErrorMessage;
        }
    }

    private async Task ResetPinWithRecoveryAsync()
    {
        if (_pinLockService == null) return;
        var res = await _pinLockService.ResetPinWithRecoveryCodeAsync(RecoveryCodeInput, RecoveryNewPinInput);
        if (res.Success)
        {
            RecoveryCodeInput = string.Empty;
            RecoveryNewPinInput = string.Empty;
            LockErrorMessage = null;
            IsRecoveryMode = false;
            IsAppLocked = false;
            _dialogService.ShowInformation("PIN Reset", "Your application PIN has been reset and unlocked.");
        }
        else
        {
            LockErrorMessage = res.ErrorMessage;
        }
    }

    public void RecordUserActivity() => _pinLockService?.RecordActivity();

    public async Task CheckInactivityAutoLockAsync()
    {
        if (_pinLockService != null && _pinLockService.ShouldAutoLock())
        {
            await LockApplicationAsync();
        }
    }

    public void HandleEscape()
    {
        if (IsHelpOverlayOpen)
        {
            IsHelpOverlayOpen = false;
        }
        else if (IsDoctorSetupOpen)
        {
            IsDoctorSetupOpen = false;
        }
        else if (CurrentView is PatientsViewModel patientsVm && patientsVm.IsDrawerOpen)
        {
            patientsVm.CloseDrawerCommand.Execute(null);
        }
        else if (CurrentView is NewPrescriptionViewModel rxVm && rxVm.IsEditingMedicine)
        {
            rxVm.CancelEditMedicineCommand.Execute(null);
        }
    }

    public void ToggleSidebar()
    {
        _hasExplicitSidebarOverride = true;
        IsSidebarCollapsed = !IsSidebarCollapsed;

        if (_windowPlacementService != null)
        {
            var placement = _windowPlacementService.LoadPlacement() ?? new WindowPlacementSettings();
            placement.IsSidebarCollapsedOverride = IsSidebarCollapsed;
            _windowPlacementService.SavePlacement(placement);
        }
    }

    public void UpdateLayoutWidth(double width)
    {
        if (width <= 0) return;

        var newMode = LayoutBreakpoints.DetermineMode(width);
        UpdateLayoutMode(newMode);

        if (!_hasExplicitSidebarOverride)
        {
            IsSidebarCollapsed = (LayoutMode == LayoutMode.Compact);
        }

        if (CurrentView != null)
        {
            CurrentView.UpdateLayoutMode(newMode);
        }
    }

    public override async Task InitializeAsync(object? parameter = null)
    {
        if (_windowPlacementService != null)
        {
            var placement = _windowPlacementService.LoadPlacement();
            if (placement?.IsSidebarCollapsedOverride != null)
            {
                _hasExplicitSidebarOverride = true;
                IsSidebarCollapsed = placement.IsSidebarCollapsedOverride.Value;
            }
            else
            {
                IsSidebarCollapsed = (LayoutMode == LayoutMode.Compact);
            }
        }
        else
        {
            IsSidebarCollapsed = (LayoutMode == LayoutMode.Compact);
        }

        Serilog.Log.Information("MainWindowViewModel.InitializeAsync: Loading active doctor...");
        ActiveDoctor = await _doctorService.GetActiveDoctorAsync();
        Serilog.Log.Information("MainWindowViewModel.InitializeAsync: Active doctor is {DoctorName}", ActiveDoctor?.Name ?? "NONE");

        _navigationService.NavigateTo(NavigationDestination.Dashboard);
        Serilog.Log.Information("MainWindowViewModel.InitializeAsync: Navigated to Dashboard.");

        if (HasActiveDoctor)
        {
            var draftCount = await _draftService.GetCountAsync();
            Serilog.Log.Information("MainWindowViewModel.InitializeAsync: Draft count is {DraftCount}", draftCount);
            if (draftCount > 0)
            {
                Serilog.Log.Information("MainWindowViewModel.InitializeAsync: Prompting draft recovery dialog...");
                var prompt = _dialogService.ShowConfirmation(
                    "Recover In-Progress Drafts",
                    $"There is {draftCount} unfinalized prescription draft(s) saved from a previous session.\n\nWould you like to resume editing your draft now?");
                Serilog.Log.Information("MainWindowViewModel.InitializeAsync: Draft recovery dialog result is {PromptResult}", prompt);
                if (prompt)
                {
                    var drafts = await _draftService.ListAsync();
                    if (drafts.Count > 0)
                    {
                        _navigationService.NavigateTo(NavigationDestination.NewPrescription, drafts[0].DraftKey);
                    }
                }
            }
        }
        Serilog.Log.Information("MainWindowViewModel.InitializeAsync: Initialization finished successfully.");
    }

    public bool? ConfirmCloseWithUnsavedChanges()
    {
        return _dialogService.ShowConfirmationWithCancel(
            "Unsaved Prescription Draft",
            "You have an unfinalized prescription in progress.\n\n" +
            "• Click 'Yes' to save the draft and exit.\n" +
            "• Click 'No' to discard changes and exit.\n" +
            "• Click 'Cancel' to continue editing.");
    }

    private void OpenDoctorSetup()
    {
        if (ActiveDoctor != null)
        {
            DoctorSetupTitlePrefix = string.IsNullOrWhiteSpace(ActiveDoctor.TitlePrefix) ? "Dr." : ActiveDoctor.TitlePrefix;
            DoctorSetupName = ActiveDoctor.Name;
            DoctorSetupQualification = ActiveDoctor.Qualification;
            DoctorSetupRegistrationLabel = string.IsNullOrWhiteSpace(ActiveDoctor.RegistrationLabel) ? "Reg. No." : ActiveDoctor.RegistrationLabel;
            DoctorSetupRegistrationNumber = ActiveDoctor.RegistrationNumber;
            DoctorSetupSpecialization = ActiveDoctor.Specialization;
            DoctorSetupClinicName = ActiveDoctor.ClinicName;
            DoctorSetupClinicAddress = ActiveDoctor.ClinicAddress;
            DoctorSetupPhone = ActiveDoctor.Phone;
            DoctorSetupEmail = ActiveDoctor.Email;
            DoctorSetupClinicPhone = ActiveDoctor.ClinicPhone;
            DoctorSetupHeaderText = ActiveDoctor.HeaderText;
            DoctorSetupFooterText = ActiveDoctor.FooterText;
        }
        else
        {
            DoctorSetupTitlePrefix = "Dr.";
            DoctorSetupName = string.Empty;
            DoctorSetupQualification = string.Empty;
            DoctorSetupRegistrationLabel = "Reg. No.";
            DoctorSetupRegistrationNumber = string.Empty;
            DoctorSetupSpecialization = string.Empty;
            DoctorSetupClinicName = string.Empty;
            DoctorSetupClinicAddress = string.Empty;
            DoctorSetupPhone = string.Empty;
            DoctorSetupEmail = string.Empty;
            DoctorSetupClinicPhone = string.Empty;
            DoctorSetupHeaderText = string.Empty;
            DoctorSetupFooterText = string.Empty;
        }

        DoctorSetupErrorMessage = null;
        IsDoctorSetupOpen = true;
    }

    private async Task SaveDoctorSetupAsync()
    {
        DoctorSetupErrorMessage = null;

        if (string.IsNullOrWhiteSpace(DoctorSetupName))
        {
            DoctorSetupErrorMessage = "Doctor Name is required.";
            return;
        }
        if (string.IsNullOrWhiteSpace(DoctorSetupQualification))
        {
            DoctorSetupErrorMessage = "Qualification is required (e.g., MBBS, FCPS).";
            return;
        }
        if (string.IsNullOrWhiteSpace(DoctorSetupRegistrationNumber))
        {
            DoctorSetupErrorMessage = "Medical Registration Number is required.";
            return;
        }
        if (string.IsNullOrWhiteSpace(DoctorSetupSpecialization))
        {
            DoctorSetupErrorMessage = "Specialization is required.";
            return;
        }
        if (string.IsNullOrWhiteSpace(DoctorSetupClinicName))
        {
            DoctorSetupErrorMessage = "Clinic Name is required.";
            return;
        }

        if (!string.IsNullOrWhiteSpace(DoctorSetupRegistrationLabel) && DoctorSetupRegistrationLabel.Trim().Length > 30)
        {
            DoctorSetupErrorMessage = "Registration label cannot exceed 30 characters.";
            return;
        }

        if (!string.IsNullOrWhiteSpace(DoctorSetupTitlePrefix) && DoctorSetupTitlePrefix.Trim().Length > 20)
        {
            DoctorSetupErrorMessage = "Title prefix cannot exceed 20 characters.";
            return;
        }

        Result<DoctorDto> result;
        var existingDoctor = ActiveDoctor ?? (await _doctorService.GetActiveDoctorAsync());
        if (existingDoctor != null)
        {
            ActiveDoctor = existingDoctor;
            var updateDto = new UpdateDoctorDto
            {
                Id = existingDoctor.Id,
                TitlePrefix = string.IsNullOrWhiteSpace(DoctorSetupTitlePrefix) ? "Dr." : DoctorSetupTitlePrefix.Trim(),
                Name = DoctorSetupName.Trim(),
                Qualification = DoctorSetupQualification.Trim(),
                RegistrationLabel = string.IsNullOrWhiteSpace(DoctorSetupRegistrationLabel) ? "Reg. No." : DoctorSetupRegistrationLabel.Trim(),
                RegistrationNumber = DoctorSetupRegistrationNumber.Trim(),
                Specialization = DoctorSetupSpecialization.Trim(),
                ClinicName = DoctorSetupClinicName.Trim(),
                ClinicAddress = DoctorSetupClinicAddress?.Trim(),
                Phone = DoctorSetupPhone?.Trim(),
                Email = DoctorSetupEmail?.Trim(),
                ClinicPhone = DoctorSetupClinicPhone?.Trim(),
                HeaderText = DoctorSetupHeaderText?.Trim(),
                FooterText = DoctorSetupFooterText?.Trim()
            };
            result = await _doctorService.UpdateDoctorAsync(updateDto);
        }
        else
        {
            var createDto = new CreateDoctorDto
            {
                TitlePrefix = string.IsNullOrWhiteSpace(DoctorSetupTitlePrefix) ? "Dr." : DoctorSetupTitlePrefix.Trim(),
                Name = DoctorSetupName.Trim(),
                Qualification = DoctorSetupQualification.Trim(),
                RegistrationLabel = string.IsNullOrWhiteSpace(DoctorSetupRegistrationLabel) ? "Reg. No." : DoctorSetupRegistrationLabel.Trim(),
                RegistrationNumber = DoctorSetupRegistrationNumber.Trim(),
                Specialization = DoctorSetupSpecialization.Trim(),
                ClinicName = DoctorSetupClinicName.Trim(),
                ClinicAddress = DoctorSetupClinicAddress?.Trim(),
                Phone = DoctorSetupPhone?.Trim(),
                Email = DoctorSetupEmail?.Trim(),
                ClinicPhone = DoctorSetupClinicPhone?.Trim(),
                HeaderText = DoctorSetupHeaderText?.Trim(),
                FooterText = DoctorSetupFooterText?.Trim()
            };
            result = await _doctorService.CreateDoctorAsync(createDto);
        }

        if (result.IsSuccess && result.Value != null)
        {
            ActiveDoctor = result.Value;
            IsDoctorSetupOpen = false;
            _dialogService.ShowInformation("Profile Saved", $"Doctor profile for '{result.Value.DisplayName}' has been successfully saved.\n\nChanges apply to new prescriptions.");
        }
        else
        {
            DoctorSetupErrorMessage = result.ErrorMessage ?? "Failed to save doctor profile.";
        }
    }

    private void OnCurrentViewModelChanged(ViewModelBase viewModel)
    {
        CurrentView = viewModel;
        viewModel.UpdateLayoutMode(LayoutMode);
        SelectedDestination = _navigationService.CurrentDestination;

        OnPropertyChanged(nameof(CurrentSection));
        OnPropertyChanged(nameof(IsDashboardSection));
        OnPropertyChanged(nameof(IsNewPrescriptionSection));
        OnPropertyChanged(nameof(IsPatientsSection));
        OnPropertyChanged(nameof(IsPrescriptionHistorySection));
        OnPropertyChanged(nameof(IsMedicinesSection));
        OnPropertyChanged(nameof(IsInvestigationsSection));
        OnPropertyChanged(nameof(IsSettingsSection));

        if (viewModel is PrescriptionDetailViewModel detailVm)
        {
            UpdatePrescriptionDetailTitle(detailVm);
            detailVm.PropertyChanged += (s, e) =>
            {
                if (e.PropertyName == nameof(PrescriptionDetailViewModel.Prescription))
                {
                    UpdatePrescriptionDetailTitle(detailVm);
                }
            };
        }
        else
        {
            CurrentViewTitle = _navigationService.CurrentDestination switch
            {
                NavigationDestination.Dashboard => "Clinic Overview & Dashboard",
                NavigationDestination.NewPrescription => "Create New Prescription",
                NavigationDestination.Patients => "Patient Directory & Records",
                NavigationDestination.PrescriptionHistory => "Prescription Archive & History",
                NavigationDestination.Medicines => "Medicine Catalog & Formulations",
                NavigationDestination.Investigations => "Diagnostic Investigations & Lab Orders",
                NavigationDestination.Settings => "Clinic & Application Settings",
                _ => "DoctorRx"
            };
        }
    }

    private void UpdatePrescriptionDetailTitle(PrescriptionDetailViewModel detailVm)
    {
        if (detailVm.Prescription != null && !string.IsNullOrWhiteSpace(detailVm.Prescription.PrescriptionNumber))
        {
            CurrentViewTitle = $"Prescription {detailVm.Prescription.PrescriptionNumber}";
        }
        else
        {
            CurrentViewTitle = "Prescription Details";
        }
    }
}
