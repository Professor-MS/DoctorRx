using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using DoctorRx.Application.DTOs;
using DoctorRx.Application.Interfaces;
using DoctorRx.Domain.Enums;
using DoctorRx.Domain.Models;
using DoctorRx.Presentation.Services;

namespace DoctorRx.Presentation.ViewModels;

public class PrescriptionHistoryViewModel : ViewModelBase
{
    public override NavigationSection NavigationSection => NavigationSection.PrescriptionHistory;

    private readonly IPrescriptionService _prescriptionService;
    private readonly INavigationService _navigationService;
    private readonly IDialogService _dialogService;
    private readonly IPrescriptionHistoryFilterSessionService _filterSession;
    private readonly IPrintPreviewLauncher _printLauncher;
    private readonly IPrescriptionPdfExporter _pdfExporter;
    private readonly IWhatsAppShareService? _whatsAppShareService;

    private CancellationTokenSource? _searchCts;
    private CancellationTokenSource? _activeLoadCts;
    private int _searchSequence;
    private bool _isLoading;
    private bool _hasReachedEnd;
    private int _totalCount;
    private bool _isCountCapped;
    private PrescriptionHistoryItemDto? _selectedPrescription;
    private string? _errorMessage;

    public IReadOnlyList<PrescriptionDatePreset> AvailableDatePresets { get; } =
        Enum.GetValues<PrescriptionDatePreset>();

    public IReadOnlyList<PrescriptionStatusSearchFilter> AvailableStatusFilters { get; } =
        Enum.GetValues<PrescriptionStatusSearchFilter>();

    public IReadOnlyList<PrescriptionSortOption> AvailableSortOptions { get; } =
        Enum.GetValues<PrescriptionSortOption>();

    public ObservableCollection<PrescriptionHistoryItemDto> Prescriptions { get; } = new();

    public PrescriptionHistoryItemDto? SelectedPrescription
    {
        get => _selectedPrescription;
        set
        {
            if (SetProperty(ref _selectedPrescription, value))
            {
                _filterSession.SelectedPrescriptionId = value?.Id;
            }
        }
    }

    public bool IsLoading
    {
        get => _isLoading;
        private set => SetProperty(ref _isLoading, value);
    }

    public string? ErrorMessage
    {
        get => _errorMessage;
        private set
        {
            if (SetProperty(ref _errorMessage, value))
            {
                OnPropertyChanged(nameof(HasError));
            }
        }
    }

    public bool HasError => !string.IsNullOrEmpty(ErrorMessage);

