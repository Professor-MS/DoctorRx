using System;
using DoctorRx.Domain.Common;

namespace DoctorRx.Domain.Entities;

public enum BrandingImageKind
{
    ClinicLogo = 1,
    DoctorSignature = 2
}

/// <summary>
/// Immutable, versioned clinic logo or doctor signature image stored inside SQLite
/// so backups and sealed prescriptions remain self-contained and reproducible.
/// </summary>
public class DoctorBrandingImage : EntityBase
{
    public int DoctorId { get; set; }
    public BrandingImageKind ImageKind { get; set; }
    public int Version { get; set; }
    public string ContentType { get; set; } = "image/png";
    public byte[] ImageBytes { get; set; } = Array.Empty<byte>();
    public int WidthPx { get; set; }
    public int HeightPx { get; set; }
    public DateTime CreatedAtUtc { get; set; }

    public Doctor? Doctor { get; set; }
}
