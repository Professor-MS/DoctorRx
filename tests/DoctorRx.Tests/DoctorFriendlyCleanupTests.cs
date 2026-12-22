using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DoctorRx.Application.Common;
using DoctorRx.Application.DTOs;
using DoctorRx.Application.Interfaces;
using DoctorRx.Application.Services;
using DoctorRx.Domain.Enums;
using DoctorRx.Domain.ValueObjects;
using DoctorRx.Presentation.Printing;
using DoctorRx.Presentation.Views;
using Xunit;

namespace DoctorRx.Tests;

public class DoctorFriendlyCleanupTests
{
    private static PrescriptionMedicineDto MakeItem(
        string name = "Pantoprazole",
        string? generic = null,
        string form = "Tablet",
        string strength = "40 mg",
        string dose = "1 tablet",
        string frequency = "Once daily",
        string duration = "14 days",
        string? timing = null,
        MealRelation mealRelation = MealRelation.AsDirected,
        string? customMeal = null,
        string? withWhat = null,
        string route = "",
        string? instructions = null) =>
        new(
            Id: 1,
            MedicineId: 1,
            MedicineName: name,
            GenericName: generic,
            Form: form,
            Strength: strength,
            Dose: dose,
            Frequency: frequency,
            Timing: timing,
            MealRelation: mealRelation,
            CustomMealRelationText: customMeal,
            WithWhat: withWhat,
            Route: route,
            Duration: duration,
            Instructions: instructions,
            SortOrder: 1);

    [Fact]
    public void Formatter_GenericSameAsName_CaseInsensitive_IsOmitted()
    {
        var item = MakeItem(name: "Pantoprazole", generic: "pantoprazole", strength: "40 mg", form: "Tablet");
        Assert.Equal("Pantoprazole 40 mg Tablet", MedicineInstructionFormatter.FormatHeadingWithGeneric(item));
        Assert.Equal(string.Empty, MedicineInstructionFormatter.FormatGenericSuffix(item.MedicineName, item.GenericName));
    }

    [Fact]
    public void Formatter_GenericDifferentFromName_IsShownInBrackets()
    {
        var item = MakeItem(name: "Risek", generic: "Omeprazole", strength: "40 mg", form: "Capsule");
        Assert.Equal("Risek 40 mg Capsule (Omeprazole)", MedicineInstructionFormatter.FormatHeadingWithGeneric(item));
    }

    [Fact]
    public void Formatter_MissingStrength_FormatsCleanlyWithoutDoubleSpaces()
    {
        var item = MakeItem(name: "ORS Sachet", strength: "", form: "Powder");
        Assert.Equal("ORS Sachet Powder", MedicineInstructionFormatter.FormatHeading(item));
    }

    [Fact]
    public void Formatter_CustomUnit_And_NoDuration_And_AsNeeded()
    {
        var customUnit = MakeItem(dose: "2 puffs", frequency: "Twice daily", duration: "");
        Assert.Equal("2 puffs, Twice daily", MedicineInstructionFormatter.FormatInstructionLine(customUnit));

        var asNeeded = MakeItem(dose: "1 tablet", frequency: "Every 6 hours", duration: "as needed");
        Assert.Equal("1 tablet, Every 6 hours, as needed", MedicineInstructionFormatter.FormatInstructionLine(asNeeded));
    }

    [Fact]
    public void Formatter_FoodRouteSpecialInstruction_AllPresent_NoRepeatedFormStrengthDuration()
    {
        var item = MakeItem(
            name: "Amoxicillin",
            form: "Capsule",
            strength: "500 mg",
            dose: "1 capsule",
            frequency: "Three times daily",
            duration: "7 days",
            timing: "Morning",
            mealRelation: MealRelation.AfterMeal,
            withWhat: "water",
            route: "Oral",
            instructions: "Complete full course");

        Assert.Equal(
            "1 capsule, Three times daily, for 7 days, Morning, After meal, with water, Oral, Complete full course",
            MedicineInstructionFormatter.FormatInstructionLine(item));
    }

    [Fact]
    public void Formatter_RecordNumber_UsesSixDigitZeroPaddedFormat()
    {
        Assert.Equal("P-000004", MedicineInstructionFormatter.FormatRecordNumber(4));
        Assert.Equal("P-000123", MedicineInstructionFormatter.FormatRecordNumber(123));
    }

    [Fact]
    public void Formatter_AdviceLanguageSetting_AppliesOnlyToBilingualQuickPhrases()
    {
        var phrases = new[]
        {
            "Drink plenty of water | زیادہ پانی پئیں"
        };
        var input = "Drink plenty of water | زیادہ پانی پئیں\nCustom doctor note";

        Assert.Equal(input, MedicineInstructionFormatter.FormatAdvice(input, phrases, PrintedAdviceLanguage.AsEntered));
        Assert.Equal("زیادہ پانی پئیں" + Environment.NewLine + "Custom doctor note",
            MedicineInstructionFormatter.FormatAdvice(input, phrases, PrintedAdviceLanguage.UrduOnly));
        Assert.Equal("Drink plenty of water" + Environment.NewLine + "Custom doctor note",
            MedicineInstructionFormatter.FormatAdvice(input, phrases, PrintedAdviceLanguage.EnglishOnly));
        Assert.Equal("زیادہ پانی پئیں / Drink plenty of water" + Environment.NewLine + "Custom doctor note",
            MedicineInstructionFormatter.FormatAdvice(input, phrases, PrintedAdviceLanguage.UrduAndEnglish));
    }

