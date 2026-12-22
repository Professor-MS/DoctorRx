using System;
using System.Globalization;
using System.Linq;
using System.Text;

namespace DoctorRx.Application.Common;

public static class PhoneNormalizer
{
    /// <summary>
    /// Strips spaces, dashes, parentheses, and '+' for stored/duplicate comparison.
    /// Returns empty string if null/whitespace.
    /// </summary>
    public static string NormalizeForComparison(string? rawPhone)
    {
        if (string.IsNullOrWhiteSpace(rawPhone))
        {
            return string.Empty;
        }

        var sb = new StringBuilder(rawPhone.Length);
        foreach (char c in rawPhone.Trim())
        {
            if (char.IsDigit(c))
            {
                sb.Append(c);
            }
        }
        return sb.ToString();
    }

    /// <summary>
    /// Soft phone validation (never blocks saving or loading existing records).
    /// Returns null when empty or valid; returns a gentle hint when digit count &lt; 7 or &gt; 15,
    /// when a number starting with 03 is not 11 digits, or when unexpected characters are present.
    /// </summary>
    public static string? GetSoftValidationWarning(string? rawPhone)
    {
        if (string.IsNullOrWhiteSpace(rawPhone))
        {
            return null;
        }

        string trimmed = rawPhone.Trim();
        var digits = new StringBuilder(trimmed.Length);
        foreach (char c in trimmed)
        {
            if (char.IsDigit(c))
            {
                digits.Append(c);
            }
            else if (c is ' ' or '-' or '+' or '(' or ')')
            {
                continue;
            }
            else
            {
                return "Check this number — use digits, +, spaces, or dashes only.";
            }
        }

        string digitStr = digits.ToString();
        if (digitStr.Length < 7 || digitStr.Length > 15)
        {
            return "Check this number — expected 7 to 15 digits.";
        }

        if (digitStr.StartsWith("03", StringComparison.Ordinal) && digitStr.Length != 11)
        {
            return "Check this number — numbers starting with 03 usually have 11 digits.";
        }

        return null;
    }

    public static bool TryNormalize(string? rawPhone, string defaultCountryCode, out string normalizedDigits)
    {
        normalizedDigits = string.Empty;
        if (string.IsNullOrWhiteSpace(rawPhone))
        {
            return false;
        }

        string countryCode = new string((defaultCountryCode ?? "92").Where(char.IsDigit).ToArray());
        if (string.IsNullOrEmpty(countryCode))
        {
            countryCode = "92";
        }

        string trimmed = rawPhone.Trim();
        var sb = new StringBuilder(trimmed.Length);
        foreach (char c in trimmed)
        {
            if (char.IsDigit(c))
            {
                sb.Append(c);
            }
            else if (c is ' ' or '-' or '(' or ')' or '+' or '.')
            {
                continue;
            }
            else
            {
                // Reject letters or unexpected symbols
                return false;
            }
        }

        string digits = sb.ToString();
        if (digits.Length < 7)
        {
            return false;
        }

        // Handle 00<countryCode>...
        if (digits.StartsWith("00", StringComparison.Ordinal))
        {
            digits = digits[2..];
        }
        // Handle local leading 0 (e.g. Pakistan 03XXXXXXXXX -> 923XXXXXXXXX)
        else if (digits.StartsWith('0'))
        {
            digits = countryCode + digits[1..];
        }
        // Handle bare mobile without leading 0 or country code (e.g. 3XXXXXXXXX -> 923XXXXXXXXX)
        else if (!digits.StartsWith(countryCode, StringComparison.Ordinal) && digits.Length == 10 && countryCode == "92" && digits.StartsWith('3'))
        {
            digits = countryCode + digits;
        }

        // International E.164 digit count is 10..15
        if (digits.Length < 10 || digits.Length > 15)
        {
            return false;
        }

        // Reject all-zero numbers
        if (digits.All(c => c == '0'))
        {
            return false;
        }

        normalizedDigits = digits;
        return true;
    }

    public static string FormatMessage(string template, string clinicName, string rxNumber, DateOnly prescriptionDate)
    {
        string safeTemplate = string.IsNullOrWhiteSpace(template)
            ? "Prescription {RxNumber} issued on {Date} by {ClinicName}."
            : template;

        return safeTemplate
            .Replace("{ClinicName}", clinicName ?? string.Empty, StringComparison.OrdinalIgnoreCase)
            .Replace("{RxNumber}", rxNumber ?? string.Empty, StringComparison.OrdinalIgnoreCase)
            .Replace("{Date}", prescriptionDate.ToString("dd MMM yyyy", CultureInfo.InvariantCulture), StringComparison.OrdinalIgnoreCase);
    }

    public static string BuildWhatsAppAppUri(string normalizedPhone, string messageText) =>
        $"whatsapp://send?phone={Uri.EscapeDataString(normalizedPhone)}&text={Uri.EscapeDataString(messageText)}";

    public static string BuildWhatsAppWebUri(string normalizedPhone, string messageText) =>
        $"https://wa.me/{Uri.EscapeDataString(normalizedPhone)}?text={Uri.EscapeDataString(messageText)}";
}
