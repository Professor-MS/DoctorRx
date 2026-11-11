# DoctorRx Architectural Specification

## 1. Domain Entities & Database Schema

The database is built on SQLite via Entity Framework Core 10 with Write-Ahead Logging (`WAL`), `foreign_keys=ON`, `busy_timeout=5000`, and `synchronous=FULL` (ADR 001). Indexes are created on frequently queried columns for performance at scale (e.g. 100,000+ patient records).

### Patients Table (`Patients`)
- `Id` (INTEGER, PK, Auto-increment)
- `RecordNumber` (TEXT(50), Unique Index - format `P-######`)
- `Name` (TEXT(150))
- `NormalizedName` (TEXT(150) COLLATE NOCASE, Indexed for prefix search)
- `DateOfBirth` (TEXT, Nullable, DateOnly format `yyyy-MM-dd`)
- `Age` (INTEGER, Nullable)
- `AgeRecordedDate` (TEXT, Nullable, DateOnly format `yyyy-MM-dd`)
- `Gender` (INTEGER - Enum: 0=NotSpecified, 1=Male, 2=Female, 3=Other)
- `Phone` (TEXT(30))
- `PhoneDigits` (TEXT(30), Indexed for numeric search)
- `Address` (TEXT(300))
- `MedicalHistoryNotes` (TEXT(1000))
- `KnownAllergies` (TEXT(500))
- `IsArchived` (INTEGER, Default 0, Indexed)
- `ArchivedAtUtc` (TEXT, Nullable)
- `LastVisitDate` (TEXT, Nullable, DateOnly format - automatically tracked on prescription finalize and recalculated on cancel)
- `CreatedAtUtc` (TEXT)
- `UpdatedAtUtc` (TEXT, Nullable)

### Doctors Table (`Doctors`)
- `Id` (INTEGER, PK, Auto-increment)
- `Name` (TEXT(150))
- `Qualification` (TEXT(150))
- `RegistrationNumber` (TEXT(50))
- `Specialization` (TEXT(150))
- `Phone` (TEXT(30))
- `Email` (TEXT(100))
- `ClinicName` (TEXT(200))
- `ClinicAddress` (TEXT(300))
- `ClinicPhone` (TEXT(30))
- `HeaderText` (TEXT(500))
- `FooterText` (TEXT(500))
- `IsActive` (INTEGER, Default 1)
- `CreatedAtUtc` (TEXT)
- `UpdatedAtUtc` (TEXT, Nullable)

### Medicines Table (`Medicines`)
- `Id` (INTEGER, PK, Auto-increment)
- `Name` (TEXT(150), Indexed)
- `NormalizedName` (TEXT(150) COLLATE NOCASE, Indexed for prefix search)
- `GenericName` (TEXT(150) COLLATE NOCASE, Indexed for prefix search)
- `Form` (TEXT(50) - Tablet, Syrup, Injection, Capsule, Drops, Ointment, etc. Required, zero defaults)
- `Strength` (TEXT(50) - e.g. 500 mg, 120 mg/5 ml)
- `IsActive` (INTEGER, Default 1)
- `CreatedAtUtc` (TEXT)
- `UpdatedAtUtc` (TEXT, Nullable)

*(Core product principle: DoctorRx never stores default dose, frequency, route, or instructions in the catalog).*

### Prescriptions Table (`Prescriptions`)
- `Id` (INTEGER, PK, Auto-increment)
- `PrescriptionNumber` (TEXT(50), Unique Index - format `RX-YYYYMMDD-####` or `RX-YYYYMMDD-####-A#`)
- `PatientId` (INTEGER, FK -> Patients, Restrict Delete)
- `DoctorId` (INTEGER, FK -> Doctors, Restrict Delete)
- `PrescriptionDate` (TEXT, DateOnly, Indexed)
- `ParentPrescriptionId` (INTEGER, Nullable, FK -> Prescriptions)
- `AmendmentNumber` (INTEGER, Default 0)
- `Version` (INTEGER, Concurrency Token)
- `Doctor_Name` ... `Doctor_ClinicName` (Owned Doctor Snapshot at time of finalization)
- `Patient_Name`, `Patient_Gender`, `Patient_AgeText` (Owned Patient Snapshot at time of finalization)
- `ChiefComplaints` (TEXT(1000))
- `BloodPressure` (TEXT(20))
- `PulseRate` (TEXT(20))
- `Temperature` (TEXT(20))
- `WeightKg` (TEXT(20))
- `ClinicalNotes` (TEXT(2000))
- `GeneralAdvice` (TEXT(2000))
- `FollowUpDate` (TEXT, Nullable, DateOnly)
- `Status` (INTEGER - Enum: 1=Finalized, 2=Cancelled, 3=Superseded)
- `FinalizedAtUtc` (TEXT)
- `CancelledAtUtc` (TEXT, Nullable)
- `CancellationReason` (TEXT(500), Nullable)
- `CreatedAtUtc` (TEXT)
- `UpdatedAtUtc` (TEXT, Nullable)

