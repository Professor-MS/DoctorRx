# DoctorRx Disaster Recovery Guide (For Doctors & Clinic Staff)

This guide explains how to keep your clinic records safe and how to recover everything if your clinic computer stops working, is lost, or is replaced.

---

## 1. Where Your Data Lives
- DoctorRx stores your entire clinic database (patients, prescriptions, medicines, investigation requests, clinic logo, doctor signature, and settings) locally on your PC under `%LOCALAPPDATA%\DoctorRx`.
- **Important**: Keep the live DoctorRx database on your PC's local drive (for example `C:\`). Do **not** place the live database folder inside OneDrive, Dropbox, or Google Drive, because cloud sync locks can damage an active SQLite database.
- Instead, set your **Backup Folder** to a separate drive (such as a USB flash drive, external hard drive, `D:\` drive, or a cloud-synced folder like `OneDrive\DoctorRxBackups`).

---

## 2. How to Check If Your Clinic Is Protected
Look at the **Backup Status** card on the **Dashboard** or in **Settings -> Database & Backups**:
- **Protected (Green)**: DoctorRx found a verified `.drxbackup` file created within the last 7 days on a different drive/volume from your live database.
- **Not Protected (Amber/Red Warning)**: No recent verified external backup was found (for example, your USB drive is unplugged or backups are only on the same `C:\` drive). Plug in your backup drive or click **Backup Now**.

---

## 3. What to Do If Your PC Dies (Step-by-Step)
1. **Locate your latest `.drxbackup` file** from your USB drive, external hard drive, or OneDrive/Google Drive/Dropbox backup folder.
2. **Install DoctorRx** on the new or repaired Windows PC.
3. **Launch DoctorRx**. Because the new PC has no doctor profile yet, the **First-Run Setup** screen will open automatically.
4. Click **"Restore from a backup"**.
5. **Select your `.drxbackup` file**. DoctorRx will verify its integrity checksum and show you:
   - Doctor Name & Clinic Name
   - Number of Patients & Prescriptions
   - Backup Date & App Version
6. Click **"Restore & Start"**.
   - If your backup came from an older version of DoctorRx, DoctorRx automatically upgrades the database schema safely.
   - Your patients, prescriptions, clinic logo, doctor signature, and print layout settings will all be restored immediately.
7. **Re-configure your Backup Folder** in **Settings -> Database & Backups** if your new PC uses a different drive letter.
