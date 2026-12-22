# Database Protection Options for DoctorRx

> **Current status:** DoctorRx currently uses an **Application PIN** (PBKDF2-HMAC-SHA256, 600,000+ iterations) to protect access to the DoctorRx UI, **not** the underlying SQLite database file on disk. Do not add SQLCipher until a choice below is approved.

## Comparison of Options

| Option | Licence | Security Scope | Impact on Backups & Restore | Performance & Complexity |
| :--- | :--- | :--- | :--- | :--- |
| **1. SQLCipher** (`SQLitePCLRaw.bundle_e_sqlcipher`) | Community Edition: BSD-style open source (commercial support/FIPS builds require Zetetic commercial licence) | Encrypts the entire SQLite database file on disk (AES-256). Protects data even if the PC/drive is stolen or inspected offline. | Backups using SQLite Online Backup API produce either a decrypted snapshot (unless encrypted separately) or require `sqlcipher_export` + passphrase on restore. | ~5–15% I/O overhead; requires replacing the native `e_sqlite3` bundle, one-time plaintext-to-encrypted migration, and key management (Windows DPAPI or doctor passphrase). |
| **2. Windows-Account Protection** (BitLocker + NTFS EFS / DPAPI) | Built into Windows (BitLocker Pro/Enterprise; EFS/DPAPI built-in) | Protects files at rest when the Windows account is locked or the drive is removed. Anyone logged into the same Windows user session can still read the file. | Transparent to DoctorRx backups (`.drxbackup` files are read normally while Windows is unlocked; EFS keys must be backed up separately or another PC cannot read EFS-encrypted files). | Zero SQLite performance impact and zero EF Core / migration changes. |
| **3. None (App PIN Only — Current)** | N/A | Protects the DoctorRx UI from casual walk-up access (auto-lock, Windows session lock, `Ctrl+Alt+L`). Does **not** encrypt `doctorrx.db` on disk. | Backups and restores work with standard SQLite Online Backup API without extra key steps. | Zero overhead; simplest disaster recovery. |

## Recommendation

If clinics require at-rest file encryption against stolen drives or shared Windows accounts, **SQLCipher (`SQLitePCLRaw.bundle_e_sqlcipher`)** paired with a DPAPI-protected key or passphrase is the cleanest SQLite-native path, combined with **BitLocker** on clinic laptops. Waiting for your decision before adding any SQLCipher dependency.
