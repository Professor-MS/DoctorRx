using System.Windows;

namespace DoctorRx.Presentation.Printing;

public enum PaperKind
{
    A4,
    A5,
    Custom
}

public class PrintPaperSize
{
    public PaperKind Kind { get; }
    public double WidthWpf { get; }
    public double HeightWpf { get; }

    public double WidthPoints => WidthWpf * 0.75; // 96 DPI to 72 DPI (72/96 = 0.75)
    public double HeightPoints => HeightWpf * 0.75;

    public PrintPaperSize(PaperKind kind, double widthWpf, double heightWpf)
    {
        Kind = kind;
        WidthWpf = widthWpf;
        HeightWpf = heightWpf;
    }

    public static PrintPaperSize A4 => new(PaperKind.A4, 210.0 * 96.0 / 25.4, 297.0 * 96.0 / 25.4);
    public static PrintPaperSize A5 => new(PaperKind.A5, 148.0 * 96.0 / 25.4, 210.0 * 96.0 / 25.4);

    public static PrintPaperSize Custom(double widthWpf, double heightWpf) =>
        new(PaperKind.Custom, widthWpf, heightWpf);

    public static PrintPaperSize CustomMillimeters(double widthMm, double heightMm) =>
        new(PaperKind.Custom, widthMm * 96.0 / 25.4, heightMm * 96.0 / 25.4);
}

public record PrintOptions(
    PrintPaperSize PaperSize,
    Thickness? Margins = null,
    int Copies = 1,
    string? PrinterName = null)
{
    public static readonly Thickness DefaultMargins = new(36, 32, 36, 32);
    public Thickness EffectiveMargins => Margins ?? DefaultMargins;
}