    public string SearchText
    {
        get => _filterSession.SearchText;
        set
        {
            if (_filterSession.SearchText != value)
            {
                _filterSession.SearchText = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(HasSearchText));
                OnPropertyChanged(nameof(HasActiveFilters));
                QueueDebouncedSearch();
            }
        }
    }

    public bool HasSearchText => !string.IsNullOrWhiteSpace(SearchText);

    public PrescriptionDatePreset DatePreset
    {
        get => _filterSession.DatePreset;
        set
        {
            if (_filterSession.DatePreset != value)
            {
                _filterSession.DatePreset = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsCustomDateRange));
                OnPropertyChanged(nameof(HasActiveFilters));
                _ = LoadPrescriptionsAsync(resetPage: true);
            }
        }
    }

    public bool IsCustomDateRange => DatePreset == PrescriptionDatePreset.Custom;

    public DateTime? FromDate
    {
        get => _filterSession.FromDate?.ToDateTime(TimeOnly.MinValue);
        set
        {
            var dateOnly = value.HasValue ? DateOnly.FromDateTime(value.Value) : (DateOnly?)null;
            if (_filterSession.FromDate != dateOnly)
            {
                _filterSession.FromDate = dateOnly;
                OnPropertyChanged();
                OnPropertyChanged(nameof(HasActiveFilters));
                if (IsCustomDateRange)
                {
                    _ = LoadPrescriptionsAsync(resetPage: true);
                }
            }
        }
    }

    public DateTime? ToDate
    {
        get => _filterSession.ToDate?.ToDateTime(TimeOnly.MinValue);
        set
        {
            var dateOnly = value.HasValue ? DateOnly.FromDateTime(value.Value) : (DateOnly?)null;
            if (_filterSession.ToDate != dateOnly)
            {
                _filterSession.ToDate = dateOnly;
                OnPropertyChanged();
                OnPropertyChanged(nameof(HasActiveFilters));
                if (IsCustomDateRange)
                {
                    _ = LoadPrescriptionsAsync(resetPage: true);
                }
            }
        }
    }

    public PrescriptionStatusSearchFilter StatusFilter
    {
        get => _filterSession.StatusFilter;
        set
        {
            if (_filterSession.StatusFilter != value)
            {
                _filterSession.StatusFilter = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(HasActiveFilters));
                _ = LoadPrescriptionsAsync(resetPage: true);
            }
        }
    }

    public bool IncludeReplaced
    {
        get => _filterSession.IncludeReplaced;
        set
        {
            if (_filterSession.IncludeReplaced != value)
            {
                _filterSession.IncludeReplaced = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(HasActiveFilters));
                _ = LoadPrescriptionsAsync(resetPage: true);
            }
        }
    }

    public PrescriptionSortOption SortOption
    {
        get => _filterSession.SortOption;
        set
        {
            if (_filterSession.SortOption != value)
            {
                _filterSession.SortOption = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(HasActiveFilters));
                _ = LoadPrescriptionsAsync(resetPage: true);
            }
        }
    }

    public int? PatientId
    {
        get => _filterSession.PatientId;
        set
        {
            if (_filterSession.PatientId != value)
            {
                _filterSession.PatientId = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(HasPatientFilter));
                OnPropertyChanged(nameof(PatientFilterChipText));
                OnPropertyChanged(nameof(HasActiveFilters));
                _ = LoadPrescriptionsAsync(resetPage: true);
            }
        }
    }

    public string? PatientFilterName
    {
        get => _filterSession.PatientName;
        set
        {
            if (_filterSession.PatientName != value)
            {
                _filterSession.PatientName = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(HasPatientFilter));
                OnPropertyChanged(nameof(PatientFilterChipText));
            }
        }
    }

    public bool HasPatientFilter => PatientId.HasValue;
    public string PatientFilterChipText => !string.IsNullOrEmpty(PatientFilterName) ? $"Patient: {PatientFilterName}" : $"Patient #{PatientId}";

    public bool HasActiveFilters => _filterSession.HasActiveFilters;

    public int PageNumber
    {
        get => _filterSession.PageNumber;
        set
        {
            if (_filterSession.PageNumber != value)
            {
                _filterSession.PageNumber = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(HasPreviousPage));
                OnPropertyChanged(nameof(HasNextPage));
                OnPropertyChanged(nameof(PageSummaryText));
            }
        }
    }

    public int PageSize
    {
        get => _filterSession.PageSize;
        set
        {
            if (_filterSession.PageSize != value)
            {
                _filterSession.PageSize = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(TotalPages));
                OnPropertyChanged(nameof(HasPreviousPage));
                OnPropertyChanged(nameof(HasNextPage));
                OnPropertyChanged(nameof(PageSummaryText));
            }
        }
    }

    private bool _isLoadingMore;
    public bool IsLoadingMore
    {
        get => _isLoadingMore;
        private set
        {
            if (SetProperty(ref _isLoadingMore, value))
            {
                OnPropertyChanged(nameof(CanLoadMore));
                (LoadMoreCommand as IRelayCommand)?.NotifyCanExecuteChanged();
            }
        }
    }

    public int TotalCount
    {
        get => _totalCount;
        private set
        {
            if (SetProperty(ref _totalCount, value))
            {
                OnPropertyChanged(nameof(TotalPages));
                OnPropertyChanged(nameof(HasPreviousPage));
                OnPropertyChanged(nameof(HasNextPage));
                OnPropertyChanged(nameof(HasMorePrescriptions));
                OnPropertyChanged(nameof(CanLoadMore));
                OnPropertyChanged(nameof(PageSummaryText));
            }
        }
    }

    public bool IsCountCapped
    {
        get => _isCountCapped;
        private set
        {
            if (SetProperty(ref _isCountCapped, value))
            {
                OnPropertyChanged(nameof(PageSummaryText));
            }
        }
    }

    public int TotalPages => Math.Max(1, (int)Math.Ceiling((double)TotalCount / Math.Max(1, PageSize)));

    public bool HasPreviousPage => PageNumber > 1;

    public bool HasNextPage => HasMorePrescriptions;

    public bool HasMorePrescriptions
    {
        get
        {
            if (TotalCount == 0) return false;
            if (_hasReachedEnd) return false;
            if (IsCountCapped) return true;
            return Prescriptions.Count < TotalCount;
        }
    }

    public bool CanLoadMore => HasMorePrescriptions && !IsLoading && !IsLoadingMore;

    public double ScrollPosition
    {
        get => _filterSession.ScrollPosition;
        set => _filterSession.ScrollPosition = value;
    }

    public string PageSummaryText
    {
        get
        {
            if (TotalCount == 0) return "No prescriptions found";
            if (IsCountCapped && !_hasReachedEnd)
            {
                var displayCap = Math.Max(TotalCount, Prescriptions.Count);
                return $"Showing {Prescriptions.Count:N0} of {displayCap:N0}+ prescriptions";
            }
            var total = Math.Max(TotalCount, Prescriptions.Count);
            return $"Showing {Prescriptions.Count:N0} of {total:N0} prescriptions";
        }
    }

    public ICommand ClearSearchCommand { get; }
    public ICommand ClearFiltersCommand { get; }
    public ICommand ClearPatientFilterCommand { get; }
    public ICommand RefreshCommand { get; }
    public ICommand RetryCommand { get; }
    public ICommand LoadMoreCommand { get; }
    public ICommand NextPageCommand { get; }
    public ICommand PreviousPageCommand { get; }
    public ICommand FirstPageCommand { get; }
    public ICommand LastPageCommand { get; }
    public ICommand OpenDetailCommand { get; }
    public ICommand PrintPrescriptionCommand { get; }
    public ICommand SaveAsPdfCommand { get; }
    public ICommand ShareOnWhatsAppCommand { get; }

    public PrescriptionHistoryViewModel(
        IPrescriptionService? prescriptionService = null,
        INavigationService? navigationService = null,
        IDialogService? dialogService = null,
        IPrescriptionHistoryFilterSessionService? filterSession = null,
        IPrintPreviewLauncher? printLauncher = null,
        IPrescriptionPdfExporter? pdfExporter = null,
        IWhatsAppShareService? whatsAppShareService = null)
    {
        _prescriptionService = prescriptionService ?? null!;
        _navigationService = navigationService ?? null!;
        _dialogService = dialogService ?? new DialogService();
        _filterSession = filterSession ?? new PrescriptionHistoryFilterSessionService();
        _printLauncher = printLauncher ?? new PrintPreviewLauncher(_dialogService);
        _pdfExporter = pdfExporter ?? new PrescriptionPdfExporter(_dialogService);
        _whatsAppShareService = whatsAppShareService;

        ClearSearchCommand = new RelayCommand(() => SearchText = string.Empty);
        ClearFiltersCommand = new RelayCommand(ClearAllFilters);
        ClearPatientFilterCommand = new RelayCommand(() =>
        {
            PatientId = null;
            PatientFilterName = null;
        });
        RefreshCommand = new AsyncRelayCommand(() => LoadPrescriptionsAsync(resetPage: false));
        RetryCommand = new AsyncRelayCommand(() => LoadPrescriptionsAsync(resetPage: false));
        LoadMoreCommand = new AsyncRelayCommand(LoadMorePrescriptionsAsync, () => CanLoadMore);
        NextPageCommand = LoadMoreCommand;
        PreviousPageCommand = new AsyncRelayCommand(GoToPreviousPageAsync, () => HasPreviousPage);
        FirstPageCommand = new AsyncRelayCommand(GoToFirstPageAsync, () => HasPreviousPage);
        LastPageCommand = LoadMoreCommand;
        OpenDetailCommand = new RelayCommand<PrescriptionHistoryItemDto>(OpenPrescriptionDetail);
        PrintPrescriptionCommand = new AsyncRelayCommand<PrescriptionHistoryItemDto>(PrintPrescriptionAsync);
        SaveAsPdfCommand = new AsyncRelayCommand<PrescriptionHistoryItemDto>(SaveAsPdfAsync);
        ShareOnWhatsAppCommand = new AsyncRelayCommand<PrescriptionHistoryItemDto>(ShareOnWhatsAppAsync);
    }

    public override async Task InitializeAsync(object? parameter = null)
    {
        ErrorMessage = null;
        OnPropertyChanged(nameof(SearchText));
        OnPropertyChanged(nameof(DatePreset));
        OnPropertyChanged(nameof(FromDate));
        OnPropertyChanged(nameof(ToDate));
        OnPropertyChanged(nameof(IsCustomDateRange));
        OnPropertyChanged(nameof(StatusFilter));
        OnPropertyChanged(nameof(IncludeReplaced));
        OnPropertyChanged(nameof(PatientId));
        OnPropertyChanged(nameof(PatientFilterName));
        OnPropertyChanged(nameof(HasPatientFilter));
        OnPropertyChanged(nameof(SortOption));
        OnPropertyChanged(nameof(HasActiveFilters));
        OnPropertyChanged(nameof(HasSearchText));

        await LoadPrescriptionsAsync(resetPage: false);
    }

    private void QueueDebouncedSearch()
    {
        _searchCts?.Cancel();
        _searchCts?.Dispose();
        _searchCts = new CancellationTokenSource();
        var token = _searchCts.Token;

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(250, token);
                if (!token.IsCancellationRequested)
                {
                    await LoadPrescriptionsAsync(resetPage: true);
                }
            }
            catch (OperationCanceledException)
            {
                // Expected when new keystroke arrives
            }
        }, token);
    }

    public async Task LoadPrescriptionsAsync(bool resetPage)
    {
        if (resetPage)
        {
            PageNumber = 1;
            _hasReachedEnd = false;
        }

        var sequence = Interlocked.Increment(ref _searchSequence);
        _activeLoadCts?.Cancel();
        _activeLoadCts?.Dispose();
        _activeLoadCts = new CancellationTokenSource();
        var ct = _activeLoadCts.Token;

        try
        {
            IsLoading = true;
            ErrorMessage = null;

            var criteria = new PrescriptionSearchCriteria(
                SearchText: SearchText,
                DatePreset: DatePreset,
                FromDate: _filterSession.FromDate,
                ToDate: _filterSession.ToDate,
                StatusFilter: StatusFilter,
                IncludeReplaced: IncludeReplaced,
                PatientId: _filterSession.PatientId,
                SortOption: SortOption,
                PageNumber: PageNumber,
                PageSize: PageSize
            );

            var result = await _prescriptionService.SearchPrescriptionsAsync(criteria, ct);

            // Stale-result protection: ignore results if cancelled or a newer query was issued
            if (ct.IsCancellationRequested || sequence != _searchSequence)
            {
                return;
            }

            Prescriptions.Clear();
            foreach (var item in result.Items)
            {
                Prescriptions.Add(item);
            }

            TotalCount = result.TotalCount;
            IsCountCapped = result.IsCountCapped;
            _hasReachedEnd = !result.IsCountCapped && Prescriptions.Count >= result.TotalCount;

            if (_filterSession.SelectedPrescriptionId.HasValue)
            {
                SelectedPrescription = Prescriptions.FirstOrDefault(p => p.Id == _filterSession.SelectedPrescriptionId.Value);
            }

            OnPropertyChanged(nameof(HasPreviousPage));
            OnPropertyChanged(nameof(HasNextPage));
            OnPropertyChanged(nameof(HasMorePrescriptions));
            OnPropertyChanged(nameof(CanLoadMore));
            (LoadMoreCommand as IRelayCommand)?.NotifyCanExecuteChanged();
            OnPropertyChanged(nameof(PageSummaryText));
        }
        catch (OperationCanceledException)
        {
            // Cancelled query must NOT clear existing results or set error message
            return;
        }
        catch (Exception ex)
        {
            if (sequence == _searchSequence)
            {
                var refId = $"HIST-ERR-{Guid.NewGuid().ToString("N")[..8].ToUpperInvariant()}";
                Serilog.Log.Error(ex, "Failed to load prescriptions. ReferenceId: {RefId}", refId);
                ErrorMessage = $"Failed to load prescriptions. Please try again. (Ref: {refId})";
            }
        }
        finally
        {
            if (sequence == _searchSequence)
            {
                IsLoading = false;
            }
        }
    }

    public async Task LoadMorePrescriptionsAsync()
    {
        if (IsLoadingMore || !HasMorePrescriptions) return;

        try
        {
            IsLoadingMore = true;
            int nextPage = PageNumber + 1;

            var criteria = new PrescriptionSearchCriteria(
                SearchText: SearchText,
                DatePreset: DatePreset,
                FromDate: _filterSession.FromDate,
                ToDate: _filterSession.ToDate,
                StatusFilter: StatusFilter,
                IncludeReplaced: IncludeReplaced,
                PatientId: _filterSession.PatientId,
                SortOption: SortOption,
                PageNumber: nextPage,
                PageSize: PageSize
            );

            var result = await _prescriptionService.SearchPrescriptionsAsync(criteria);
            PageNumber = nextPage;
            TotalCount = result.TotalCount;
            IsCountCapped = result.IsCountCapped;

            foreach (var item in result.Items)
            {
                Prescriptions.Add(item);
            }

            if (result.IsCountCapped)
            {
                if (result.Items.Count < criteria.PageSize)
                {
                    _hasReachedEnd = true;
                    IsCountCapped = false;
                    TotalCount = Prescriptions.Count;
                }
            }
            else
            {
                if (Prescriptions.Count >= result.TotalCount || result.Items.Count == 0)
                {
                    _hasReachedEnd = true;
                }
            }

            OnPropertyChanged(nameof(HasPreviousPage));
            OnPropertyChanged(nameof(HasNextPage));
            OnPropertyChanged(nameof(HasMorePrescriptions));
            OnPropertyChanged(nameof(CanLoadMore));
            (LoadMoreCommand as IRelayCommand)?.NotifyCanExecuteChanged();
            OnPropertyChanged(nameof(PageSummaryText));
        }
        catch (Exception ex)
        {
            var refId = $"HIST-ERR-{Guid.NewGuid().ToString("N")[..8].ToUpperInvariant()}";
            Serilog.Log.Error(ex, "Failed to load more prescriptions. ReferenceId: {RefId}", refId);
            ErrorMessage = $"Unable to load more prescriptions. Please try again. (Ref: {refId})";
        }
        finally
        {
            IsLoadingMore = false;
        }
    }

    private void ClearAllFilters()
    {
        _filterSession.Reset();
        OnPropertyChanged(nameof(SearchText));
        OnPropertyChanged(nameof(DatePreset));
        OnPropertyChanged(nameof(FromDate));
        OnPropertyChanged(nameof(ToDate));
        OnPropertyChanged(nameof(IsCustomDateRange));
        OnPropertyChanged(nameof(StatusFilter));
        OnPropertyChanged(nameof(IncludeReplaced));
        OnPropertyChanged(nameof(PatientId));
        OnPropertyChanged(nameof(PatientFilterName));
        OnPropertyChanged(nameof(HasPatientFilter));
        OnPropertyChanged(nameof(SortOption));
        OnPropertyChanged(nameof(HasActiveFilters));
        OnPropertyChanged(nameof(HasSearchText));
        _ = LoadPrescriptionsAsync(resetPage: true);
    }

    private async Task GoToNextPageAsync()
    {
        if (HasNextPage)
        {
            PageNumber++;
            await LoadPrescriptionsAsync(resetPage: false);
        }
    }

    private async Task GoToPreviousPageAsync()
    {
        if (HasPreviousPage)
        {
            PageNumber--;
            await LoadPrescriptionsAsync(resetPage: false);
        }
    }

    private async Task GoToFirstPageAsync()
    {
        if (PageNumber != 1)
        {
            PageNumber = 1;
            await LoadPrescriptionsAsync(resetPage: false);
        }
    }

    private async Task GoToLastPageAsync()
    {
        if (PageNumber != TotalPages)
        {
            PageNumber = TotalPages;
            await LoadPrescriptionsAsync(resetPage: false);
        }
    }

    public void OpenPrescriptionDetail(PrescriptionHistoryItemDto? item)
    {
        var target = item ?? SelectedPrescription;
        if (target == null) return;

        _filterSession.SelectedPrescriptionId = target.Id;
        _navigationService.NavigateTo(NavigationDestination.PrescriptionDetail, target.Id);
    }

    private async Task PrintPrescriptionAsync(PrescriptionHistoryItemDto? item)
    {
        var target = item ?? SelectedPrescription;
        if (target == null) return;

        try
        {
            var detail = await _prescriptionService.GetPrescriptionByIdAsync(target.Id);
            if (detail == null)
            {
                _dialogService.ShowError("Print Error", $"Prescription {target.PrescriptionNumber} could not be loaded.");
                return;
            }

            _printLauncher.Launch(detail);
        }
        catch (Exception ex)
        {
            var refId = $"PRN-ERR-{Guid.NewGuid().ToString("N")[..8].ToUpperInvariant()}";
            Serilog.Log.Error(ex, "Failed to open print preview. ReferenceId: {RefId}", refId);
            _dialogService.ShowError("Print Error", $"Unable to open print preview. Please try again.\n\nReference ID: {refId}");
        }
    }

    private async Task SaveAsPdfAsync(PrescriptionHistoryItemDto? item)
    {
        var target = item ?? SelectedPrescription;
        if (target == null) return;

        try
        {
            var detail = await _prescriptionService.GetPrescriptionByIdAsync(target.Id);
            if (detail == null)
            {
                _dialogService.ShowError("PDF Export Failed", $"Prescription {target.PrescriptionNumber} could not be loaded.");
                return;
            }

            await _pdfExporter.ExportAsync(detail);
        }
        catch (Exception ex)
        {
            var refId = $"PDF-ERR-{Guid.NewGuid().ToString("N")[..8].ToUpperInvariant()}";
            Serilog.Log.Error(ex, "Failed to export prescription PDF from history. ReferenceId: {RefId}", refId);
            _dialogService.ShowError("PDF Export Failed", $"Unable to export PDF. Please try again.\n\nReference ID: {refId}");
        }
    }

    private async Task ShareOnWhatsAppAsync(PrescriptionHistoryItemDto? item)
    {
        var target = item ?? SelectedPrescription;
        if (target == null || _whatsAppShareService == null) return;

        try
        {
            var detail = await _prescriptionService.GetPrescriptionByIdAsync(target.Id);
            if (detail == null)
            {
                _dialogService.ShowError("WhatsApp Share Failed", $"Prescription {target.PrescriptionNumber} could not be loaded.");
                return;
            }

            await _whatsAppShareService.SharePrescriptionAsync(detail);
        }
        catch (Exception ex)
        {
            var refId = $"WA-ERR-{Guid.NewGuid().ToString("N")[..8].ToUpperInvariant()}";
            Serilog.Log.Error(ex, "Failed to start WhatsApp share from history. ReferenceId: {RefId}", refId);
            _dialogService.ShowError("WhatsApp Share Failed", $"Unable to share prescription. Please try again.\n\nReference ID: {refId}");
        }
    }
}
