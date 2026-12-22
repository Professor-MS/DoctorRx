using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using DoctorRx.Application.Common;
using DoctorRx.Application.DTOs;

namespace DoctorRx.Application.Interfaces;

public interface IMedicineSearchService
{
    Task<IReadOnlyList<MedicineDto>> SearchAsync(string query, int maxResults = 50, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<MedicineDto>> SearchAsync(MedicineSearchCriteria criteria, CancellationToken cancellationToken = default);
}

public interface IMedicineService
{
    Task<IReadOnlyList<MedicineDto>> GetMedicinesPagedAsync(int pageNumber, int pageSize = 50, CancellationToken cancellationToken = default);
    Task<PagedResult<MedicineDto>> GetMedicinesPagedAsync(string? searchText, string? dosageForm, bool includeInactive, int pageNumber, int pageSize, string? sortOrder = null, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<MedicineDto>> SearchMedicinesAsync(string query, int maxResults = 50, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<MedicineDto>> SearchMedicinesAsync(MedicineSearchCriteria criteria, CancellationToken cancellationToken = default);
    Task<MedicineDto?> GetMedicineByIdAsync(int id, CancellationToken cancellationToken = default);
    Task<Result<MedicineDto>> CreateMedicineAsync(CreateMedicineDto dto, bool allowDuplicate = false, CancellationToken cancellationToken = default);
    Task<Result<MedicineDto>> UpdateMedicineAsync(UpdateMedicineDto dto, bool allowDuplicate = false, CancellationToken cancellationToken = default);
    Task<Result> DeleteMedicineAsync(int id, CancellationToken cancellationToken = default);
    Task<Result> PurgeMedicineAsync(int id, CancellationToken cancellationToken = default);
    Task<MedicineUsageSummaryDto> GetMedicineUsageSummaryAsync(int id, CancellationToken cancellationToken = default);
}

public interface IDoctorService
{
    Task<DoctorDto?> GetActiveDoctorAsync(CancellationToken cancellationToken = default);
    Task<Result<DoctorDto>> CreateDoctorAsync(CreateDoctorDto dto, CancellationToken cancellationToken = default);
    Task<Result<DoctorDto>> UpdateDoctorAsync(UpdateDoctorDto dto, CancellationToken cancellationToken = default);
    Task<Result<DoctorDto>> SwitchActiveDoctorAsync(int doctorId, CancellationToken cancellationToken = default);
}

public interface IBrandingImageService
{
    Task<Result<int>> SaveDoctorImageAsync(int doctorId, DoctorRx.Domain.Entities.BrandingImageKind kind, byte[] rawBytes, string fileName, CancellationToken cancellationToken = default);
    Task<Result> ClearDoctorImageAsync(int doctorId, DoctorRx.Domain.Entities.BrandingImageKind kind, CancellationToken cancellationToken = default);
    Task<byte[]?> GetImageBytesAsync(int imageId, CancellationToken cancellationToken = default);
}

public interface IDashboardService
{
    Task<DashboardStatsDto> GetDashboardStatsAsync(CancellationToken cancellationToken = default);
}

public interface IDatabaseInitializer
{
    Task InitializeAsync(CancellationToken cancellationToken = default);
}

public interface IPrescriptionComposerValidator
{
    ComposerValidationResult Validate(PrescriptionComposerState state);
}
