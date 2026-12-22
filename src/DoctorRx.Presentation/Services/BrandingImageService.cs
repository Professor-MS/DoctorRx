using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DoctorRx.Application.Common;
using DoctorRx.Application.Interfaces;
using DoctorRx.Domain.Entities;
using DoctorRx.Domain.Interfaces;
using DoctorRx.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace DoctorRx.Presentation.Services;

public class BrandingImageService : IBrandingImageService
{
    public const int MaxStoredBytes = 500 * 1024; // 500 KB

    private readonly IDbContextFactory<DoctorRxDbContext> _contextFactory;
    private readonly IClock _clock;
    private readonly ILogger<BrandingImageService> _logger;

    public BrandingImageService(
        IDbContextFactory<DoctorRxDbContext> contextFactory,
        IClock clock,
        ILogger<BrandingImageService> logger)
    {
        _contextFactory = contextFactory;
        _clock = clock;
        _logger = logger;
    }

    public static bool IsSupportedImageFormat(byte[] bytes, string fileName)
    {
        if (bytes == null || bytes.Length < 8) return false;

        var ext = Path.GetExtension(fileName)?.ToLowerInvariant();
        if (ext != ".png" && ext != ".jpg" && ext != ".jpeg")
        {
            return false;
        }

        bool isPng = bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47;
        bool isJpg = bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF;
        return isPng || isJpg;
    }

