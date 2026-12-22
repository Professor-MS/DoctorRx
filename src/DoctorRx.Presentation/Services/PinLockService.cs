using System;
using System.Threading.Tasks;
using DoctorRx.Application.Interfaces;
using DoctorRx.Application.Services;
using DoctorRx.Domain.Interfaces;

namespace DoctorRx.Presentation.Services;

public class PinLockService : IPinLockService
{
    private readonly IAppPreferencesService _preferencesService;
    private readonly IAuditService? _auditService;
    private readonly IClock _clock;
    private int _consecutiveFailures;
    private DateTime? _lockoutUntilUtc;
    private DateTime _lastActivityUtc;
    private bool _isLocked;

    public PinLockService(
        IAppPreferencesService preferencesService,
        IClock clock,
        IAuditService? auditService = null)
    {
        _preferencesService = preferencesService;
        _clock = clock;
        _auditService = auditService;
        _lastActivityUtc = _clock.UtcNow;
    }

    public bool HasPinConfigured => !string.IsNullOrWhiteSpace(_preferencesService.GetPreferences().PinHash);
    public bool IsLocked => _isLocked;
    public int AutoLockMinutes => Math.Max(1, _preferencesService.GetPreferences().AutoLockMinutes);
    public DateTime? LockoutUntilUtc => _lockoutUntilUtc;

    public async Task<PinSetupResult> SetPinAsync(string pin)
    {
        if (string.IsNullOrWhiteSpace(pin) || pin.Trim().Length < 4)
        {
            return new PinSetupResult(false, null, "PIN / password must be at least 4 characters.");
        }

        string trimmed = pin.Trim();
        string recoveryCode = PinHasher.GenerateRecoveryCode();
        var prefs = _preferencesService.GetPreferences();
        bool wasConfigured = !string.IsNullOrWhiteSpace(prefs.PinHash);

        prefs.PinHash = PinHasher.HashSecret(trimmed);
        prefs.RecoveryCodeHash = PinHasher.HashSecret(NormalizeRecoveryCode(recoveryCode));
        await _preferencesService.SavePreferencesAsync(prefs);

        _consecutiveFailures = 0;
        _lockoutUntilUtc = null;
        _isLocked = false;
        RecordActivity();

        if (_auditService != null)
        {
            await _auditService.RecordAsync(wasConfigured ? "PinChanged" : "PinSet", "Security");
        }

        return new PinSetupResult(true, recoveryCode, null);
    }

    public async Task<PinSetupResult> ChangePinAsync(string currentPin, string newPin)
    {
        var prefs = _preferencesService.GetPreferences();
        if (!PinHasher.VerifySecret(currentPin?.Trim(), prefs.PinHash))
        {
            return new PinSetupResult(false, null, "Current PIN is incorrect.");
        }

        return await SetPinAsync(newPin);
    }

    public async Task<bool> RemovePinAsync(string currentPin)
    {
        var prefs = _preferencesService.GetPreferences();
        if (!PinHasher.VerifySecret(currentPin?.Trim(), prefs.PinHash))
        {
            return false;
        }

        prefs.PinHash = null;
        prefs.RecoveryCodeHash = null;
        await _preferencesService.SavePreferencesAsync(prefs);

        _consecutiveFailures = 0;
        _lockoutUntilUtc = null;
        _isLocked = false;

        if (_auditService != null)
        {
            await _auditService.RecordAsync("PinRemoved", "Security");
        }

        return true;
    }

    public async Task<PinVerifyResult> VerifyPinAsync(string pin)
    {
        var now = _clock.UtcNow;
        if (_lockoutUntilUtc.HasValue && now < _lockoutUntilUtc.Value)
        {
            var remaining = _lockoutUntilUtc.Value - now;
            return new PinVerifyResult(false, remaining, $"Too many failed attempts. Try again in {Math.Ceiling(remaining.TotalSeconds)} seconds.");
        }

        var prefs = _preferencesService.GetPreferences();
        if (PinHasher.VerifySecret(pin?.Trim(), prefs.PinHash))
        {
            _consecutiveFailures = 0;
            _lockoutUntilUtc = null;
            _isLocked = false;
            RecordActivity();

            if (_auditService != null)
            {
                await _auditService.RecordAsync("UnlockSucceeded", "Security");
            }

            return new PinVerifyResult(true, TimeSpan.Zero, null);
        }

        _consecutiveFailures++;
        var delay = PinHasher.GetLockoutDelay(_consecutiveFailures);
        if (delay > TimeSpan.Zero)
        {
            _lockoutUntilUtc = now.Add(delay);
        }

        if (_auditService != null)
        {
            await _auditService.RecordAsync("UnlockFailed", "Security", outcome: "Failed");
        }

        string msg = delay > TimeSpan.Zero
            ? $"Incorrect PIN. Please wait {Math.Ceiling(delay.TotalSeconds)} seconds before trying again."
            : "Incorrect PIN. Please try again.";

        return new PinVerifyResult(false, delay, msg);
    }

    public async Task<PinVerifyResult> ResetPinWithRecoveryCodeAsync(string recoveryCode, string newPin)
    {
        var prefs = _preferencesService.GetPreferences();
        if (string.IsNullOrWhiteSpace(prefs.RecoveryCodeHash) ||
            !PinHasher.VerifySecret(NormalizeRecoveryCode(recoveryCode), prefs.RecoveryCodeHash))
        {
            return new PinVerifyResult(false, TimeSpan.Zero, "Invalid recovery code.");
        }

        var setup = await SetPinAsync(newPin);
        if (!setup.Success)
        {
            return new PinVerifyResult(false, TimeSpan.Zero, setup.ErrorMessage);
        }

        return new PinVerifyResult(true, TimeSpan.Zero, null);
    }

    public void Lock()
    {
        if (!HasPinConfigured) return;
        _isLocked = true;
        if (_auditService != null)
        {
            _ = _auditService.RecordAsync("AppLocked", "Security");
        }
    }

    public void RecordActivity()
    {
        _lastActivityUtc = _clock.UtcNow;
    }

    public bool ShouldAutoLock(DateTime? utcNow = null)
    {
        if (!HasPinConfigured || _isLocked) return false;
        var now = utcNow ?? _clock.UtcNow;
        return (now - _lastActivityUtc).TotalMinutes >= AutoLockMinutes;
    }

    private static string NormalizeRecoveryCode(string? code) =>
        (code ?? string.Empty).Trim().Replace("-", string.Empty, StringComparison.Ordinal).ToUpperInvariant();
}
