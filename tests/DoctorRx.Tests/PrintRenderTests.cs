using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DoctorRx.Application.DTOs;
using DoctorRx.Domain.Enums;
using DoctorRx.Domain.ValueObjects;
using DoctorRx.Presentation.Printing;
using DoctorRx.Presentation.Views;
using Xunit;
using Xunit.Abstractions;

namespace DoctorRx.Tests;

public class PrintRenderTests
{
    private readonly ITestOutputHelper _output;

    public PrintRenderTests(ITestOutputHelper output)
    {
        _output = output;
    }
    private PrescriptionDetailDto CreateStubPrescription(bool includeAdvice = true, bool includeComplaints = true)
    {
        var doctorSnapshot = new DoctorSnapshot(
            name: "Dr. Asim Farooq",
            qualification: "MBBS, MD",
            registrationNumber: "PMDC-98765",
            specialization: "Cardiology",
            phone: "03009876543",
            clinicName: "City Cardiology Center",
            clinicAddress: "123 Health Boulevard, Lahore",
            clinicPhone: "042-35889900",
            headerText: "Leading Cardiac Care",
            footerText: "Emergency line open 24/7",
            titlePrefix: "Dr.",
            registrationLabel: "PMDC No."
        );

        var patientSnapshot = new PatientSnapshot(
            name: "Kamran Akmal",
            gender: Gender.Male,
            ageText: "38 yrs",
            phone: "03214567890",
            knownAllergies: "None"
        );

        var items = new List<PrescriptionMedicineDto>
        {
            new(
                Id: 1,
                MedicineId: 10,
                MedicineName: "Atorvastatin",
                GenericName: "Atorvastatin Calcium",
                Form: "Tablet",
                Strength: "20mg",
                Dose: "1 tab",
                Frequency: "Once daily",
                Timing: "At night",
                MealRelation: MealRelation.AfterMeal,
                CustomMealRelationText: null,
                WithWhat: "Water",
                Route: "Oral",
                Duration: "30 days",
                Instructions: "After dinner",
                SortOrder: 1
            )
        };

        return new PrescriptionDetailDto(
            Id: 101,
            PrescriptionNumber: "RX-20261009-0010",
            PatientId: 5,
            PatientSnapshot: patientSnapshot,
            DoctorId: 2,
            DoctorSnapshot: doctorSnapshot,
            PrescriptionDate: DateOnly.FromDateTime(DateTime.Today),
            ChiefComplaints: includeComplaints ? "Chest discomfort upon exertion" : null,
            BloodPressure: "130/85",
            PulseRate: "76",
            Temperature: "98.6 F",
            WeightKg: "75",
            ClinicalNotes: "ECG normal sinus rhythm",
            GeneralAdvice: includeAdvice ? "Low sodium diet, brisk walk 30 mins daily" : null,
            FollowUpDate: DateOnly.FromDateTime(DateTime.Today.AddDays(14)),
            FollowUpText: includeAdvice ? "Follow up after 2 weeks with lipid profile" : null,
            Status: PrescriptionStatus.Finalized,
            FinalizedAtUtc: DateTime.UtcNow.AddHours(-1),
            CancelledAtUtc: null,
            CancellationReason: null,
            ParentPrescriptionId: null,
            AmendmentNumber: 0,
            Version: 1,
            Items: items
        );
    }

