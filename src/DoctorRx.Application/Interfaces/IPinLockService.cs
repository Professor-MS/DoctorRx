using System;
using System.Threading.Tasks;

namespace DoctorRx.Application.Interfaces;

public record PinSetupResult(bool Success, string? RecoveryCode, string? ErrorMessage);

public record PinVerifyResult(bool Success, TimeSpan LockoutRemaining, string? ErrorMessage);

public interface IPinLockService
{
    bool HasPinConfigured { get; }
    bool IsLocked { get; }
    int AutoLockMinutes { get; }
    DateTime? LockoutUntilUtc { get; }

    Task<PinSetupResult> SetPinAsync(string pin);
    Task<PinSetupResult> ChangePinAsync(string currentPin, string newPin);
    Task<bool> RemovePinAsync(string currentPin);
    Task<PinVerifyResult> VerifyPinAsync(string pin);
    Task<PinVerifyResult> ResetPinWithRecoveryCodeAsync(string recoveryCode, string newPin);
    void Lock();
    void RecordActivity();
    bool ShouldAutoLock(DateTime? utcNow = null);
}
