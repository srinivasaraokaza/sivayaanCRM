# Sivayaan CRM

CRM for Sivayaan Technologies' healthcare sales. ASP.NET Core 10 API (EF Core + SQLite) and a React + Vite UI.
Seeded on first run from `Healthcare_Market_Intelligence_Executive_Report_v1.xlsx` (859 businesses, scores, top-5 recommendations each).

## Run
    cd api && dotnet run          # http://localhost:5100 (creates crm.db and seeds it)
    cd web && npm install && npm run dev   # http://localhost:5173 (proxies /api to the API)

## Deploy
UI: https://crm.sivayaantechnologies.com (Cloudflare Pages). API: https://crmapi.sivayaantechnologies.com (IIS on the VM, port 6081).

Build both packages: `powershell -ExecutionPolicy Bypass -File .\build.ps1`. This writes `deploy\sivayaan-crm-web.zip` and `deploy\sivayaan-crm-api.zip`.

**API (Windows VM, IIS)**
1. On the VM install the **ASP.NET Core 10 Hosting Bundle**, then restart IIS (`iisreset`).
2. Unzip `sivayaan-crm-api.zip` into the site folder, e.g. `C:\inetpub\sivayaan-crm-api`. To update later, stop the site first and keep the existing `crm.db`.
3. In IIS, point the site at that folder, bound to port **6081** (host name `crmapi.sivayaantechnologies.com`). Set its app pool to *No Managed Code*.
4. Give the app pool identity (`IIS AppPool\<pool name>`) **Modify** rights on the folder, because SQLite creates and writes `crm.db` there.
5. Fill in `appsettings.Production.json` on the VM: `Auth:Username` and `Auth:Password` (the API refuses to start without them) and `Auth:JwtKey` (long random text, keeps users signed in across restarts). Keep this file when you redeploy. `Database:Path` can point outside the site folder so redeploys never touch the data. Allowed browser origins are `Cors:AllowedOrigins` in `appsettings.json` (already `https://crm.sivayaantechnologies.com`).
6. The API must be reachable over **https** at the URL in `config.js`. Browsers block calls from the https UI to an http API.
   - If the `crmapi` DNS record is proxied by Cloudflare (orange cloud), Cloudflare connects to the VM on port 443 by default. Use an Origin Rule to send it to 6081, or bind IIS on 443.
   - If the record is DNS-only, put `:6081` in `config.js` and use a certificate on the IIS binding.
7. Open port 6081 in Windows Firewall and in the VM's network rules.

**UI (Cloudflare Pages)**
- Direct upload: Workers & Pages → Create → Pages → *Upload assets*, then drop in the contents of `sivayaan-crm-web.zip`. Add the custom domain `crm.sivayaantechnologies.com`.
- Or connect the Git repo with root directory `web`, build command `npm run build` and output directory `dist`. The API address comes from `web/.env.production` (`VITE_API_URL`); `apiBase` in `config.js` overrides it.
- The API address is in **`config.js`** at the site root. Edit it and re-upload; no rebuild is needed.
- `_redirects` sends deep links such as `/route` to `index.html`. `_headers` stops browsers caching `config.js` and `index.html`.

## Multiple products
Leads and deals each belong to a **product**. Seeded products: HMS, Lorrywowner.com, COPs, ABPS, Geethvaweaves
(edit or add more on the Products page). The sidebar product switcher filters the dashboard, leads, accounts,
contacts and pipeline; choose "All products" for a combined view. One customer account can hold leads/deals for several products.
The healthcare market-intelligence data (HMS) is optional per account and only shows where it exists.

## Importing leads
**Import leads** (sidebar): choose a product, upload an `.xlsx` or `.csv`, check the auto-matched columns, click *Check file* for a dry run, then import.
Rows reuse an existing customer when the phone (last 10 digits), email, or name + city matches, and are skipped if that customer already has an open lead or deal for the product.
Rows with no name or an invalid email are rejected and listed. Up to 5,000 rows per import; `.xls` files must be saved as `.xlsx` first.