### PrescriptionMedicines Table (`PrescriptionMedicines`)
- `Id` (INTEGER, PK, Auto-increment)
- `PrescriptionId` (INTEGER, FK -> Prescriptions, Cascade Delete)
- `MedicineId` (INTEGER, FK -> Medicines, `ON DELETE RESTRICT`)
- `MedicineName` (TEXT(150) - Immutable snapshot)
- `GenericName` (TEXT(150), Nullable - Immutable snapshot)
- `Form` (TEXT(50) - Immutable snapshot)
- `Strength` (TEXT(50) - Immutable snapshot)
- `Dose` (TEXT(50) - e.g. 1 tab, 5 ml)
- `Frequency` (TEXT(50) - e.g. TDS, BD, 1-0-1)
- `Timing` (TEXT(100), Nullable)
- `MealRelation` (INTEGER - Enum: BeforeMeal, AfterMeal, WithMeal, EmptyStomach, etc.)
- `CustomMealRelationText` (TEXT(100), Nullable)
- `WithWhat` (TEXT(100), Nullable)
- `Route` (TEXT(50))
- `Duration` (TEXT(50))
- `Instructions` (TEXT(500), Nullable)
- `SortOrder` (INTEGER)

### NumberSequences Table (`NumberSequences`)
- `SequenceKey` (TEXT(50), PK)
- `CurrentValue` (INTEGER)
- `UpdatedAtUtc` (TEXT)

### Drafts Table (`Drafts`)
- `Id` (INTEGER, PK, Auto-increment)
- `DraftKey` (TEXT(100), Unique Index - e.g. `doc_1_active` or prescription-specific key)
- `DoctorId` (INTEGER, Indexed)
- `PatientId` (INTEGER, Nullable, Indexed)
- `JsonPayload` (TEXT - JSON representation of `PrescriptionComposerState`)
- `CreatedAtUtc` (TEXT)
- `UpdatedAtUtc` (TEXT, Indexed)

*(Drafts older than 30 days are flagged with `IsOlderThan30Days` for visual identification, but are never silently auto-deleted).*

---

## 2. Anti-Tamper SQLite Triggers

Immutability and transition state integrity are enforced at the SQLite engine level:
1. `trg_prevent_prescription_tamper`: Prohibits mutation of finalized clinical metadata (`ChiefComplaints`, `ClinicalNotes`, `GeneralAdvice`, `FollowUpDate`, `FollowUpText`, `BloodPressure`, `PulseRate`, `Temperature`, `WeightKg`), sequence identifiers, and doctor/patient snapshots (`Doctor_Name`...`Doctor_ClinicName`, `Patient_Name`, `Patient_Gender`, `Patient_AgeText`). Allows only valid state transitions (`Finalized` (1) -> `Cancelled` (2) or `Superseded` (3)). Prohibits any modifications once a prescription reaches terminal status.
2. `trg_prevent_prescription_delete`: Prohibits deleting prescription records.
3. `trg_prevent_prescription_medicine_delete`: Prohibits deleting prescribed medicine items.
4. `trg_prevent_prescription_medicine_update`: Prohibits altering prescribed medicine rows.
5. `trg_prevent_prescription_medicine_insert_after_terminal`: Prohibits adding medicine items to cancelled or superseded prescriptions.

---

## 3. Atomic Sequence Numbering & Resilience

- Sequence numbers are allocated within the exact same SQLite write transaction as the prescription record using `BEGIN IMMEDIATE` semantics via `IUnitOfWork.BeginWriteTransactionAsync()`.
- Rolling back the transaction reverts the sequence counter, ensuring zero gaps on failed saves.
- Transient lock contention (`SQLITE_BUSY`) triggers a full-transaction retry loop with exponential jitter (up to 5 attempts).

---

## 4. Zero Clinical Defaulting Principle

- DoctorRx strictly enforces that the physician makes every clinical choice.
- **Forbidden**: Defaulting, suggesting, or pre-filling doses (e.g. "500 mg"), frequencies (e.g. "TDS"), routes (e.g. "Oral"), durations (e.g. "5 days"), or instructions.
- **Allowed Pre-filling**: Non-clinical identity data from the doctor's catalog (Medicine Name, Generic Name, Form, Strength). These fields remain fully editable by the physician.
- **Validation**:
  - **Blocking Errors**: No patient selected, no medicine items, missing medicine name, missing dose, missing frequency, or field length violations.
  - **Non-Blocking Warnings**: Missing Form is treated as a warning and highlighted to the doctor, but does not block finalization.