    public static (byte[] Bytes, string ContentType, int Width, int Height) ProcessAndDownscale(
        byte[] rawBytes,
        BrandingImageKind kind)
    {
        int maxWidth = kind == BrandingImageKind.ClinicLogo ? 600 : 500;
        int maxHeight = kind == BrandingImageKind.ClinicLogo ? 300 : 200;

        bool isPngInput = rawBytes[0] == 0x89 && rawBytes[1] == 0x50;

        using var inputStream = new MemoryStream(rawBytes);
        var decoder = BitmapDecoder.Create(inputStream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        BitmapSource frame = decoder.Frames[0];

        double scale = Math.Min(1.0, Math.Min((double)maxWidth / frame.PixelWidth, (double)maxHeight / frame.PixelHeight));
        BitmapSource scaled = scale < 1.0
            ? new TransformedBitmap(frame, new ScaleTransform(scale, scale))
            : frame;

        if (scaled.CanFreeze) scaled.Freeze();

        // Try PNG first if input was PNG (preserves transparency for logos/signatures)
        if (isPngInput)
        {
            var pngBytes = EncodePng(scaled);
            if (pngBytes.Length <= MaxStoredBytes)
            {
                return (pngBytes, "image/png", scaled.PixelWidth, scaled.PixelHeight);
            }
        }

        // Try JPEG with decreasing quality / scale until <= 500 KB
        foreach (int quality in new[] { 85, 70, 55 })
        {
            var jpgBytes = EncodeJpeg(scaled, quality);
            if (jpgBytes.Length <= MaxStoredBytes)
            {
                return (jpgBytes, "image/jpeg", scaled.PixelWidth, scaled.PixelHeight);
            }
        }

        // Final smaller scale fallback
        var smaller = new TransformedBitmap(scaled, new ScaleTransform(0.6, 0.6));
        if (smaller.CanFreeze) smaller.Freeze();
        var finalBytes = EncodeJpeg(smaller, 70);
        return (finalBytes, "image/jpeg", smaller.PixelWidth, smaller.PixelHeight);
    }

    private static byte[] EncodePng(BitmapSource source)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(source));
        using var ms = new MemoryStream();
        encoder.Save(ms);
        return ms.ToArray();
    }

    private static byte[] EncodeJpeg(BitmapSource source, int quality)
    {
        var encoder = new JpegBitmapEncoder { QualityLevel = quality };
        encoder.Frames.Add(BitmapFrame.Create(source));
        using var ms = new MemoryStream();
        encoder.Save(ms);
        return ms.ToArray();
    }

    public async Task<Result<int>> SaveDoctorImageAsync(
        int doctorId,
        BrandingImageKind kind,
        byte[] rawBytes,
        string fileName,
        CancellationToken cancellationToken = default)
    {
        if (doctorId <= 0) return Result<int>.Failure("Invalid doctor profile.");
        if (!IsSupportedImageFormat(rawBytes, fileName))
        {
            return Result<int>.Failure("Only PNG and JPG images are supported.");
        }

        try
        {
            var (processedBytes, contentType, width, height) = ProcessAndDownscale(rawBytes, kind);
            if (processedBytes.Length > MaxStoredBytes)
            {
                return Result<int>.Failure("Image remains larger than 500 KB after compression. Please select a smaller image.");
            }

            await using var ctx = await _contextFactory.CreateDbContextAsync(cancellationToken);
            var doctor = await ctx.Doctors.FirstOrDefaultAsync(d => d.Id == doctorId, cancellationToken);
            if (doctor == null)
            {
                return Result<int>.Failure("Doctor profile not found.");
            }

            int maxVersion = await ctx.DoctorBrandingImages
                .Where(x => x.DoctorId == doctorId && x.ImageKind == kind)
                .Select(x => (int?)x.Version)
                .MaxAsync(cancellationToken) ?? 0;

            var imageRow = new DoctorBrandingImage
            {
                DoctorId = doctorId,
                ImageKind = kind,
                Version = maxVersion + 1,
                ContentType = contentType,
                ImageBytes = processedBytes,
                WidthPx = width,
                HeightPx = height,
                CreatedAtUtc = _clock.UtcNow
            };

            ctx.DoctorBrandingImages.Add(imageRow);
            await ctx.SaveChangesAsync(cancellationToken);

            if (kind == BrandingImageKind.ClinicLogo)
            {
                doctor.LogoImageId = imageRow.Id;
            }
            else
            {
                doctor.SignatureImageId = imageRow.Id;
            }
            doctor.UpdatedAtUtc = _clock.UtcNow;
            await ctx.SaveChangesAsync(cancellationToken);

            _logger.LogInformation("Saved branding image Kind={Kind} Version={Version} ImageId={ImageId} ({SizeKb} KB)",
                kind, imageRow.Version, imageRow.Id, processedBytes.Length / 1024);

            return Result<int>.Success(imageRow.Id);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to process or save branding image Kind={Kind}", kind);
            return Result<int>.Failure("Unable to process the selected image. Please choose a valid PNG or JPG file.");
        }
    }

    public async Task<Result> ClearDoctorImageAsync(int doctorId, BrandingImageKind kind, CancellationToken cancellationToken = default)
    {
        try
        {
            await using var ctx = await _contextFactory.CreateDbContextAsync(cancellationToken);
            var doctor = await ctx.Doctors.FirstOrDefaultAsync(d => d.Id == doctorId, cancellationToken);
            if (doctor == null) return Result.Failure("Doctor profile not found.");

            if (kind == BrandingImageKind.ClinicLogo) doctor.LogoImageId = null;
            else doctor.SignatureImageId = null;

            doctor.UpdatedAtUtc = _clock.UtcNow;
            await ctx.SaveChangesAsync(cancellationToken);
            return Result.Success();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to clear branding image Kind={Kind}", kind);
            return Result.Failure("Unable to remove image.");
        }
    }

    public async Task<byte[]?> GetImageBytesAsync(int imageId, CancellationToken cancellationToken = default)
    {
        if (imageId <= 0) return null;
        await using var ctx = await _contextFactory.CreateDbContextAsync(cancellationToken);
        return await ctx.DoctorBrandingImages
            .AsNoTracking()
            .Where(x => x.Id == imageId)
            .Select(x => x.ImageBytes)
            .FirstOrDefaultAsync(cancellationToken);
    }
}
