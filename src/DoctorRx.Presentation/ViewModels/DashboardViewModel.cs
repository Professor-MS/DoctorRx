using System;
using System.Collections.ObjectModel;
using System.Threading.Tasks;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using DoctorRx.Application.DTOs;
using DoctorRx.Application.Interfaces;
using DoctorRx.Presentation.Services;

namespace DoctorRx.Presentation.ViewModels;

public class DashboardViewModel : ViewModelBase
{
    public override NavigationSection NavigationSection => NavigationSection.Dashboard;

    private readonly IDashboardService _dashboardService;
    private readonly INavigationService _navigationService;
    private readonly IDraftService _draftService;
    private readonly IAutoBackupService? _autoBackupService;
    private readonly IBackupService? _backupService;
    private readonly IAppPaths? _appPaths;
    private readonly IProtectionStatusService? _protectionStatusService;
    private readonly IAppPreferencesService? _preferencesService;

    private int _totalPatients;
    private int _prescriptionsToday;
    private int _totalPrescriptions;
    private int _totalMedicinesInCatalog;
    private int _activeDraftsCount;
    private string _lastBackupText = "Checking backup status...";
    private string _backupBadgeText = "Checking...";
    private string _backupBadgeBrush = "#64748B";
    private bool _isBackupHealthy = true;
    private bool _isBackingUp;
    private bool _showBackupReminderBanner;
    private string? _backupReminderWarning;

    public bool ShowBackupReminderBanner
    {
        get => _showBackupReminderBanner;
        set => SetProperty(ref _showBackupReminderBanner, value);
    }

    public string? BackupReminderWarning
    {
        get => _backupReminderWarning;
        set => SetProperty(ref _backupReminderWarning, value);
    }

    public string LastBackupText
    {
        get => _lastBackupText;
        set => SetProperty(ref _lastBackupText, value);
    }

    public string BackupBadgeText
    {
        get => _backupBadgeText;
        set => SetProperty(ref _backupBadgeText, value);
    }

    public string BackupBadgeBrush
    {
        get => _backupBadgeBrush;
        set => SetProperty(ref _backupBadgeBrush, value);
    }

    public bool IsBackupHealthy
    {
        get => _isBackupHealthy;
        set => SetProperty(ref _isBackupHealthy, value);
    }

    public bool IsBackingUp
    {
        get => _isBackingUp;
        set => SetProperty(ref _isBackingUp, value);
    }

    public ICommand BackupNowDashboardCommand { get; }
    public ICommand NavigateToDataSettingsCommand { get; }

    public int TotalPatients
    {
        get => _totalPatients;
        set => SetProperty(ref _totalPatients, value);
    }

    public int PrescriptionsToday
    {
        get => _prescriptionsToday;
        set => SetProperty(ref _prescriptionsToday, value);
    }

    public int TotalPrescriptions
    {
        get => _totalPrescriptions;
        set => SetProperty(ref _totalPrescriptions, value);
    }

    public int TotalMedicinesInCatalog
    {
        get => _totalMedicinesInCatalog;
        set => SetProperty(ref _totalMedicinesInCatalog, value);
    }

    public int ActiveDraftsCount
    {
        get => _activeDraftsCount;
        set
        {
            if (SetProperty(ref _activeDraftsCount, value))
            {
                OnPropertyChanged(nameof(HasActiveDrafts));
            }
        }
    }

    private double _availableWidth;

    public double AvailableWidth
    {
        get => _availableWidth;
        set
        {
            if (SetProperty(ref _availableWidth, value))
            {
                OnPropertyChanged(nameof(StatCardColumns));
            }
        }
    }

    public int StatCardColumns
    {
        get
        {
            if (AvailableWidth > 0 && AvailableWidth < 480) return 1;
            if (IsWide) return 4;
            return 2;
        }
    }

    protected override void OnLayoutModeChanged(LayoutMode newMode)
    {
        base.OnLayoutModeChanged(newMode);
        OnPropertyChanged(nameof(StatCardColumns));
    }

    public bool HasActiveDrafts => ActiveDraftsCount > 0;

    public ObservableCollection<PrescriptionSummaryDto> RecentPrescriptions { get; } = new();
    public ObservableCollection<PatientDto> RecentPatients { get; } = new();
    public ObservableCollection<DraftSummaryDto> ActiveDrafts { get; } = new();

    public ICommand NewPrescriptionCommand { get; }
    public ICommand ViewAllPatientsCommand { get; }
    public ICommand ViewAllPrescriptionsCommand { get; }
    public ICommand RefreshCommand { get; }
    public ICommand ResumeDraftCommand { get; }
    public ICommand DiscardDraftCommand { get; }
    public ICommand SnoozeBackupReminderCommand { get; }