    [Fact]
    public void DocumentBuilder_EmptyOptionalSectionsOmitted_AndLongUrduAdviceSplitsAcrossPages()
    {
        StaTestRunner.Run(() =>
        {
            var doc = new DoctorSnapshot("Dr. Ali", "MBBS", "PMDC-1", "GP", "03001112222", "Clinic", "Lahore", null, null, null);
            var pat = new PatientSnapshot("Zainab", Gender.Female, "29 yrs", null, null);

            var emptyRx = new PrescriptionDetailDto(
                1, "RX-1", 4, pat, 1, doc, DateOnly.FromDateTime(DateTime.Today),
                null, null, null, null, null, null, null, null, null,
                PrescriptionStatus.Finalized, DateTime.UtcNow, null, null, null, 0, 1,
                new[] { MakeItem() });

            var emptyDoc = PrescriptionDocumentBuilder.Build(emptyRx, PrintPaperSize.A4);
            Assert.Equal(1, emptyDoc.Pages.Count);

            var longUrdu = string.Join("\n\n", System.Linq.Enumerable.Repeat("کھانے کے بعد دوا لیں اور آرام کریں۔", 35));
            var longRx = emptyRx with { GeneralAdvice = longUrdu };
            var longDoc = PrescriptionDocumentBuilder.Build(longRx, PrintPaperSize.A4);
            Assert.True(longDoc.Pages.Count >= 2, "Long Urdu advice must flow onto page 2+.");
        });
    }

    [Theory]
    [InlineData("", null)]
    [InlineData("0300-123 4567", null)]
    [InlineData("+92 300 1234567", null)]
    [InlineData("12345", "Check this number — expected 7 to 15 digits.")]
    [InlineData("121221322324321234", "Check this number — expected 7 to 15 digits.")]
    [InlineData("030012345", "Check this number — numbers starting with 03 usually have 11 digits.")]
    [InlineData("0300-abc-1234", "Check this number — use digits, +, spaces, or dashes only.")]
    public void PhoneNormalizer_SoftValidation_WarnsWithoutBlocking(string input, string? expectedWarning)
    {
        Assert.Equal(expectedWarning, PhoneNormalizer.GetSoftValidationWarning(input));
    }

    [Fact]
    public void PhoneNormalizer_NormalizeForComparison_StripsSpacesDashesAndPlus()
    {
        Assert.Equal("923001234567", PhoneNormalizer.NormalizeForComparison("+92 300-1234567"));
        Assert.Equal("12122132232432", PhoneNormalizer.NormalizeForComparison("12122132232432"));
    }

    [Fact]
    public void UiChecks_Save1366x768Screenshots_ForCleanedScreens()
    {
        StaTestRunner.Run(() =>
        {
            var uiDir = GetUiChecksDirectory();
            Directory.CreateDirectory(uiDir);

            SaveControlPng(new DashboardView(), 1366, 768, Path.Combine(uiDir, "dashboard-1366x768.png"));
            SaveControlPng(new NewPrescriptionView(), 1366, 768, Path.Combine(uiDir, "new-prescription-1366x768.png"));
            SaveControlPng(new InvestigationsView(), 1366, 768, Path.Combine(uiDir, "investigations-1366x768.png"));
            SaveControlPng(new SettingsView(), 1366, 768, Path.Combine(uiDir, "settings-1366x768.png"));
            SaveControlPng(new PrescriptionDetailView(), 1366, 768, Path.Combine(uiDir, "prescription-detail-1366x768.png"));

            var doc = new DoctorSnapshot("Dr. Ali", "MBBS", "PMDC-1", "GP", "03001112222", "Clinic", "Lahore", null, null, null);
            var pat = new PatientSnapshot("Zainab", Gender.Female, "29 yrs", "03001234567", null);
            var rx = new PrescriptionDetailDto(
                1, "RX-20261222-0001", 4, pat, 1, doc, DateOnly.FromDateTime(DateTime.Today),
                "Fever", null, null, null, null, null, "Rest & fluids", null, null,
                PrescriptionStatus.Finalized, DateTime.UtcNow, null, null, null, 0, 1,
                new[] { MakeItem() });
            var preview = new PrintPreviewWindow(rx);
            SaveControlPng(preview, 1366, 768, Path.Combine(uiDir, "print-preview-1366x768.png"));

            Assert.True(File.Exists(Path.Combine(uiDir, "investigations-1366x768.png")));
            Assert.True(File.Exists(Path.Combine(uiDir, "print-preview-1366x768.png")));
        });
    }

    private static void SaveControlPng(FrameworkElement element, int width, int height, string filePath)
    {
        element.Width = width;
        element.Height = height;
        element.Measure(new Size(width, height));
        element.Arrange(new Rect(0, 0, width, height));
        element.UpdateLayout();

        var rtb = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(element);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(rtb));
        using var fs = new FileStream(filePath, FileMode.Create, FileAccess.Write);
        encoder.Save(fs);
    }

    private static string GetUiChecksDirectory()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "DoctorRx.sln")))
        {
            dir = dir.Parent;
        }
        var root = dir?.FullName ?? AppContext.BaseDirectory;
        return Path.Combine(root, "docs", "ui-checks");
    }
}
