using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using DoctorRx.Application.DTOs;
using DoctorRx.Application.Interfaces;
using DoctorRx.Domain.Enums;

namespace DoctorRx.Application.Services;

/// <summary>
/// Presentation-agnostic formatter converting prescription medicine rows into plain, human-readable instructions.
/// Adheres strictly to the clinical safety principle:
/// - Plain language only (no shorthand like OD, BD, TDS, SOS, 1-0-1).
/// - Skip empty fields without leaving stray separators or punctuation.
/// - Preserves doctor's text and Unicode/Urdu text exactly as typed.
/// </summary>
public static class MedicineInstructionFormatter
{
    /// <summary>
    /// Formats patient record numbers consistently app-wide (e.g. P-000004).
    /// </summary>
    public static string FormatRecordNumber(int patientId) => $"P-{patientId:D6}";

    /// <summary>
    /// Formats the formulation header line: e.g. "Pantoprazole 40 mg Tablet"
    /// </summary>
    public static string FormatHeading(PrescriptionMedicineDto item)
        => FormatHeading(item.MedicineName, item.Strength, item.Form);

    /// <summary>
    /// Formats the formulation header line: e.g. "Amoxicillin 500 mg Capsule"
    /// </summary>
    public static string FormatHeader(PrescriptionMedicineRowState row)
        => FormatHeading(row.MedicineName, row.Strength, row.Form);

    public static string FormatHeading(string? medicineName, string? strength, string? form)
    {
        var parts = new List<string>();

        if (!string.IsNullOrWhiteSpace(medicineName))
            parts.Add(medicineName.Trim());

        if (!string.IsNullOrWhiteSpace(strength))
            parts.Add(strength.Trim());

        if (!string.IsNullOrWhiteSpace(form))
            parts.Add(form.Trim());

        return string.Join(" ", parts);
    }

    /// <summary>
    /// Returns "(Generic)" only when the doctor entered a generic name that differs from the displayed medicine name (case-insensitive).
    /// </summary>
    public static string FormatGenericSuffix(string? medicineName, string? genericName)
    {
        if (string.IsNullOrWhiteSpace(genericName))
            return string.Empty;

        var trimmedGeneric = genericName.Trim();
        var trimmedName = medicineName?.Trim() ?? string.Empty;

        if (string.Equals(trimmedGeneric, trimmedName, StringComparison.OrdinalIgnoreCase))
            return string.Empty;

        return $"({trimmedGeneric})";
    }

    public static string FormatHeadingWithGeneric(PrescriptionMedicineDto item)
    {
        var heading = FormatHeading(item);
        var suffix = FormatGenericSuffix(item.MedicineName, item.GenericName);
        if (string.IsNullOrEmpty(suffix)) return heading;
        if (string.IsNullOrEmpty(heading)) return suffix;
        return $"{heading} {suffix}";
    }

    /// <summary>
    /// Single unified instruction line: "&lt;dose&gt;, &lt;frequency&gt;, for &lt;duration&gt;" plus timing/food/route/special instructions only when entered.
    /// Never repeats form, strength, or duration anywhere else.
    /// </summary>
    public static string FormatInstructionLine(PrescriptionMedicineDto item)
    {
        return FormatInstructionLine(
            item.Dose,
            item.Frequency,
            item.Duration,
            item.Timing,
            item.MealRelation,
            item.CustomMealRelationText,
            item.WithWhat,
            item.Route,
            item.Instructions);
    }

