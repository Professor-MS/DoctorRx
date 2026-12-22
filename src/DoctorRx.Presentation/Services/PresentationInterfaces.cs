using System;
using DoctorRx.Presentation.ViewModels;

namespace DoctorRx.Presentation.Services;

public enum NavigationDestination
{
    Dashboard,
    NewPrescription,
    Patients,
    PrescriptionHistory,
    Medicines,
    Investigations,
    Settings,
    PrescriptionDetail
}

public enum NavigationSection
{
    Dashboard,
    NewPrescription,
    Patients,
    PrescriptionHistory,
    Medicines,
    Investigations,
    Settings
}

public interface INavigationService
{
    ViewModelBase? CurrentViewModel { get; }
    NavigationDestination CurrentDestination { get; }
    NavigationDestination? PreviousDestination => null;
    event Action<ViewModelBase>? CurrentViewModelChanged;

    void NavigateTo(NavigationDestination destination, object? parameter = null);
    void GoBack() { }
}

public interface IDialogService
{
    void ShowInformation(string title, string message);
    void ShowWarning(string title, string message);
    void ShowError(string title, string message);
    bool ShowConfirmation(string title, string message);
    bool ShowConfirmation(string title, string message, string confirmText, string cancelText) => ShowConfirmation(title, message);
    bool? ShowConfirmationWithCancel(string title, string message, string yesText = "Yes", string noText = "No", string cancelText = "Cancel");
}

public interface IPrintPreviewLauncher
{
    void Launch(DoctorRx.Application.DTOs.PrescriptionDetailDto prescription);
}

public interface IInvestigationPrintLauncher
{
    void Launch(DoctorRx.Application.DTOs.InvestigationRequestDetailDto request);
}

public interface IPrescriptionPdfExporter
{
    System.Threading.Tasks.Task ExportAsync(DoctorRx.Application.DTOs.PrescriptionDetailDto prescription);
}