---

## 5. Draft Autosave, Serialization, & Recovery Architecture

1. **Debounced Autosave & Safety Interval**:
   - Keystrokes in the prescription composer trigger a 2-second debounce timer.
   - An independent 15-second safety timer guarantees periodic flushes during continuous typing.
2. **Serialized Saves (Last-Write-Wins)**:
   - Saves are serialized via `SemaphoreSlim(1, 1)` to eliminate race conditions between timers and manual saves.
3. **Zombie Draft Elimination**:
   - When the physician initiates finalization, autosave timers are stopped immediately.
   - In-flight background saves are awaited.
   - The composer state is marked `IsFinalized = true`, causing any subsequent `SaveAsync` calls to reject writing.
   - Upon successful finalization transaction, the draft is atomically removed from the database and disk.
4. **Untrusted Draft Patient Data & Fresh Database Snapshots**:
   - Patient demographics in the draft JSON payload are treated as untrusted display hints.
   - On draft recovery, fresh patient data is re-queried directly from the `Patients` table in SQLite.
   - On finalization, doctor and patient snapshots are captured strictly from live database records, never from draft or composer memory state.
5. **Non-Blocking Window Closing**:
   - `Window.Closing` cancels the synchronous OS close event, displays an asynchronous confirmation dialog, awaits any pending draft serialization asynchronously, and then programmatically closes the window without blocking the UI dispatcher thread (`.Result`/`.Wait()` are prohibited).

---

## 6. Disaster Recovery, GFS Retention & Database Integrity Architecture (Gate 5A)

1. **Online SQLite Backup Engine**:
   - Employs SQLite Online Backup API (`sourceConn.BackupDatabase(destConn)`) on an open, live connection with `PRAGMA busy_timeout=5000` and exponential backoff retry.
   - Non-blocking online snapshot allows active reads and writes during backup execution without database locks.
   - Computes SHA-256 hash and table counts directly from snapshot database.
   - Bundles database snapshot, `manifest.json`, and clinic JSON settings files into an atomic `.drxbackup` container (ZIP compression).
   - Writes to a `.tmp` file and performs atomic rename upon successful verification.
   - Never logs or writes any Patient PII into backup filenames, manifest payloads, or log streams.

