using System;
using System.Threading;
using System.Threading.Tasks;
using DoctorRx.Domain.Common;
using DoctorRx.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace DoctorRx.Infrastructure.Data;

public class DoctorRxDbContext : DbContext
{
    public DoctorRxDbContext(DbContextOptions<DoctorRxDbContext> options) : base(options)
    {
    }

    public DbSet<Patient> Patients => Set<Patient>();
    public DbSet<Doctor> Doctors => Set<Doctor>();
    public DbSet<Medicine> Medicines => Set<Medicine>();
    public DbSet<Prescription> Prescriptions => Set<Prescription>();
    public DbSet<PrescriptionMedicine> PrescriptionMedicines => Set<PrescriptionMedicine>();
    public DbSet<NumberSequence> NumberSequences => Set<NumberSequence>();
    public DbSet<Draft> Drafts => Set<Draft>();
    public DbSet<PatientSearchToken> PatientSearchTokens => Set<PatientSearchToken>();
    public DbSet<MedicineSearchToken> MedicineSearchTokens => Set<MedicineSearchToken>();
    public DbSet<PrescriptionSearchToken> PrescriptionSearchTokens => Set<PrescriptionSearchToken>();
    public DbSet<AppMeta> AppMetas => Set<AppMeta>();
    public DbSet<InvestigationCatalogItem> InvestigationCatalogItems => Set<InvestigationCatalogItem>();
    public DbSet<InvestigationRequest> InvestigationRequests => Set<InvestigationRequest>();
    public DbSet<InvestigationRequestItem> InvestigationRequestItems => Set<InvestigationRequestItem>();
    public DbSet<DoctorBrandingImage> DoctorBrandingImages => Set<DoctorBrandingImage>();
    public DbSet<AuditEvent> AuditEvents => Set<AuditEvent>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // Patient configuration
        modelBuilder.Entity<Patient>(entity =>
        {
            entity.ToTable("Patients");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.RecordNumber).IsRequired().HasMaxLength(50);
            entity.HasIndex(e => e.RecordNumber).IsUnique().HasDatabaseName("IX_Patients_RecordNumber");

            entity.Property(e => e.Name).IsRequired().HasMaxLength(150);
            entity.Property(e => e.NormalizedName).IsRequired().HasMaxLength(150).UseCollation("NOCASE");
            entity.HasIndex(e => e.NormalizedName).HasDatabaseName("IX_Patients_NormalizedName");

            entity.Property(e => e.Phone).HasMaxLength(30);
            entity.Property(e => e.PhoneDigits).HasMaxLength(30);
            entity.HasIndex(e => e.PhoneDigits).HasDatabaseName("IX_Patients_PhoneDigits");

            entity.Property(e => e.IsArchived).HasDefaultValue(false);
            entity.HasIndex(e => e.IsArchived).HasDatabaseName("IX_Patients_IsArchived");

            entity.Property(e => e.Address).HasMaxLength(300);
            entity.Property(e => e.MedicalHistoryNotes).HasMaxLength(1000);
            entity.Property(e => e.KnownAllergies).HasMaxLength(500);

            entity.HasIndex(e => e.Name).HasDatabaseName("IX_Patients_Name");
            entity.HasIndex(e => e.Phone).HasDatabaseName("IX_Patients_Phone");
        });

        // Doctor configuration
        modelBuilder.Entity<Doctor>(entity =>
        {
            entity.ToTable("Doctors");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.TitlePrefix).IsRequired().HasMaxLength(20).HasDefaultValue("Dr.");
            entity.Property(e => e.Name).IsRequired().HasMaxLength(150);
            entity.Property(e => e.Qualification).IsRequired().HasMaxLength(150);
            entity.Property(e => e.RegistrationLabel).IsRequired().HasMaxLength(30).HasDefaultValue("Reg. No.");
            entity.Property(e => e.RegistrationNumber).IsRequired().HasMaxLength(50);
            entity.Property(e => e.Specialization).IsRequired().HasMaxLength(150);
            entity.Property(e => e.ClinicName).IsRequired().HasMaxLength(200);
            entity.Property(e => e.ClinicAddress).HasMaxLength(300);
            entity.Property(e => e.ClinicPhone).HasMaxLength(30);
            entity.Property(e => e.Email).HasMaxLength(100);

            entity.HasIndex(e => e.IsActive)
                .IsUnique()
                .HasFilter("IsActive = 1")
                .HasDatabaseName("IX_Doctors_SingleActive");
        });

        // DoctorBrandingImage configuration (immutable versioned logo & signature)
        modelBuilder.Entity<DoctorBrandingImage>(entity =>
        {
            entity.ToTable("DoctorBrandingImages");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.ContentType).IsRequired().HasMaxLength(50);
            entity.Property(e => e.ImageBytes).IsRequired();
            entity.HasIndex(e => new { e.DoctorId, e.ImageKind, e.Version })
                .IsUnique()
                .HasDatabaseName("IX_DoctorBrandingImages_Doctor_Kind_Version");
            entity.HasOne(e => e.Doctor)
                .WithMany()
                .HasForeignKey(e => e.DoctorId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // AuditEvents (sealed append-only audit trail; IDs and timestamps only)
        modelBuilder.Entity<AuditEvent>(entity =>
        {
            entity.ToTable("AuditEvents");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.UtcTimestamp).IsRequired();
            entity.Property(e => e.EventType).IsRequired().HasMaxLength(64);
            entity.Property(e => e.EntityType).IsRequired().HasMaxLength(64);
            entity.Property(e => e.EntityId).HasMaxLength(64);
            entity.Property(e => e.Outcome).IsRequired().HasMaxLength(32);
            entity.Property(e => e.AppVersion).IsRequired().HasMaxLength(32);
            entity.Property(e => e.Actor).HasMaxLength(64);
            entity.HasIndex(e => e.UtcTimestamp).HasDatabaseName("IX_AuditEvents_UtcTimestamp");
            entity.HasIndex(e => new { e.EventType, e.UtcTimestamp }).HasDatabaseName("IX_AuditEvents_EventType_UtcTimestamp");
        });

        // Medicine catalog configuration (Zero clinical defaults)
        modelBuilder.Entity<Medicine>(entity =>
        {
            entity.ToTable("Medicines");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Name).IsRequired().HasMaxLength(150);
            entity.Property(e => e.NormalizedName).IsRequired().HasMaxLength(150).UseCollation("NOCASE");
            entity.Property(e => e.GenericName).HasMaxLength(150).UseCollation("NOCASE");
            entity.Property(e => e.Form).IsRequired().HasMaxLength(50);
            entity.Property(e => e.Strength).HasMaxLength(50);
            entity.Property(e => e.Description).HasMaxLength(500);

            entity.Property(e => e.UsageCount).HasDefaultValue(0);
            entity.HasIndex(e => e.Name).HasDatabaseName("IX_Medicines_Name");
            entity.HasIndex(e => e.NormalizedName).HasDatabaseName("IX_Medicines_NormalizedName");
            entity.HasIndex(e => e.GenericName).HasDatabaseName("IX_Medicines_GenericName");
            entity.HasIndex(e => e.UsageCount).HasDatabaseName("IX_Medicines_UsageCount");
        });

        // Prescription configuration
        modelBuilder.Entity<Prescription>(entity =>
        {
            entity.ToTable("Prescriptions");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.PrescriptionNumber).IsRequired().HasMaxLength(50);
            entity.HasIndex(e => e.PrescriptionNumber).IsUnique().HasDatabaseName("IX_Prescriptions_Number");
            entity.HasIndex(e => e.PrescriptionDate).HasDatabaseName("IX_Prescriptions_Date");
            entity.HasIndex(e => new { e.PrescriptionDate, e.Id }).HasDatabaseName("IX_Prescriptions_Date_Id");
            entity.HasIndex(e => new { e.Status, e.PrescriptionDate }).HasDatabaseName("IX_Prescriptions_Status_Date");
            entity.HasIndex(e => new { e.PatientId, e.PrescriptionDate }).HasDatabaseName("IX_Prescriptions_PatientId_Date");

            entity.Property(e => e.Version).IsConcurrencyToken();
            entity.Property(e => e.CancellationReason).HasMaxLength(500);
            entity.Property(e => e.IsSealed);

            entity.Property(e => e.ChiefComplaints).HasMaxLength(1000);
            entity.Property(e => e.BloodPressure).HasMaxLength(20);
            entity.Property(e => e.PulseRate).HasMaxLength(20);
            entity.Property(e => e.Temperature).HasMaxLength(20);
            entity.Property(e => e.WeightKg).HasMaxLength(20);
            entity.Property(e => e.ClinicalNotes).HasMaxLength(2000);
            entity.Property(e => e.GeneralAdvice).HasMaxLength(2000);
            entity.Property(e => e.FollowUpText).HasMaxLength(200);

            // Owned Doctor Snapshot
            entity.OwnsOne(e => e.DoctorSnapshot, d =>
            {
                d.Property(x => x.TitlePrefix).HasColumnName("Doctor_TitlePrefix").IsRequired().HasMaxLength(20).HasDefaultValue("Dr.");
                d.Property(x => x.Name).HasColumnName("Doctor_Name").IsRequired().HasMaxLength(150);
                d.Property(x => x.Qualification).HasColumnName("Doctor_Qualification").IsRequired().HasMaxLength(150);
                d.Property(x => x.RegistrationLabel).HasColumnName("Doctor_RegistrationLabel").IsRequired().HasMaxLength(30).HasDefaultValue("Reg. No.");
                d.Property(x => x.RegistrationNumber).HasColumnName("Doctor_RegistrationNumber").IsRequired().HasMaxLength(50);
                d.Property(x => x.Specialization).HasColumnName("Doctor_Specialization").IsRequired().HasMaxLength(150);
                d.Property(x => x.Phone).HasColumnName("Doctor_Phone").HasMaxLength(30);
                d.Property(x => x.ClinicName).HasColumnName("Doctor_ClinicName").IsRequired().HasMaxLength(200);
                d.Property(x => x.ClinicAddress).HasColumnName("Doctor_ClinicAddress").HasMaxLength(300);
                d.Property(x => x.ClinicPhone).HasColumnName("Doctor_ClinicPhone").HasMaxLength(30);
                d.Property(x => x.HeaderText).HasColumnName("Doctor_HeaderText").HasMaxLength(500);
                d.Property(x => x.FooterText).HasColumnName("Doctor_FooterText").HasMaxLength(500);
                d.Property(x => x.LogoImageId).HasColumnName("Doctor_LogoImageId");
                d.Property(x => x.SignatureImageId).HasColumnName("Doctor_SignatureImageId");
            });

            // Owned Patient Snapshot
            entity.OwnsOne(e => e.PatientSnapshot, p =>
            {
                p.Property(x => x.Name).HasColumnName("Patient_Name").IsRequired().HasMaxLength(150);
                p.Property(x => x.Gender).HasColumnName("Patient_Gender").IsRequired();
                p.Property(x => x.AgeText).HasColumnName("Patient_AgeText").IsRequired().HasMaxLength(50);
                p.Property(x => x.Phone).HasColumnName("Patient_Phone").HasMaxLength(30);
                p.Property(x => x.KnownAllergies).HasColumnName("Patient_KnownAllergies").HasMaxLength(500);
            });

            // Relationships
            entity.HasOne(e => e.Patient)
                  .WithMany(p => p.Prescriptions)
                  .HasForeignKey(e => e.PatientId)
                  .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(e => e.Doctor)
                  .WithMany(d => d.Prescriptions)
                  .HasForeignKey(e => e.DoctorId)
                  .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(e => e.ParentPrescription)
                  .WithMany()
                  .HasForeignKey(e => e.ParentPrescriptionId)
                  .OnDelete(DeleteBehavior.Restrict);

            entity.HasMany(e => e.Items)
                  .WithOne(i => i.Prescription)
                  .HasForeignKey(i => i.PrescriptionId)
                  .OnDelete(DeleteBehavior.Cascade);
        });

        // PrescriptionMedicine configuration (Immutable Snapshot Rule)
        modelBuilder.Entity<PrescriptionMedicine>(entity =>
        {
            entity.ToTable("PrescriptionMedicines");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.MedicineName).IsRequired().HasMaxLength(150);
            entity.Property(e => e.GenericName).HasMaxLength(150);
            entity.Property(e => e.Form).IsRequired().HasMaxLength(50);
            entity.Property(e => e.Strength).HasMaxLength(50);
            entity.Property(e => e.Dose).IsRequired().HasMaxLength(50);
            entity.Property(e => e.Frequency).IsRequired().HasMaxLength(50);
            entity.Property(e => e.Timing).HasMaxLength(100);
            entity.Property(e => e.WithWhat).HasMaxLength(100);
            entity.Property(e => e.Route).IsRequired().HasMaxLength(50);
            entity.Property(e => e.Duration).HasMaxLength(50);
            entity.Property(e => e.Instructions).HasMaxLength(500);

            // Foreign key to medicine catalog with Restrict delete behavior (Amendment 2a)
            entity.HasOne<Medicine>()
                  .WithMany()
                  .HasForeignKey(e => e.MedicineId)
                  .OnDelete(DeleteBehavior.Restrict);
        });

        // NumberSequence configuration
        modelBuilder.Entity<NumberSequence>(entity =>
        {
            entity.ToTable("NumberSequences");
            entity.HasKey(e => e.SequenceKey);
            entity.Property(e => e.SequenceKey).HasMaxLength(50);
        });

        // Draft configuration
        modelBuilder.Entity<Draft>(entity =>
        {
            entity.ToTable("Drafts");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.DraftKey).IsRequired();
            entity.HasIndex(e => e.DraftKey).IsUnique().HasDatabaseName("IX_Drafts_DraftKey");
            entity.Property(e => e.PayloadJson).IsRequired();
            entity.Property(e => e.AppVersion).IsRequired().HasMaxLength(50);

            entity.HasOne(e => e.Patient)
                  .WithMany()
                  .HasForeignKey(e => e.PatientId)
                  .OnDelete(DeleteBehavior.SetNull);
        });

        // Patient Search Tokens configuration (B-tree index for prefix queries)
        modelBuilder.Entity<PatientSearchToken>(entity =>
        {
            entity.ToTable("PatientSearchTokens");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Token).IsRequired().HasMaxLength(100).UseCollation("NOCASE");
            entity.Property(e => e.TokenType).IsRequired();

            entity.HasIndex(e => new { e.Token, e.PatientId })
                  .HasDatabaseName("IX_PatientSearchTokens_Token_PatientId");

            entity.HasOne(e => e.Patient)
                  .WithMany(p => p.SearchTokens)
                  .HasForeignKey(e => e.PatientId)
                  .OnDelete(DeleteBehavior.Cascade);
        });

        // Medicine Search Tokens configuration
        modelBuilder.Entity<MedicineSearchToken>(entity =>
        {
            entity.ToTable("MedicineSearchTokens");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Token).IsRequired().HasMaxLength(100).UseCollation("NOCASE");
            entity.Property(e => e.TokenType).IsRequired();

            entity.HasIndex(e => new { e.Token, e.MedicineId })
                  .HasDatabaseName("IX_MedicineSearchTokens_Token_MedicineId");

            entity.HasOne(e => e.Medicine)
                  .WithMany(m => m.SearchTokens)
                  .HasForeignKey(e => e.MedicineId)
                  .OnDelete(DeleteBehavior.Cascade);
        });

        // Prescription Search Tokens configuration (B-tree index for prefix queries)
        modelBuilder.Entity<PrescriptionSearchToken>(entity =>
        {
            entity.ToTable("PrescriptionSearchTokens");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Token).IsRequired().HasMaxLength(100).UseCollation("NOCASE");
            entity.Property(e => e.TokenType).IsRequired();

            entity.HasIndex(e => new { e.Token, e.PrescriptionId })
                  .HasDatabaseName("IX_PrescriptionSearchTokens_Token_PrescriptionId");

            entity.HasIndex(e => e.PrescriptionId)
                  .HasDatabaseName("IX_PrescriptionSearchTokens_PrescriptionId");

            entity.HasOne(e => e.Prescription)
                  .WithMany(p => p.SearchTokens)
                  .HasForeignKey(e => e.PrescriptionId)
                  .OnDelete(DeleteBehavior.Cascade);
        });

        // App Metadata configuration
        modelBuilder.Entity<AppMeta>(entity =>
        {
            entity.ToTable("AppMetas");
            entity.HasKey(e => e.Key);
            entity.Property(e => e.Key).IsRequired().HasMaxLength(100);
            entity.Property(e => e.Value).IsRequired().HasMaxLength(500);
        });

        // Investigation Catalogue configuration
        modelBuilder.Entity<InvestigationCatalogItem>(entity =>
        {
            entity.ToTable("InvestigationCatalogItems");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Name).IsRequired().HasMaxLength(200);
            entity.Property(e => e.NormalizedName).IsRequired().HasMaxLength(200).UseCollation("NOCASE");
            entity.Property(e => e.Category).IsRequired().HasMaxLength(100);
            entity.Property(e => e.Subcategory).HasMaxLength(100);
            entity.Property(e => e.CommonAbbreviation).HasMaxLength(50);
            entity.Property(e => e.SampleTypeOrModality).HasMaxLength(150);
            entity.Property(e => e.DefaultInstructions).HasMaxLength(500);
            entity.Property(e => e.UsageCount).HasDefaultValue(0);

            entity.HasIndex(e => e.Name).HasDatabaseName("IX_InvestigationCatalogItems_Name");
            entity.HasIndex(e => e.NormalizedName).HasDatabaseName("IX_InvestigationCatalogItems_NormalizedName");
            entity.HasIndex(e => e.Category).HasDatabaseName("IX_InvestigationCatalogItems_Category");
            entity.HasIndex(e => e.CommonAbbreviation).HasDatabaseName("IX_InvestigationCatalogItems_CommonAbbreviation");
            entity.HasIndex(e => e.IsActive).HasDatabaseName("IX_InvestigationCatalogItems_IsActive");
            entity.HasIndex(e => e.UsageCount).HasDatabaseName("IX_InvestigationCatalogItems_UsageCount");
        });

        // Investigation Request configuration
        modelBuilder.Entity<InvestigationRequest>(entity =>
        {
            entity.ToTable("InvestigationRequests");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.RequestNumber).IsRequired().HasMaxLength(50);
            entity.HasIndex(e => e.RequestNumber).IsUnique().HasDatabaseName("IX_InvestigationRequests_RequestNumber");

            entity.Property(e => e.ClinicalNotes).HasMaxLength(2000);
            entity.Property(e => e.Instructions).HasMaxLength(1000);
            entity.Property(e => e.Status).IsRequired().HasMaxLength(30).HasDefaultValue("Active");
            entity.Property(e => e.IsSealed);
            entity.Property(e => e.CancellationReason).HasMaxLength(500);

            entity.HasIndex(e => e.PatientId).HasDatabaseName("IX_InvestigationRequests_PatientId");
            entity.HasIndex(e => e.RequestDate).HasDatabaseName("IX_InvestigationRequests_RequestDate");
            entity.HasIndex(e => e.CreatedAtUtc).HasDatabaseName("IX_InvestigationRequests_CreatedAtUtc");

            entity.HasOne(e => e.Patient)
                  .WithMany(p => p.InvestigationRequests)
                  .HasForeignKey(e => e.PatientId)
                  .OnDelete(DeleteBehavior.Restrict);

            entity.HasMany(e => e.Items)
                  .WithOne(i => i.Request)
                  .HasForeignKey(i => i.RequestId)
                  .OnDelete(DeleteBehavior.Cascade);
        });

        // Investigation Request Item configuration
        modelBuilder.Entity<InvestigationRequestItem>(entity =>
        {
            entity.ToTable("InvestigationRequestItems");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.InvestigationName).IsRequired().HasMaxLength(200);
            entity.Property(e => e.Category).IsRequired().HasMaxLength(100);
            entity.Property(e => e.Subcategory).HasMaxLength(100);
            entity.Property(e => e.BodyPartOrSite).HasMaxLength(150);
            entity.Property(e => e.ViewOrProtocol).HasMaxLength(150);
            entity.Property(e => e.SpecificInstructions).HasMaxLength(500);

            entity.HasIndex(e => e.RequestId).HasDatabaseName("IX_InvestigationRequestItems_RequestId");
            entity.HasIndex(e => e.CatalogItemId).HasDatabaseName("IX_InvestigationRequestItems_CatalogItemId");

            entity.HasOne(e => e.CatalogItem)
                  .WithMany()
                  .HasForeignKey(e => e.CatalogItemId)
                  .OnDelete(DeleteBehavior.SetNull);
        });
    }

    public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        var entries = ChangeTracker.Entries<AuditableEntity>();
        var utcNow = DateTime.UtcNow;

        foreach (var entry in entries)
        {
            if (entry.State == EntityState.Added)
            {
                entry.Entity.CreatedAtUtc = utcNow;
            }
            else if (entry.State == EntityState.Modified)
            {
                entry.Entity.UpdatedAtUtc = utcNow;
            }
        }

        foreach (var entry in ChangeTracker.Entries<Patient>())
        {
            if (entry.State == EntityState.Added)
            {
                if (string.IsNullOrEmpty(entry.Entity.NormalizedName) || entry.Entity.SearchTokens.Count == 0)
                {
                    DoctorRx.Application.Common.EntitySearchExtensions.RefreshSearchFields(entry.Entity);
                }
            }
        }

        foreach (var entry in ChangeTracker.Entries<Medicine>())
        {
            if (entry.State == EntityState.Added)
            {
                if (string.IsNullOrEmpty(entry.Entity.NormalizedName) || entry.Entity.SearchTokens.Count == 0)
                {
                    DoctorRx.Application.Common.EntitySearchExtensions.RefreshSearchFields(entry.Entity);
                }
            }
        }

        foreach (var entry in ChangeTracker.Entries<Prescription>())
        {
            if (entry.State == EntityState.Added)
            {
                if (entry.Entity.SearchTokens.Count == 0 && !string.IsNullOrEmpty(entry.Entity.PrescriptionNumber))
                {
                    var tokens = DoctorRx.Application.Common.SearchNormalizer.GeneratePrescriptionTokens(entry.Entity);
                    foreach (var token in tokens)
                    {
                        entry.Entity.SearchTokens.Add(token);
                    }
                }
            }
        }

        return base.SaveChangesAsync(cancellationToken);
    }
}