    public static string FormatInstructionLine(
        string? dose,
        string? frequency,
        string? duration,
        string? timing = null,
        MealRelation mealRelation = MealRelation.AsDirected,
        string? customMealRelationText = null,
        string? withWhat = null,
        string? route = null,
        string? instructions = null)
    {
        var parts = new List<string>();

        if (!string.IsNullOrWhiteSpace(dose))
            parts.Add(dose.Trim());

        if (!string.IsNullOrWhiteSpace(frequency))
            parts.Add(frequency.Trim());

        if (!string.IsNullOrWhiteSpace(duration))
        {
            var dur = duration.Trim();
            if (dur.StartsWith("for ", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(dur, "as needed", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(dur, "PRN", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(dur, "when required", StringComparison.OrdinalIgnoreCase))
            {
                parts.Add(dur);
            }
            else
            {
                parts.Add($"for {dur}");
            }
        }

        if (!string.IsNullOrWhiteSpace(timing))
            parts.Add(timing.Trim());

        var mealText = GetMealRelationText(mealRelation, customMealRelationText);
        if (!string.IsNullOrWhiteSpace(mealText))
            parts.Add(mealText);

        if (!string.IsNullOrWhiteSpace(withWhat))
        {
            var trimmedWith = withWhat.Trim();
            parts.Add(trimmedWith.StartsWith("with ", StringComparison.OrdinalIgnoreCase)
                ? trimmedWith
                : $"with {trimmedWith}");
        }

        if (!string.IsNullOrWhiteSpace(route))
            parts.Add(route.Trim());

        if (!string.IsNullOrWhiteSpace(instructions))
            parts.Add(instructions.Trim());

        return string.Join(", ", parts);
    }

    /// <summary>
    /// Formats advice according to the doctor's printed advice language preference,
    /// applying language filtering only to saved quick phrases that contain both English and Urdu parts.
    /// </summary>
    public static string? FormatAdvice(
        string? generalAdvice,
        IReadOnlyList<string>? savedQuickPhrases,
        PrintedAdviceLanguage language)
    {
        if (string.IsNullOrWhiteSpace(generalAdvice) ||
            language == PrintedAdviceLanguage.AsEntered ||
            savedQuickPhrases == null ||
            savedQuickPhrases.Count == 0)
        {
            return generalAdvice;
        }

        var quickSet = new HashSet<string>(
            savedQuickPhrases.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p.Trim()),
            StringComparer.OrdinalIgnoreCase);

        var lines = generalAdvice.Replace("\r\n", "\n").Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            var trimmed = lines[i].Trim();
            if (!quickSet.Contains(trimmed))
                continue;

            var split = TrySplitBilingualPhrase(trimmed);
            if (split == null)
                continue;

            var (english, urdu) = split.Value;
            lines[i] = language switch
            {
                PrintedAdviceLanguage.UrduOnly => urdu,
                PrintedAdviceLanguage.EnglishOnly => english,
                PrintedAdviceLanguage.UrduAndEnglish => $"{urdu} / {english}",
                _ => lines[i]
            };
        }

        return string.Join(Environment.NewLine, lines);
    }

    private static (string English, string Urdu)? TrySplitBilingualPhrase(string phrase)
    {
        var separators = new[] { " | ", " / ", " — ", " - " };
        foreach (var sep in separators)
        {
            var idx = phrase.IndexOf(sep, StringComparison.Ordinal);
            if (idx <= 0) continue;

            var left = phrase[..idx].Trim();
            var right = phrase[(idx + sep.Length)..].Trim();
            bool leftUrdu = ContainsUrduOrArabic(left);
            bool rightUrdu = ContainsUrduOrArabic(right);

            if (leftUrdu && !rightUrdu && !string.IsNullOrWhiteSpace(right))
                return (right, left);
            if (rightUrdu && !leftUrdu && !string.IsNullOrWhiteSpace(left))
                return (left, right);
        }

        return null;
    }

    private static bool ContainsUrduOrArabic(string text)
    {
        foreach (char c in text)
        {
            if ((c >= '\u0600' && c <= '\u06FF') ||
                (c >= '\u0750' && c <= '\u077F') ||
                (c >= '\uFB50' && c <= '\uFDFF') ||
                (c >= '\uFE70' && c <= '\uFEFF'))
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// Formats the dosage, frequency, and duration line: e.g. "1 capsule × Three times daily × 7 days"
    /// </summary>
    public static string FormatDosageSchedule(PrescriptionMedicineRowState row)
    {
        var scheduleParts = new List<string>();

        if (!string.IsNullOrWhiteSpace(row.Dose))
        {
            scheduleParts.Add(row.Dose.Trim());
        }

        if (!string.IsNullOrWhiteSpace(row.Frequency))
        {
            scheduleParts.Add(row.Frequency.Trim());
        }

        if (!string.IsNullOrWhiteSpace(row.Duration))
        {
            scheduleParts.Add(row.Duration.Trim());
        }

        return string.Join(" × ", scheduleParts);
    }

    /// <summary>
    /// Formats the administration directives: e.g. "After meal, with water, Morning, Oral"
    /// </summary>
    public static string FormatAdministration(PrescriptionMedicineRowState row)
    {
        var adminParts = new List<string>();

        // Meal relation
        var mealText = GetMealRelationText(row.MealRelation, row.CustomMealRelationText);
        if (!string.IsNullOrWhiteSpace(mealText))
        {
            adminParts.Add(mealText);
        }

        // With-what
        if (!string.IsNullOrWhiteSpace(row.WithWhat))
        {
            var withWhat = row.WithWhat.Trim();
            if (withWhat.StartsWith("with ", StringComparison.OrdinalIgnoreCase) ||
                withWhat.StartsWith("with", StringComparison.OrdinalIgnoreCase))
            {
                adminParts.Add(withWhat);
            }
            else
            {
                adminParts.Add($"with {withWhat}");
            }
        }

        // Timing
        if (!string.IsNullOrWhiteSpace(row.Timing))
        {
            adminParts.Add(row.Timing.Trim());
        }

        // Route (only if non-empty, and if not obvious or as specified)
        if (!string.IsNullOrWhiteSpace(row.Route))
        {
            adminParts.Add(row.Route.Trim());
        }

        // Special instructions
        if (!string.IsNullOrWhiteSpace(row.Instructions))
        {
            adminParts.Add(row.Instructions.Trim());
        }

        return string.Join(", ", adminParts);
    }

    /// <summary>
    /// Returns 1 to 3 plain readable lines for the medicine row.
    /// </summary>
    public static IReadOnlyList<string> FormatLines(PrescriptionMedicineRowState row)
    {
        var lines = new List<string>();

        var header = FormatHeader(row);
        if (!string.IsNullOrWhiteSpace(header))
        {
            lines.Add(header);
        }

        var dosage = FormatDosageSchedule(row);
        if (!string.IsNullOrWhiteSpace(dosage))
        {
            lines.Add(dosage);
        }

        var admin = FormatAdministration(row);
        if (!string.IsNullOrWhiteSpace(admin))
        {
            lines.Add(admin);
        }

        return lines;
    }

    /// <summary>
    /// Returns a single unified summary string separated by " / " or custom separator.
    /// </summary>
    public static string FormatSummary(PrescriptionMedicineRowState row, string separator = " / ")
    {
        var lines = FormatLines(row);
        return string.Join(separator, lines);
    }

    /// <summary>
    /// Formats dosage schedule and administration directions for presentation row display.
    /// </summary>
    public static string Format(PrescriptionMedicineRowState row)
    {
        var dosage = FormatDosageSchedule(row);
        var admin = FormatAdministration(row);
        if (string.IsNullOrWhiteSpace(admin)) return dosage;
        if (string.IsNullOrWhiteSpace(dosage)) return admin;
        return $"{dosage} — {admin}";
    }

    private static string GetMealRelationText(MealRelation relation, string? customText)
    {
        return relation switch
        {
            MealRelation.BeforeMeal => "Before meal",
            MealRelation.AfterMeal => "After meal",
            MealRelation.WithMeal => "With meal",
            MealRelation.EmptyStomach => "On empty stomach",
            MealRelation.Bedtime => "At bedtime",
            MealRelation.Other => customText?.Trim() ?? string.Empty,
            _ => customText?.Trim() ?? string.Empty
        };
    }
}