2. **GFS Retention Policy Engine**:
   - Automatically tracks Grandfather-Father-Son retention tiers:
     - **Daily**: Keeps the last 7 daily backups.
     - **Weekly**: Keeps the last 4 weekly backups (anchored to Sunday snapshots).
     - **Monthly**: Keeps the last 3 monthly backups (anchored to 1st of month snapshots).
   - Enforces the **Protect Only Backup Rule**: will never delete the last remaining backup even if it falls outside retention windows.
   - Isolates pre-restore Safety backups in a separate directory (`%LOCALAPPDATA%\DoctorRx\Backups\Safety\`) with dedicated retention (default 5).

3. **Safe Restore Pipeline & Atomic Swap**:
   - Validates `.drxbackup` archive integrity, checksum, and database schema forward compatibility.
   - Rejects backups created by newer versions of DoctorRx to avoid silent data loss. Automatically runs forward EF Core migrations if restoring an older backup.
   - Creates an automated pre-restore safety snapshot before touching live data.
   - Staging directory swap: extracts and validates in a temporary staging folder, checkpoints the active WAL, atomically swaps database files, and restores clinic settings (strictly excluding non-transportable `window-placement.json`).
   - Reverts automatically to previous database state if any stage fails.

4. **Startup Integrity Checks & Forensics Quarantine**:
   - Checks that database path is on a local filesystem; blocks dangerous network/UNC paths (`\\` or `DriveType.Network`) to prevent SQLite network filesystem corruption.
   - Runs `PRAGMA quick_check;` and `PRAGMA foreign_key_check;` during startup.
   - If fatal database corruption is detected, the corrupted database is safely renamed to `doctorrx.corrupt-<timestamp>.db` to preserve forensics evidence and halts with actionable guidance rather than crashing or destroying user data.

5. **Clean Shutdown WAL Checkpointing**:
   - Intercepts `App.OnExit`, `App.OnSessionEnding`, and `MainWindow.OnClosing`.
   - Executes `PRAGMA wal_checkpoint(TRUNCATE);` to flush all write-ahead log frames into the main database file, ensuring a clean zero-byte or deleted WAL upon application exit.
   - Executes automatic shutdown backups when configured.

---

## 7. Prescription Search & Read-Only Audit History Architecture (Gate H1)

1. **Read-Only Audit Guarantees**:
   - Prescriptions in the history grid are immutable clinical audit records.
   - History views execute pure read-only queries. The database interceptor asserts 0 non-SELECT statements and 0 `SaveChanges` operations during history browsing.
   - Actions (`Edit`, `Cancel`) are permanently disabled for already `Cancelled` or `Superseded` records.

2. **Token Indexing Model**:
   - `PrescriptionSearchTokens` indexes prescription number components (raw number, stripped prefix, date component `YYYYMMDD`, sequence number with and without leading zeros, and amendment indicators), snapshot patient name tokens, and prescribed medicine brand/generic tokens.
   - Decoupled from live patient demographics: patient name renames or phone updates do not require rewriting prescription search tokens. Dual resolution joins candidate patient IDs via indexed `PatientSearchTokens`.

3. **Composite B-Tree Indexes & Zero Temp B-Tree Sorting**:
   - Chronological sorting: uses `IX_Prescriptions_Date_Id` on `(PrescriptionDate, Id)` or `IX_Prescriptions_Date`.
   - Status filtering: uses `IX_Prescriptions_Status_Date` on `(Status, PrescriptionDate)`.
   - Patient filtering: uses `IX_Prescriptions_PatientId_Date` on `(PatientId, PrescriptionDate)`.
   - Patient name sorting: uses `IX_Prescriptions_SnapshotName_Id` on `(Patient_Name COLLATE NOCASE, Id)`.
   - Token lookup: uses covering index `IX_PrescriptionSearchTokens_Token_PrescriptionId` on `(Token, PrescriptionId)`.
   - Default view avoids multi-value `IN (1, 2)` index sorts by filtering `Status != Superseded`, allowing SQLite to scan the date index directly and terminate at `LIMIT 50` with zero temporary B-tree allocations.

4. **Pagination vs "Load More"**:
   - The Patients list uses an infinite-scroll "Load More" append pattern suitable for directory browsing.
   - Prescription History is a clinical audit grid requiring deterministic page navigation (`First`, `Previous`, `Next`, `Last`, `Page N of M`), page count capping at `10,000+`, and exact scroll position restoration upon navigating back from prescription detail.

5. **Stale Query Protection & Cancellation**:
   - Fast keystroke entry debounces queries and cancels in-flight tasks via `CancellationTokenSource`.
   - A monotonic sequence token (`_searchRequestId`) ensures that out-of-order or late-returning query results are discarded.
   - Operation cancellation does not clear the existing prescription list or flash empty states.

6. **Digit-Only & Format Search Support**:
   - Real prescription number formats are supported: full format (`RX-20261009-000012`), partial prefix (`P-000012`), raw sequence number (`12`), padded sequence (`0012`), and date part (`20261009`).

7. **Token Search Query Strategy & Known Scale Limit**:
   - Query routing: When text search is performed, tokens are parsed and evaluated against `PrescriptionSearchTokens` using `SelectiveThreshold` (10,000).
   - Candidate sets $\le 200$ IDs use parameterized SQL `IN (...)` lists.
   - Candidate sets from 201 up to 10,000 IDs use SQLite's native `json_each({0})` virtual table subquery with IDs passed as a single JSON parameter, avoiding query compilation limits and running in $\sim 5-15\text{ ms}$.
   - Non-selective tokens ($> 10,000$ matches) fall back to an `EXISTS (SELECT 1 FROM PrescriptionSearchTokens ...)` subquery.
   - **Known Scale Limit**: Searches whose matching set exceeds `SelectiveThreshold` ($> 10,000$) and sits entirely in the oldest records can take $2-3\text{ seconds}$ on a 500k prescription database because SQLite scans backwards along the `(PrescriptionDate, Id)` index evaluating the `EXISTS` subquery across hundreds of thousands of non-matching recent rows before reaching the matching window.
   - **Clinic Context**: Realistic solo/outpatient clinic volume is $\sim 20-50$ prescriptions per day ($\sim 7,000-18,000$ per year). Reaching 500,000 prescriptions represents 30–50+ years of high-volume practice.
   - **Future Fix**: When database sizes approach hundreds of thousands of records, adding `PrescriptionDate` into `PrescriptionSearchTokens` and indexing `(Token, PrescriptionDate DESC, PrescriptionId DESC)` will allow SQLite to navigate directly to the newest matching tokens without scanning non-matching parent rows.

8. **Placeholder UI Text**:
   - The PDF export button in prescription detail displays the exact tooltip: `"PDF export arrives with the printing update"`.