## Features
- **Dashboard**: key numbers (revenue and orders this month, customers, new leads, lead conversion rate, follow-ups due today); leads table with **+ Add Lead**; charts (leads and conversion by platform, monthly revenue, top-selling products); bulk-deal pipeline board; customer list; today's follow-ups.
- **Leads**: one per customer per product; filter, edit, convert to a deal. "Source" is the platform (WhatsApp, Instagram, IndiaMART, ...).
- **Pipeline**: drag-and-drop board (Prospecting to Won/Lost). Deals carry a *segment* (e.g. Clinic / Pharmacy / Lab for HMS, set per product on the Products page) and *units*; 2+ units is a bulk deal.
- **Orders and customers**: record orders on an account; accounts with orders are customers. **Active** = last order within 30 days, **At Risk** = 31-75 days, **Lost** = 76+ days. Revenue and top-selling come from orders (top-selling groups by item name, else product).
- **Today's follow-ups**: leads due today or overdue, with a *Message on WhatsApp* button (opens wa.me with a ready message; 10-digit numbers get +91). *Done* logs the follow-up and schedules the next in 3 days.
- **Field visits (Google Maps)**: every lead, follow-up, account and the account page has **Map** (opens the pin) and **Directions** (starts navigation; opens the Maps app on a phone). HMS coordinates come from the workbook's Visit Planner sheet. If an account has no coordinates the links search by name + area. Edit an account to paste a Google Maps URL or `lat, lng`, or import `Latitude` / `Longitude` columns.
- **Route planner** (`/route`): plots every open lead that has coordinates on one OpenStreetMap map and plans field routes that **always start from Location 0** (the office, shown as pin 0; set in the `Office` section of `api/appsettings.json` — currently Plus Code `G866+FF4`, Phase 2, New Shankar Nagar, Ramachandrapuram). Facilities are grouped into days of N stops (default 15, nearest to Location 0 first); each day is ordered from Location 0 (nearest-neighbour + 2-opt, computed in the browser) and has *Open route in Google Maps* links (Google allows 10 stops per link, so bigger days become consecutive parts). Narrow by area, facility type, priority, "not visited yet", or "within X km of Location 0". *Record visit* opens the visit form (see below); *Skip* leaves a facility out of the route. Distances shown are straight-line estimates. Only map tiles are fetched from OpenStreetMap; no coordinates are sent to a routing service.
- **Recording field visits** (route planner and account page → *Record visit*): choose what happened — Interested, Requested a demo, Asked for pricing, Requested a follow-up, Requested more details, Requested clarification, Decision maker not available, Facility closed, Already using other software, Not interested, Other — and add notes, the person met (saved as a contact) and the next follow-up date. The lead's status moves forward (New > Contacted > Qualified; "Not interested" closes it and removes it from follow-ups), its next action and follow-up date are set, and the visit appears on the account's activity with its outcome. Facilities visited today stay on the route page under *Visited today*. Outcomes are defined in `Stages.VisitOutcomes` (`api/Models/Entities.cs`).
- **Digital reach** (`/reach`): open leads you can contact without visiting, in two tabs. **WhatsApp** lists leads with a mobile number (10 digits starting 6-9; landlines can't use WhatsApp) with a *Message on WhatsApp* button that opens a ready-made chat. **Email** lists leads with an email address (on the account or a contact) with a *Send email* button that opens a pre-filled message in your mail app. *Mark sent* logs the contact and schedules the next follow-up in 3 days. Leads with neither are counted so you know they need a visit or call. Emails come from account/contact records, the spreadsheet import, or the *Their email* field on the visit form.
- **Accounts / Contacts / Import leads / Products** as described above.

## Sending WhatsApp marketing messages (through SivaCom)
Digital reach → WhatsApp shows **Send WhatsApp** per lead and **Send to all on this page** once the server has the `SivaCom` section (in `appsettings.Production.json`, or env vars such as `SivaCom__Secret`). The CRM decides who may be messaged; SivaCom holds the Meta token and the templates, and sends, retries and tracks delivery.

```json
"SivaCom": {
  "BaseUrl": "http://localhost:6073",
  "ClientId": "sivayaan-crm",
  "KeyId": "crm-2026-12",
  "Secret": "<the same 32+ character secret as in SivaCom>",
  "DailyLimit": 200
}
```
In SivaCom's `appsettings.Production.json`, add the CRM to `Applications` with the same ClientId (its `Code`), KeyId and Secret, and one marketing template per product (key = product code; `Default` is used for products not listed):

```json
{
  "Code": "sivayaan-crm",
  "Name": "Sivayaan CRM",
  "Enabled": true,
  "Keys": [ { "KeyId": "crm-2026-12", "Secret": "<same secret>" } ],
  "Templates": {
    "Marketing": {
      "HMS":     { "Name": "hms_introduction", "Language": "en", "Parameters": 1, "HeaderImageUrl": "https://.../hms-brochure.jpg" },
      "Default": { "Name": "sivayaan_introduction", "Language": "en", "Parameters": 1 }
    }
  }
}
```
Restart SivaCom after editing (it reads templates at startup). Each template must be approved by Meta in the **Marketing** category, with one body variable {{1}}, which the CRM fills with the business name; give a public https `HeaderImageUrl` if it has an image header. Each send is logged on the account with SivaCom's message id, moves the lead to Contacted and sets the next follow-up in 3 days. Leads that replied STOP, customers, and leads messaged in the last 24 hours are skipped.

## WhatsApp QR codes and consent
Set the **WhatsApp business number** (the number your WhatsApp agent runs on) on the **Products** page, under *WhatsApp settings*.

- **At a visit**: press **Show QR** on a stop in the Route planner (also **QR** on Leads and Digital reach, **Show QR** on an account's lead). The facility scans it with their phone camera; WhatsApp opens a chat with the business number and a ready message such as `Hi Sivayaan, please show me the HMS demo. Ref: L123` (123 = the lead id). They tap *Send*.
- **Flyers**: **Flyer QR** on the Products page gives a printable PNG per product with `Ref: FLYER-HMS`.
- The lead records **QR scanned** (status moves to Contacted, next action "Send the demo video and free-trial link", follow-up in 2 days) and **WhatsApp consent** (given / withdrawn, with how and when). Both show as small tags on Leads, Digital reach and the account page, and each change is logged in the account's activity.
- Until the agent is connected, the salesperson uses *They sent it — mark scanned* and *They agreed to updates* in the QR window.

### Webhook for the WhatsApp agent
`POST /api/whatsapp/inbound` with header `X-Api-Key: <WhatsApp:InboundKey>` and body `{ "from": "+919876543210", "text": "...", "name": "optional profile name" }`.
Set `WhatsApp:InboundKey` (long random text) in `appsettings.Production.json` or the env var `WhatsApp__InboundKey`; without it the endpoint is off (404).
The message is matched to a lead by its `Ref: L123`, otherwise by the sender's mobile (facility or contact phone). A `Ref: FLYER-<CODE>` message from an unknown number creates a new account and lead for that product.
Replies `YES` (also Y, OK, HAAN, AVUNU) record consent; `STOP` / `UNSUBSCRIBE` withdraw it; a `Ref:` message marks the QR as scanned; anything else is logged as a WhatsApp message.
The response is `{ matched, created, leadId, accountId, action, consent }` so the agent can decide what to reply (for example, ask for consent when `consent` is false).
Only send marketing templates to leads with consent.

## CORS errors
A "blocked by CORS policy" error in the browser console means the API does not list the site's exact origin in `Cors:AllowedOrigins`, or the API itself is down or returning an error (Cloudflare 502, IIS 500): those replies carry no CORS header either.

## Notes
- Seed data lives in `api/Data/seed.json` (extracted from the workbook). Delete `api/crm.db` to reseed.
- Workbook follow-up dates were stale, so seeded follow-ups are staggered from the first-run date by priority.
- "Today" and month boundaries use IST (UTC+5:30); change `Rules.UtcOffsetMinutes` in `CrmControllers.cs` for another timezone.
- Leads imported or seeded on first run count as "new leads" for 30 days.
- Access is protected by a login (see **Login** below).

## Login

The web app shows a sign-in page and the API rejects every request without a login token (only `/api/auth/login` is open).
Set the credentials in configuration, never in code:

- Development: `api/appsettings.Development.json` has `Auth:Username` / `Auth:Password` = `admin` / `admin`.
- Production (e.g. `appsettings.Production.json` on the server) **must** set `Auth:Username` and `Auth:Password`; the API refuses to start otherwise.
  Optionally set `Auth:JwtKey` (long random text) so users stay signed in across restarts, and `Auth:TokenHours` (default 12).
