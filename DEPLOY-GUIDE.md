# Deploy: CRM marketing messages through SivaCom

Builds (17 Dec 2026):

| Package | Built from | Where it goes |
|---|---|---|
| `SivaComm\artifacts\SivaCom-api-20261217-48cfb8b.zip` | SivaCom 48cfb8b | SivaCom VM, `C:\Server\sivacomapi` (already installed) |
| `SivaComm\artifacts\SivaCom-dashboard-20261217-48cfb8b.zip` | SivaCom 48cfb8b | Cloudflare (SivaCom dashboard), optional |
| `sivayaanCRM\deploy\sivayaan-crm-api.zip` | CRM 819b43e | IIS VM, the CRM API site (port 6081) |
| `sivayaanCRM\deploy\sivayaan-crm-web-worker.zip` | CRM 819b43e + `hms-brochure.jpg` | Cloudflare Worker for crm.sivayaantechnologies.com |

Order: **SivaCom first, then the CRM.** Until the CRM's new build and its `SivaCom` section are live, the CRM keeps sending directly to Meta as it does today.

This guide is kept at the repository root because `build.ps1` deletes the `deploy` folder on every build.

## Why HMS_WEB messages are not affected

- HMS_WEB itself is not changed or redeployed.
- SivaCom's endpoints that HMS uses (OTP, welcome, reminders, common, documents) are unchanged.
- The database migration adds two columns to `application_templates`. Existing HMS template rows get an empty `variant` and no image, which is exactly what the HMS lookups match. This was tested on a database holding HMS templates: all rows were kept and work as before.
- The `hms-web` entry in SivaCom's config needs no edits.
- The only real risk is a mistake in the new CRM entry in SivaCom's config: SivaCom then refuses to start, and HMS messages stop too. That's why step A installs SivaCom and checks HMS first, step B adds the CRM entry separately, with a copy of the config to put back.

---

## A. SivaCom: install the new build (HMS keeps working)  — done

On the SivaCom VM, in an **Administrator** PowerShell.

1. **Back up the database and the config**:
   ```powershell
   New-Item -ItemType Directory -Force C:\Backups | Out-Null
   & "C:\Program Files\PostgreSQL\18\bin\pg_dump.exe" -h localhost -U <db user> -d <db name> -Fc -f C:\Backups\sivacom-before-marketing.dump
   Copy-Item C:\Server\sivacomapi\appsettings.Production.json C:\Backups\sivacom-appsettings-before-marketing.json
   ```
2. **Copy and unzip** `SivaCom-api-20261217-48cfb8b.zip`, for example to `C:\Deployments\sivacom\release-20261217`.
3. **Run the installer** from that folder: `.\Install-SivaCom.ps1`. It stops the `SivaComApi` service, copies the new build (keeping `appsettings.Production.json`), applies the migration `MarketingTemplates`, starts the service and waits until it is ready.
4. **Check that HMS still works**: `Get-Service SivaComApi` shows `Running`, and one real HMS message (an OTP or a reminder) arrives.

## B. SivaCom: add the CRM as an application  — done

5. The CRM has its own key (`crm-2026-12`) with its own Secret, different from HMS's.
6. The `sivayaan-crm` entry in `Applications` has:
   ```json
   "Templates": {
     "Marketing": {
       "HMS": { "Name": "hms_introduction", "Language": "en", "Parameters": 1, "HeaderImageUrl": "https://crm.sivayaantechnologies.com/hms-brochure.jpg" }
     }
   }
   ```
   Add other products (`LORRY`, `COPS`, `ABPS`, `GEETHVA`) and a `Default` only after Meta approves their templates. Without `Default`, leads for other products are skipped with a reason.
7. After any edit: `Restart-Service SivaComApi`, then `Get-Service SivaComApi` must show `Running`. If not, put `C:\Backups\sivacom-appsettings-before-marketing.json` back and restart, then fix the entry.
8. **Optional**: upload `SivaCom-dashboard-20261217-48cfb8b.zip` to its Cloudflare project. The Applications page then lists the CRM's marketing templates, and Messages can be filtered by Marketing.

## C. CRM web (Cloudflare): the brochure image

9. Upload `sivayaan-crm-web-worker.zip` to the Worker as before.
10. Open https://crm.sivayaantechnologies.com/hms-brochure.jpg in a browser: it must show the brochure image directly. Meta downloads it for every HMS message, so this must work before testing.

## D. CRM API on IIS

11. **Back up** the current site folder and the database (the path in `Database:Path`, e.g. `crm.db`).
12. **Copy the new build** from `sivayaan-crm-api.zip` into the site folder, **except `appsettings.Production.json`**: the zip has a blank one, and copying it would wipe your login settings.
    - Put `app_offline.htm` (any small HTML file) in the site folder so IIS releases the files.
    - Copy everything from the zip except `appsettings.Production.json`.
    - Remove `app_offline.htm`.
13. **Add the `SivaCom` section** to the site's existing `appsettings.Production.json` (next to `Auth` and `Database`):
    ```json
    "SivaCom": {
      "BaseUrl": "http://localhost:6073",
      "ClientId": "sivayaan-crm",
      "KeyId": "crm-2026-12",
      "Secret": "<the CRM secret, same as in SivaCom's sivayaan-crm entry>",
      "DailyLimit": 200
    }
    ```
    - `BaseUrl`: `http://localhost:6073` if SivaCom runs on the same VM; otherwise `https://sivacomapi.sivayaantechnologies.com`.
    - Remove the old `WhatsApp:Cloud` section if it is there; it is no longer used. Keep `WhatsApp:InboundKey`: replies still come in from SivaCom that way.
    - Recycle the site's app pool (or `iisreset`).

## E. Check end to end

14. Open https://crm.sivayaantechnologies.com → **Digital reach** → **WhatsApp**. It should read "Sending from the business number through SivaCom…" with "Sent today: 0 of 200".
15. Use **Send WhatsApp** on one HMS lead whose number is yours (or a colleague's). The result says **Sent**, and the lead's activity shows "...via SivaCom. Message id ...".
16. In SivaCom's `logs\messages-<date>.log`, follow that message id: `QUEUED`, `Sending message ... (Marketing, template hms_introduction/en, 1 parameter(s), image header)`, then `accepted`, then the delivery statuses. If Meta refuses it, the reason is on that line (for example a media download error if the brochure link does not work).
17. On the phone: the brochure image, then "Hello <business name>, Greetings from Sivayaan Technologies…".

If the CRM shows "refused the CRM's key", `ClientId`, `KeyId` or `Secret` differ between the two files. If it shows "Could not reach the messaging service", check `BaseUrl` and that SivaComApi is running.

---

## Rollback

- **CRM**: copy the backed-up site folder back and recycle the app pool. It sends directly to Meta again, provided the old `WhatsApp:Cloud` section is still in its config.
- **SivaCom config**: put `C:\Backups\sivacom-appsettings-before-marketing.json` back and restart the service.
- **SivaCom build**: reinstall the previous release zip with `Install-SivaCom.ps1`. The `sivayaan-crm` entry and the two new database columns can stay: the old build ignores `Marketing` (CRM sends are then refused with "no marketing template") and the new columns. Marketing messages already sent stay in the database, and the old dashboard may fail to list them on its Messages page. To remove the columns anyway, restore the database from `C:\Backups\sivacom-before-marketing.dump` (`pg_restore --clean`), but note that this also removes messages sent since the backup.
