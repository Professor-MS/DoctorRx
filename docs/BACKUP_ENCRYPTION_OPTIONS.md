# Password-Protected Backup Options (Gate 2 / E5g)

DoctorRx currently creates `.drxbackup` ZIP archives containing `snapshot.db`, `manifest.json` (with SHA-256 verification), and `settings/*.json`. Below are the two options for adding optional password-based encryption to `.drxbackup` archives. **No encryption library or implementation has been added yet — awaiting your decision.**

## Option 1: Built-In .NET `AES-GCM` + `PBKDF2` (`System.Security.Cryptography`) — Recommended
- **Dependencies & Licence**: Built into .NET 10 (`System.Security.Cryptography.AesGcm` and `Rfc2898DeriveBytes`). **Zero external NuGet dependencies**, MIT-licensed .NET runtime.
- **How it works**:
  1. Generate a random 16-byte salt and 12-byte nonce per backup.
  2. Derive a 256-bit key from the doctor's password using `PBKDF2-SHA256` (e.g., 600,000 iterations).
  3. Create the `.drxbackup` ZIP in memory/temp, then encrypt the archive payload with `AesGcm` (authenticated encryption — detects both wrong passwords and file tampering) and write a small unencrypted header (`DRXENC1` + salt + nonce + tag + ciphertext).
- **Trade-offs**:
  - **Pros**: Zero third-party dependencies, modern AEAD (`AES-256-GCM`), tamper-evident authentication tag, streaming/chunked or whole-archive verification.
  - **Cons**: Encrypted `.drxbackup` files are opened by DoctorRx itself (not Windows Explorer's built-in ZIP viewer).
  - **Critical Warning**: **If the doctor loses or forgets the backup password, the backup is permanently unrecoverable.** There is no backdoor or recovery key unless the doctor separately writes down the password.

## Option 2: Third-Party Encrypted ZIP Library (`SharpZipLib` or `DotNetZip`)
- **Dependencies & Licence**:
  - `SharpZipLib` (`ICSharpCode.SharpZipLib`): **MIT License** (GitHub `icsharpcode/SharpZipLib`). Supports AES-256 WinZip-compatible ZIP encryption.
  - `DotNetZip` (`SharpZipLib` / `Ionic.Zip`): Legacy MS-PL / MIT forks; less actively maintained.
- **How it works**: Writes AES-256 encrypted entries directly inside a standard `.zip` container.
- **Trade-offs**:
  - **Pros**: Standard ZIP tools (7-Zip, WinRAR) can inspect/extract entries with the password.
  - **Cons**: Adds an external NuGet dependency; WinZip AES format does not encrypt file names/directory headers (`manifest.json`, `snapshot.db`, `settings/*.json` filenames remain visible) unless the whole archive is wrapped.
  - **Critical Warning**: **A lost password still means an unrecoverable backup.**