    [Fact]
    public void PrescriptionPaperView_Render_OmittedEmptySections_AndNoShadowPixels()
    {
        StaTestRunner.Run(() =>
        {
            var rx = CreateStubPrescription(includeAdvice: false, includeComplaints: false);

            var paperView = new PrescriptionPaperView();
            paperView.Populate(rx);

            // Assert empty sections are Collapsed
            Assert.Equal(Visibility.Collapsed, paperView.ObservationsBorderElement.Visibility);
            Assert.Equal(Visibility.Collapsed, paperView.AdviceBorderElement.Visibility);

            // Render isolated paper view to bitmap
            double width = PrintPreviewWindow.A4Width;
            double height = PrintPreviewWindow.A4Height;

            paperView.Width = width;
            paperView.Height = height;
            paperView.Measure(new Size(width, height));
            paperView.Arrange(new Rect(0, 0, width, height));
            paperView.UpdateLayout();

            int pixelWidth = (int)Math.Round(width);
            int pixelHeight = (int)Math.Round(height);

            var rtb = new RenderTargetBitmap(pixelWidth, pixelHeight, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(paperView);

            // Inspect the outermost border pixels: they must be pure white (no drop shadow on isolated view)
            var pixels = new uint[pixelWidth * pixelHeight];
            rtb.CopyPixels(pixels, pixelWidth * 4, 0);

            // Top-left pixel (0,0) and Top-right pixel (pixelWidth - 1, 0)
            uint topLeft = pixels[0];
            uint topRight = pixels[pixelWidth - 1];

            // 0xFFFFFFFF is solid white in Pbgra32
            Assert.Equal(0xFFFFFFFF, topLeft);
            Assert.Equal(0xFFFFFFFF, topRight);

            // Verify footer omits "Document Validated" and "UTC"
            Assert.DoesNotContain("Document Validated", paperView.FooterMetadataTextElement.Text);
            Assert.DoesNotContain("UTC", paperView.FooterMetadataTextElement.Text);
        });
    }

    [Fact]
    public void PrintPreviewWindow_PaperDimensions_AndAutoFitA4A5()
    {
        StaTestRunner.Run(() =>
        {
            var rx = CreateStubPrescription();
            var window = new PrintPreviewWindow(rx);

            // Initial selection is A4
            Assert.False(window.IsA5Selected);
            Assert.Equal(PrintPreviewWindow.A4Width, window.PaperContainerElement.Width);
            Assert.Equal(PrintPreviewWindow.A4Height, window.PaperContainerElement.Height);

            // Switch to A5
            window.PaperSizeSelectorElement.SelectedIndex = 1;
            Assert.True(window.IsA5Selected);
            Assert.Equal(PrintPreviewWindow.A5Width, window.PaperContainerElement.Width);
            Assert.Equal(PrintPreviewWindow.A5Height, window.PaperContainerElement.Height);

            // Zoom controls
            window.TriggerFitWidth();
            Assert.True(window.CurrentZoom > 0);

            window.TriggerZoomToFit();
            Assert.True(window.CurrentZoom > 0);

            window.Close();
        });
    }

    private static string GetDocsPrintChecksDir()
    {
        if (Environment.GetEnvironmentVariable("DOCTORRX_WRITE_SAMPLES") == "1")
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, "DoctorRx.sln")))
            {
                dir = dir.Parent;
            }
            var target = Path.Combine(dir?.FullName ?? Directory.GetCurrentDirectory(), "docs", "print-checks");
            Directory.CreateDirectory(target);
            return target;
        }

        var tempTarget = Path.Combine(Path.GetTempPath(), "DoctorRx_PrintChecks_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempTarget);
        return tempTarget;
    }

    private static PrescriptionDetailDto CreatePaginatedPrescription(int medicineCount, bool urduMixed = true, bool includeOptional = true, string? longAdvice = null)
    {
        var doctorSnapshot = new DoctorSnapshot(
            name: "Dr. Asim Farooq",
            qualification: "MBBS, MD",
            registrationNumber: "PMDC-98765",
            specialization: "Internal Medicine",
            phone: "03009876543",
            clinicName: "City Medical Center",
            clinicAddress: "123 Health Boulevard, Lahore",
            clinicPhone: "042-35889900",
            headerText: null,
            footerText: null,
            titlePrefix: "Dr.",
            registrationLabel: "PMDC No."
        );

        var patientSnapshot = new PatientSnapshot(
            name: urduMixed ? "احمد خان (Ahmed Khan)" : "Kamran Akmal",
            gender: Gender.Male,
            ageText: "42 yrs",
            phone: "03214567890",
            knownAllergies: "None"
        );

        var items = new List<PrescriptionMedicineDto>();
        for (int i = 1; i <= medicineCount; i++)
        {
            items.Add(new PrescriptionMedicineDto(
                Id: i,
                MedicineId: i,
                MedicineName: $"Medicine Sample {i}",
                GenericName: $"Generic Compound {i}",
                Form: "Tablet",
                Strength: "500mg",
                Dose: "1 tab",
                Frequency: "Twice daily",
                Timing: "Morning/Evening",
                MealRelation: MealRelation.AfterMeal,
                CustomMealRelationText: null,
                WithWhat: "Water",
                Route: "Oral",
                Duration: "7 days",
                Instructions: urduMixed
                    ? $"صبح و شام کھانے کے بعد 1 گولی پانی کے ساتھ لیں (Line {i})"
                    : $"Take 1 tablet after meals with water (Line {i})",
                SortOrder: i
            ));
        }

        return new PrescriptionDetailDto(
            Id: 201,
            PrescriptionNumber: "RX-20261222-0001",
            PatientId: 7,
            PatientSnapshot: patientSnapshot,
            DoctorId: 1,
            DoctorSnapshot: doctorSnapshot,
            PrescriptionDate: new DateOnly(2026, 12, 22),
            ChiefComplaints: includeOptional ? "Fever, body aches for 3 days" : null,
            BloodPressure: includeOptional ? "125/80" : null,
            PulseRate: includeOptional ? "78" : null,
            Temperature: includeOptional ? "99.4" : null,
            WeightKg: includeOptional ? "72" : null,
            ClinicalNotes: includeOptional ? "Mild dehydration noted" : null,
            GeneralAdvice: includeOptional
                ? (longAdvice ?? (urduMixed
                    ? "پانی زیادہ پئیں اور مکمل آرام کریں۔ Drink plenty of fluids and rest."
                    : "Drink plenty of fluids and rest."))
                : null,
            FollowUpDate: includeOptional ? new DateOnly(2026, 12, 29) : null,
            FollowUpText: includeOptional ? "After 7 days" : null,
            Status: PrescriptionStatus.Finalized,
            FinalizedAtUtc: DateTime.UtcNow,
            CancelledAtUtc: null,
            CancellationReason: null,
            ParentPrescriptionId: null,
            AmendmentNumber: 0,
            Version: 1,
            Items: items
        );
    }

    private static IEnumerable<TextBlock> FindAllTextBlocks(DependencyObject root)
    {
        if (root is TextBlock tb)
        {
            yield return tb;
        }

        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            foreach (var child in FindAllTextBlocks(VisualTreeHelper.GetChild(root, i)))
            {
                yield return child;
            }
        }
    }

    [Fact]
    public void FixedDocument_Pagination_1_2_And_5_Pages_A4_A5_Custom_And_SignatureNeverSplits()
    {
        StaTestRunner.Run(() =>
        {
            // 1-page A4
            var doc1 = PrescriptionDocumentBuilder.Build(CreatePaginatedPrescription(3), PrintPaperSize.A4);
            Assert.Equal(1, doc1.Pages.Count);
            var text1 = string.Join(" | ", FindAllTextBlocks((FixedPage)doc1.Pages[0].Child).Select(t => t.Text));
            Assert.Contains("Page 1 of 1", text1);
            Assert.Contains("Doctor Signature / Stamp", text1);

            // 2-page A4 (long medicine list)
            var doc2 = PrescriptionDocumentBuilder.Build(CreatePaginatedPrescription(16), PrintPaperSize.A4);
            Assert.Equal(2, doc2.Pages.Count);
            for (int i = 0; i < 2; i++)
            {
                var pageText = string.Join(" | ", FindAllTextBlocks((FixedPage)doc2.Pages[i].Child).Select(t => t.Text));
                Assert.Contains($"Page {i + 1} of 2", pageText);
            }
            // Signature must be on page 2 alongside content (never orphaned alone if content fits, or last block moved with it)
            var lastPageTexts = FindAllTextBlocks((FixedPage)doc2.Pages[1].Child).Select(t => t.Text).ToList();
            Assert.Contains("Doctor Signature / Stamp", lastPageTexts);
            Assert.Contains(lastPageTexts, t => t.Contains("Medicine Sample 16") || t.Contains("General Advice") || t.Contains("Follow-up"));

            // 5-page A4 (long medicine list + long multi-paragraph advice)
            var longAdvice = string.Join("\n", Enumerable.Range(1, 20).Select(n =>
                $"Advice Paragraph {n}: ہدایت نمبر {n} - روزانہ کم از کم 8 گلاس پانی پئیں اور تلی ہوئی اشیاء سے پرہیز کریں۔ Follow all medication timings carefully."));
            var doc5 = PrescriptionDocumentBuilder.Build(CreatePaginatedPrescription(50, longAdvice: longAdvice), PrintPaperSize.A4);
            Assert.True(doc5.Pages.Count >= 5, $"Expected at least 5 pages, got {doc5.Pages.Count}");
            for (int i = 0; i < doc5.Pages.Count; i++)
            {
                var pageText = string.Join(" | ", FindAllTextBlocks((FixedPage)doc5.Pages[i].Child).Select(t => t.Text));
                Assert.Contains($"Page {i + 1} of {doc5.Pages.Count}", pageText);
            }

            // A5 & Custom paper sizes
            var docA5 = PrescriptionDocumentBuilder.Build(CreatePaginatedPrescription(10), PrintPaperSize.A5);
            Assert.True(docA5.Pages.Count >= 2);
            Assert.Equal(PrintPaperSize.A5.WidthWpf, ((FixedPage)docA5.Pages[0].Child).Width, 1);

            var customSize = PrintPaperSize.CustomMillimeters(140, 220);
            var docCustom = PrescriptionDocumentBuilder.Build(CreatePaginatedPrescription(6), customSize);
            Assert.True(docCustom.Pages.Count >= 1);
            Assert.Equal(customSize.WidthWpf, ((FixedPage)docCustom.Pages[0].Child).Width, 1);
        });
    }

    [Fact]
    public void FixedDocument_EmptyOptionalSectionsOmitted_AndUrduMixedRtlLineHeightApplied()
    {
        StaTestRunner.Run(() =>
        {
            var rxEmpty = CreatePaginatedPrescription(2, urduMixed: false, includeOptional: false);
            var docEmpty = PrescriptionDocumentBuilder.Build(rxEmpty, PrintPaperSize.A4);
            var textsEmpty = string.Join(" | ", FindAllTextBlocks((FixedPage)docEmpty.Pages[0].Child).Select(t => t.Text));
            Assert.DoesNotContain("Observations & Vitals:", textsEmpty);
            Assert.DoesNotContain("General Advice", textsEmpty);
            Assert.DoesNotContain("Follow-up:", textsEmpty);

            var rxUrdu = CreatePaginatedPrescription(2, urduMixed: true, includeOptional: true);
            var docUrdu = PrescriptionDocumentBuilder.Build(rxUrdu, PrintPaperSize.A4);
            var allBlocks = FindAllTextBlocks((FixedPage)docUrdu.Pages[0].Child).ToList();
            var urduName = allBlocks.FirstOrDefault(tb => tb.Text.Contains("احمد خان"));
            Assert.NotNull(urduName);
            Assert.Equal(FlowDirection.RightToLeft, urduName!.FlowDirection);
            Assert.Equal(TextAlignment.Right, urduName.TextAlignment);

            var urduInst = allBlocks.FirstOrDefault(tb => tb.Text.Contains("صبح و شام"));
            Assert.NotNull(urduInst);
            Assert.True(urduInst!.LineHeight >= 28.0, $"Expected LineHeight >= 28 for Noto Nastaliq Urdu, got {urduInst.LineHeight}");
            Assert.Equal(LineStackingStrategy.BlockLineHeight, urduInst.LineStackingStrategy);
        });
    }

    [Fact]
    public void InvestigationDocumentBuilder_PaginatesAndOmitsEmptyNotes()
    {
        StaTestRunner.Run(() =>
        {
            var items = Enumerable.Range(1, 22).Select(i => new InvestigationRequestItemDto(
                Id: i,
                RequestId: 1,
                CatalogItemId: i,
                InvestigationName: $"Diagnostic Test {i}",
                Category: "Laboratory",
                Subcategory: "Hematology",
                BodyPartOrSite: null,
                ViewOrProtocol: null,
                SpecificInstructions: i % 2 == 0 ? "صبح خالی پیٹ ٹیسٹ کروائیں" : null,
                DisplayOrder: i)).ToList();

            var req = new InvestigationRequestDetailDto(
                Id: 1,
                RequestNumber: "INV-20261222-0001",
                PatientId: 7,
                PatientName: "احمد خان (Ahmed Khan)",
                PatientRecordNumber: "MR-00007",
                PatientAge: "42 yrs",
                PatientGender: Gender.Male,
                PatientPhone: "03001234567",
                PatientAddress: null,
                PatientKnownAllergies: null,
                RequestDate: new DateOnly(2026, 12, 22),
                CreatedAtUtc: DateTime.UtcNow,
                Status: "Active",
                ClinicalNotes: null,
                Instructions: "ٹیسٹ رپورٹس اگلے وزٹ پر ساتھ لائیں۔ Bring reports on next visit.",
                DoctorName: "Dr. Asim Farooq",
                DoctorQualification: "MBBS, MD",
                DoctorRegistration: "PMDC-98765",
                DoctorSpecialization: "Internal Medicine",
                ClinicName: "City Medical Center",
                ClinicAddress: "Lahore",
                ClinicPhone: "042-35889900",
                Items: items);

            var doc = InvestigationDocumentBuilder.Build(req, PrintPaperSize.A4);
            Assert.True(doc.Pages.Count >= 2);
            var page1Texts = string.Join(" | ", FindAllTextBlocks((FixedPage)doc.Pages[0].Child).Select(t => t.Text));
            Assert.DoesNotContain("Clinical Notes / Indication:", page1Texts);
            Assert.Contains($"Page 1 of {doc.Pages.Count}", page1Texts);
        });
    }

    private sealed class FakeOfflinePrintManager : IPrintManager
    {
        public IReadOnlyList<string> GetAvailablePrinters() => new[] { "Offline Clinic Printer" };
        public string? GetDefaultPrinterName() => "Offline Clinic Printer";
        public PrintResult PrintDocument(FixedDocument document, string documentDescription, PrintPaperSize paperSize)
            => PrintResult.PrinterUnavailable("PRN-ERR-TEST0001");
        public PrintResult PrintDocument(FixedDocument document, string documentDescription, PrintOptions options)
            => PrintResult.PrinterUnavailable("PRN-ERR-TEST0001");
    }

    [Fact]
    public void FakePrinterUnavailable_ReturnsFriendlyMessageWithReferenceId_AndNeverExposesException()
    {
        StaTestRunner.Run(() =>
        {
            var fakePrinter = new FakeOfflinePrintManager();
            var doc = PrescriptionDocumentBuilder.Build(CreatePaginatedPrescription(1), PrintPaperSize.A4);
            var result = fakePrinter.PrintDocument(doc, "Prescription - RX-20261222-0001", new PrintOptions(PrintPaperSize.A4, Copies: 2, PrinterName: "Offline Clinic Printer"));

            Assert.Equal(PrintResultStatus.Failed, result.Status);
            Assert.Equal("Printer unavailable. Please check the printer connection and try again.", result.UserFriendlyMessage);
            Assert.False(string.IsNullOrWhiteSpace(result.ErrorReferenceId));
        });
    }

    private static async Task<byte[]> ExportAndReadPdfAsync(FixedDocument doc, string preferredPath, string title, IProgress<int>? progress = null)
    {
        try
        {
            await ImagePdfWriter.ExportFixedDocumentToPdfAsync(doc, preferredPath, title, progress);
            return await File.ReadAllBytesAsync(preferredPath);
        }
        catch (IOException)
        {
            // Sample PDF may be open in Edge/Chrome/Adobe Reader; test via temp path
            string tempPath = Path.Combine(Path.GetTempPath(), Path.GetFileName(preferredPath));
            try
            {
                await ImagePdfWriter.ExportFixedDocumentToPdfAsync(doc, tempPath, title, progress);
                return await File.ReadAllBytesAsync(tempPath);
            }
            finally
            {
                if (File.Exists(tempPath)) File.Delete(tempPath);
            }
        }
    }

    [Fact]
    public async Task ImagePdfWriter_GeneratesValidPdfStructure_AndSavesSamplePdfs()
    {
        var docsDir = GetDocsPrintChecksDir();
        byte[]? a4Bytes = null;
        byte[]? a5Bytes = null;
        byte[]? multiBytes = null;

        await StaTestRunner.RunAsync(async () =>
        {
            // 1. A4 1-page mixed Urdu + English sample
            var rxA4 = CreatePaginatedPrescription(3, urduMixed: true);
            var docA4 = PrescriptionDocumentBuilder.Build(rxA4, PrintPaperSize.A4);
            var a4Path = Path.Combine(docsDir, "sample-rx-a4-1page-urdu-english.pdf");
            var progressValues = new List<int>();
            a4Bytes = await ExportAndReadPdfAsync(
                docA4,
                a4Path,
                $"DoctorRx prescription {rxA4.PrescriptionNumber}",
                new Progress<int>(p => progressValues.Add(p)));
            AssertPdfValid(a4Bytes, expectedPages: 1, expectedWidthPx: 2480, expectedHeightPx: 3508, forbiddenPatientName: "Ahmed Khan", expectedTitle: rxA4.PrescriptionNumber);

            // 2. A5 2-page mixed Urdu + English sample
            var rxA5 = CreatePaginatedPrescription(10, urduMixed: true);
            var docA5 = PrescriptionDocumentBuilder.Build(rxA5, PrintPaperSize.A5);
            Assert.True(docA5.Pages.Count >= 2);
            var a5Path = Path.Combine(docsDir, "sample-rx-a5-2page-urdu-english.pdf");
            a5Bytes = await ExportAndReadPdfAsync(
                docA5,
                a5Path,
                $"DoctorRx prescription {rxA5.PrescriptionNumber}");
            AssertPdfValid(a5Bytes, expectedPages: docA5.Pages.Count, expectedWidthPx: 1748, expectedHeightPx: 2480, forbiddenPatientName: "Ahmed Khan", expectedTitle: rxA5.PrescriptionNumber);

            // 3. A4 5-page long sample
            var longAdvice = string.Join("\n", Enumerable.Range(1, 20).Select(n =>
                $"Advice Paragraph {n}: ہدایت نمبر {n} - روزانہ کم از کم 8 گلاس پانی پئیں اور تلی ہوئی اشیاء سے پرہیز کریں۔ Follow all medication timings carefully."));
            var rx5 = CreatePaginatedPrescription(50, urduMixed: true, longAdvice: longAdvice);
            var doc5 = PrescriptionDocumentBuilder.Build(rx5, PrintPaperSize.A4);
            Assert.True(doc5.Pages.Count >= 5, $"Expected >= 5 pages, got {doc5.Pages.Count}");
            var multiPath = Path.Combine(docsDir, "sample-rx-a4-5page-long.pdf");
            multiBytes = await ExportAndReadPdfAsync(
                doc5,
                multiPath,
                $"DoctorRx prescription {rx5.PrescriptionNumber}");
            AssertPdfValid(multiBytes, expectedPages: doc5.Pages.Count, expectedWidthPx: 2480, expectedHeightPx: 3508, forbiddenPatientName: "Ahmed Khan", expectedTitle: rx5.PrescriptionNumber);

            _output.WriteLine($"[PDF Sizes] A4 1-page: {a4Bytes.Length / 1024.0:F1} KB | A5 {docA5.Pages.Count}-page: {a5Bytes.Length / 1024.0:F1} KB ({a5Bytes.Length / (double)docA5.Pages.Count / 1024.0:F1} KB/page) | A4 5-page: {multiBytes.Length / 1024.0:F1} KB ({multiBytes.Length / 5.0 / 1024.0:F1} KB/page)");

            // Verify exact ISO MediaBox values in points (A4: 595.28 x 841.89, A5: 419.53 x 595.28)
            Assert.Contains("/MediaBox [ 0 0 595.28 841.89 ]", Encoding.ASCII.GetString(a4Bytes));
            Assert.Contains("/MediaBox [ 0 0 419.53 595.28 ]", Encoding.ASCII.GetString(a5Bytes));
        });
    }

    [Fact]
    public async Task ImagePdfWriter_30PageA4Document_CompressesPerPageWithoutRetainingRawBuffers()
    {
        var tempPdf = Path.Combine(Path.GetTempPath(), $"DoctorRx_30PageMem_{Guid.NewGuid():N}.pdf");
        try
        {
            await StaTestRunner.RunAsync(async () =>
            {
                // Build a 30+ page A4 prescription
                var rx30 = CreatePaginatedPrescription(560, urduMixed: false);
                var doc30 = PrescriptionDocumentBuilder.Build(rx30, PrintPaperSize.A4);
                Assert.True(doc30.Pages.Count >= 30, $"Expected >= 30 pages, got {doc30.Pages.Count}");

                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();

                var proc = System.Diagnostics.Process.GetCurrentProcess();
                proc.Refresh();
                long baselineWorkingSetBytes = proc.WorkingSet64;
                long peakWorkingSetBytes = baselineWorkingSetBytes;

                await ImagePdfWriter.ExportFixedDocumentToPdfAsync(
                    doc30,
                    tempPdf,
                    $"DoctorRx prescription {rx30.PrescriptionNumber}",
                    new Progress<int>(_ =>
                    {
                        proc.Refresh();
                        if (proc.WorkingSet64 > peakWorkingSetBytes)
                        {
                            peakWorkingSetBytes = proc.WorkingSet64;
                        }
                    }));

                proc.Refresh();
                peakWorkingSetBytes = Math.Max(peakWorkingSetBytes, proc.WorkingSet64);
                long deltaWorkingSetBytes = peakWorkingSetBytes - baselineWorkingSetBytes;
                long fileBytes = new FileInfo(tempPdf).Length;
                _output.WriteLine($"[30-Page A4 Memory] Pages: {doc30.Pages.Count} | PDF size: {fileBytes / (1024.0 * 1024.0):F2} MB | Peak WorkingSet: {peakWorkingSetBytes / (1024.0 * 1024.0):F1} MB | Delta WorkingSet: {deltaWorkingSetBytes / (1024.0 * 1024.0):F1} MB");

                // 30 uncompressed A4 300-DPI RGB+PBGRA frames would add >1.8 GB; per-page compression keeps delta well below 350 MB
                Assert.True(deltaWorkingSetBytes < 350L * 1024 * 1024, $"Peak working set delta {deltaWorkingSetBytes / (1024.0 * 1024.0):F1} MB exceeded 350 MB");
            });
        }
        finally
        {
            if (File.Exists(tempPdf)) File.Delete(tempPdf);
        }
    }

    private static void AssertPdfValid(byte[] pdfBytes, int expectedPages, int expectedWidthPx, int expectedHeightPx, string forbiddenPatientName, string expectedTitle)
    {
        string text = Encoding.ASCII.GetString(pdfBytes);

        // Header & Trailer
        Assert.StartsWith("%PDF-1.4", text);
        Assert.Contains("xref", text);
        Assert.Contains("trailer", text);
        Assert.Contains("startxref", text);
        Assert.EndsWith("%%EOF\r\n", text);

        // Page count & Image dimensions
        Assert.Contains($"/Count {expectedPages}", text);
        Assert.Contains($"/Width {expectedWidthPx}", text);
        Assert.Contains($"/Height {expectedHeightPx}", text);
        Assert.Contains("/Filter /FlateDecode", text);

        // Metadata privacy: no patient name, only generic title + prescription number
        Assert.DoesNotContain(forbiddenPatientName, text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains($"/Title (DoctorRx prescription {expectedTitle})", text);

        // Validate xref offsets point to exact "N 0 obj"
        var startxrefMatch = Regex.Match(text, @"startxref\r\n(\d+)\r\n%%EOF");
        Assert.True(startxrefMatch.Success, "Missing startxref offset");
        long xrefOffset = long.Parse(startxrefMatch.Groups[1].Value, CultureInfo.InvariantCulture);
        Assert.Equal("xref", Encoding.ASCII.GetString(pdfBytes, (int)xrefOffset, 4));

        var xrefSection = text.Substring((int)xrefOffset);
        var entryMatches = Regex.Matches(xrefSection, @"(\d{10}) 00000 n ");
        int expectedObjCount = 3 + (expectedPages * 3); // Catalog(1) + Pages(2) + N*3 + Info(last)
        Assert.Equal(expectedObjCount, entryMatches.Count);

        for (int i = 0; i < entryMatches.Count; i++)
        {
            int objId = i + 1;
            long offset = long.Parse(entryMatches[i].Groups[1].Value, CultureInfo.InvariantCulture);
            string expectedPrefix = $"{objId} 0 obj";
            string actualAtOffset = Encoding.ASCII.GetString(pdfBytes, (int)offset, expectedPrefix.Length);
            Assert.Equal(expectedPrefix, actualAtOffset);
        }
    }
}