    public DashboardViewModel(
        IDashboardService dashboardService,
        INavigationService navigationService,
        IDraftService draftService,
        IAutoBackupService? autoBackupService = null,
        IBackupService? backupService = null,
        IAppPaths? appPaths = null,
        IProtectionStatusService? protectionStatusService = null,
        IAppPreferencesService? preferencesService = null)
    {
        _dashboardService = dashboardService;
        _navigationService = navigationService;
        _draftService = draftService;
        _autoBackupService = autoBackupService;
        _backupService = backupService;
        _appPaths = appPaths;
        _protectionStatusService = protectionStatusService;
        _preferencesService = preferencesService;

        NewPrescriptionCommand = new RelayCommand(() => _navigationService.NavigateTo(NavigationDestination.NewPrescription));
        ViewAllPatientsCommand = new RelayCommand(() => _navigationService.NavigateTo(NavigationDestination.Patients));
        ViewAllPrescriptionsCommand = new RelayCommand(() => _navigationService.NavigateTo(NavigationDestination.PrescriptionHistory));
        RefreshCommand = new AsyncRelayCommand(LoadStatsAsync);

        NavigateToDataSettingsCommand = new RelayCommand(() => _navigationService.NavigateTo(NavigationDestination.Settings));

        BackupNowDashboardCommand = new AsyncRelayCommand(async () =>
        {
            if (_autoBackupService != null)
            {
                try
                {
                    IsBackingUp = true;
                    await _autoBackupService.RunAutoBackupAsync();
                    await LoadStatsAsync();
                }
                finally
                {
                    IsBackingUp = false;
                }
            }
            else if (_backupService != null && _appPaths != null)
            {
                try
                {
                    IsBackingUp = true;
                    await _backupService.CreateBackupAsync(_appPaths.BackupsDirectory);
                    await LoadStatsAsync();
                }
                finally
                {
                    IsBackingUp = false;
                }
            }
        });

        ResumeDraftCommand = new RelayCommand<DraftSummaryDto>(draft =>
        {
            if (draft != null)
            {
                _navigationService.NavigateTo(NavigationDestination.NewPrescription, draft.DraftKey);
            }
        });

        DiscardDraftCommand = new AsyncRelayCommand<DraftSummaryDto>(async draft =>
        {
            if (draft != null)
            {
                await _draftService.DiscardAsync(draft.DraftKey);
                await LoadStatsAsync();
            }
        });

        SnoozeBackupReminderCommand = new AsyncRelayCommand(async () =>
        {
            if (_preferencesService != null)
            {
                var prefs = _preferencesService.GetPreferences();
                prefs.BackupReminderSnoozeUntilUtc = DateTime.UtcNow.AddDays(7);
                await _preferencesService.SavePreferencesAsync(prefs);
            }
            ShowBackupReminderBanner = false;
        });
    }

    public override async Task InitializeAsync(object? parameter = null)
    {
        await LoadStatsAsync();
    }

    private async Task LoadStatsAsync()
    {
        try
        {
            IsBusy = true;
            BusyMessage = "Loading clinic metrics...";

            var stats = await _dashboardService.GetDashboardStatsAsync();

            TotalPatients = stats.TotalPatients;
            PrescriptionsToday = stats.PrescriptionsToday;
            TotalPrescriptions = stats.TotalPrescriptions;
            TotalMedicinesInCatalog = stats.TotalMedicinesInCatalog;

            RecentPrescriptions.Clear();
            foreach (var rx in stats.RecentPrescriptions.Take(6))
            {
                RecentPrescriptions.Add(rx);
            }

            RecentPatients.Clear();
            foreach (var pt in stats.RecentPatients.Take(6))
            {
                RecentPatients.Add(pt);
            }

            var drafts = await _draftService.ListAsync();
            ActiveDrafts.Clear();
            foreach (var d in drafts)
            {
                ActiveDrafts.Add(d);
            }
            ActiveDraftsCount = drafts.Count;

            // Load backup protection status
            if (_protectionStatusService != null)
            {
                var protection = await _protectionStatusService.EvaluateAsync();
                LastBackupText = protection.StatusSummary;
                BackupBadgeText = protection.IsProtected ? "Protected" : "Not Protected";
                BackupBadgeBrush = protection.IsProtected ? "#059669" : "#D97706";
                IsBackupHealthy = protection.IsProtected;
                BackupReminderWarning = protection.WarningMessage;
                ShowBackupReminderBanner = protection.ShouldShowStartupReminder || protection.IsLiveDataInCloudSyncFolder;
            }
            else if (_autoBackupService != null)
            {
                var status = _autoBackupService.GetStatus();
                if (status.LastSuccessfulBackupUtc == null)
                {
                    LastBackupText = "No backups recorded yet";
                    BackupBadgeText = "Backup Recommended";
                    BackupBadgeBrush = "#D97706";
                    IsBackupHealthy = false;
                }
                else
                {
                    var hours = (DateTime.UtcNow - status.LastSuccessfulBackupUtc.Value).TotalHours;
                    if (hours <= 24 && status.LastAttemptSuccess)
                    {
                        LastBackupText = $"Last backup: {status.LastSuccessfulBackupUtc.Value.ToLocalTime():g} • Database Protected";
                        BackupBadgeText = "Protected";
                        BackupBadgeBrush = "#059669";
                        IsBackupHealthy = true;
                    }
                    else
                    {
                        LastBackupText = $"Last backup: {status.LastSuccessfulBackupUtc.Value.ToLocalTime():g} • Backup Overdue";
                        BackupBadgeText = "Attention";
                        BackupBadgeBrush = "#D97706";
                        IsBackupHealthy = false;
                    }
                }
            }
            else
            {
                LastBackupText = "Backup system active";
                BackupBadgeText = "Active";
                BackupBadgeBrush = "#059669";
                IsBackupHealthy = true;
            }
        }
        catch (Exception)
        {
            // Logging handled at service level
        }
        finally
        {
            IsBusy = false;
        }
    }
}
