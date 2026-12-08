# Check Sheets module

**Source of truth:** the customer-approved prototype `YKK_Plant_Portal-V-final.html`. Its design and flow after sign-in are reproduced exactly; sign-in itself is the portal's.

**Branch:** `checksheets`, cut from `develop`. Merged to `develop`, then to `main` (the build branch), when complete.

## 1. Requirement analysis

### Users and roles

The prototype's three roles become module permissions held through portal roles:

| Prototype role | Does | Permissions |
|---|---|---|
| Operator | Fills the check sheets mapped to them, on their assigned shift; sees My Submissions | `checksheets.sheets.view`, `checksheets.entries.create` |
| Manager | Approves or sends back their team's sheets (the operators whose approver they are) | `…sheets.view`, `…entries.approve`, `…reports.export` |
| Admin | Dashboard, Analytical View, Admin Settings; sees and decides every team's sheets | all six, including `…dashboard.view` and `…settings.manage` |

**What each user carries** (module profile, admin-managed):
- employee ID and designation;
- department;
- assigned shift (A, B or C), or General for managers and admins, who see all shifts;
- the engineer auto-filled on their sheets;
- their approver;
- the sheets mapped to them (operators).

**Sign-in:** the user name and password stay in the portal. The prototype's department and shift pickers on the sign-in page become the user's assigned values.

### The 20 controlled forms, in five categories

| Category | Forms |
|---|---|
| QUALITY (13) | IVAF 05/04, 03/04, 10/04 Top Stop Thickness; 02/02, 04/02, 08/01 Bottom Stop Thickness; 14/02, 13/03, 09/02 Insert & Retainer Pin Thickness; 12/01, 11/01, 07/01 Cord Thickness; 17/01 Slider Tape Path |
| ATTRIBUTE (2) | IVAF 01/04 A1–A5 with E1 safety checks; IVAF 06/03 After Adjustment A1–A5 |
| INSPECTION (3) | IVAF 36/01 Cooling Fan & Filter Mat; IVSF 84/00 Daily 5S Inspection; IVAF 26/04 Slider Changing Record |
| BREAKDOWN (1) | IVAF 32/01 Machine Breakdown Sheet (also rolls up into the Breakdown / PM Record) |
| WASTE (1) | IVAF 25/01 Daily Waste Record |

Each quality sheet has:
- a measurement spec (nominal ± tolerance, printed scale and step);
- operator check points, and engineering check points (daily, weekly or monthly);
- checked-by per shift, production per shift (1000 pcs), E1 sign;
- monthly sign-off boxes and notes.

### Screens (after sign-in), as approved

| Menu | Screen | Who |
|---|---|---|
| Dashboard | Compliance gauge, submissions, defects, downtime, today's coverage (sheet × shift), recent NOK, breakdown and waste snapshots; filters for department, category, sheet, shift, M/C and operator; sheet focus with readings chart and Cpk | Admin |
| Analytical View | OK/NOK donut, submissions by group, breakdowns by category and type, measurement capability (Cpk), waste by category, 14-day trend | Admin |
| Data Entry ▾ | By category, then sheet. Every entry form has the same parts, listed below. | Operator / all |
| Check Sheets ▾ | Monthly sheet per category and sheet, by machine and month: drawn on the original paper form (A4 landscape) with values in the boxes; digital view and submissions below; monthly sign-off; print and PDF | All |
| Reports ▾ | All Records, All Ticks Log, Machine Wise, Date Wise, Operator Wise, NOK / Defects, Photo Evidence, Breakdown / PM Record. Global date filter (Today, Week, Month, All, Range); export CSV / Excel. | All |
| Approvals ▾ | Approval Inbox (Pending, Approved, Sent back, All; bulk approve; approve or send back with a remark); My Submissions (resubmit) | Manager & admin / operator |
| Admin Settings | Users & access (employee ID, designation, department, shift, engineer, approver, status, sheet mapping); shift timings; departments & their sheets | Admin |

**Parts of every entry form:**
- user bar (name, shift, department, engineer, authorised by, date);
- show/hide options and "how to fill" steps;
- category and sheet pickers;
- detail tiles;
- measured values picked from the standard range, with Above/Below standard requiring the value, a reason and remarks;
- ✓/✗ (or OK/NG) per point, with a mandatory reason for every ✗;
- remarks, optional photos, the entry summary panel, a sticky submit bar on tablets, and recently filled records.

### Rules (enforced on the server)

**Who can submit what:**
- An operator logs only sheets mapped to them, only on their assigned shift, and grid sheets only for today.
- No date in the future.

**Grid sheets:**
- Every check point is answered; optional (engineering, E1) sections allow "not checked".
- Every ✗ has a reason; "Other" also needs details.
- Readings, at most 10 per entry:
  - in standard, or Above / Below standard;
  - out-of-standard readings need the actual value (on the correct side of the limit), a reason and remarks.
- Engineer name is required when any engineering point is checked.
- Checked By, E1 Sign or Line Incharge are required as each sheet defines.

**Slider, Breakdown, Waste:**
- Slider: every point is confirmed by the operator and the line incharge.
- Breakdown: at least one problem category. The type is derived from minutes lost: Minor < 15, Medium 15–45, Major > 45.
- Waste: quantities ≥ 0.

**Approval:**
- Submitted → pending with the operator's approver (profile, else the department head).
- The approver (or an admin) approves, or sends back with a remark.
- The operator resubmits.
- Nobody decides their own sheet. Every step is in the history and the audit log.

### Devices

10–11" Lenovo Android tablets (portrait and landscape), laptops and desktop browsers:
- touch targets ≥ 44 px, 16 px inputs;
- the menu becomes a drawer ≤ 1100 px, with a bottom tab bar on phones;
- a sticky submit bar on entry forms;
- monthly sheets scale to the screen and print on A4 landscape.

## 2. Database design (schema `checksheets`)

```mermaid
erDiagram
    categories ||--o{ templates : groups
    templates ||--o{ template_versions : "revised as"
    template_versions ||--o| template_specs : measures
    template_versions ||--o{ template_sections : has
    template_sections ||--o{ template_points : has
    template_versions ||--o{ template_fields : "extra fields"
    template_versions ||--o{ template_notes : notes
    template_versions ||--o{ template_signoff_roles : "sign boxes"
    departments ||--o{ department_templates : uses
    templates ||--o{ department_templates : in
    departments ||--o{ user_profiles : employs
    user_profiles ||--o{ user_templates : "mapped sheets"
    templates ||--o{ submissions : "filled as"
    template_versions ||--o{ submissions : "filled on"
    submissions ||--o{ submission_field_values : "field answers"
    machines ||--o{ submissions : on
    departments ||--o{ submissions : of
    submissions ||--o{ submission_responses : answers
    submissions ||--o{ submission_readings : readings
    submissions ||--o{ submission_photos : photos
    submissions ||--o{ submission_history : history
    submissions ||--o| slider_details : slider
    submissions ||--o| breakdown_details : breakdown
    breakdown_details ||--o{ breakdown_problems : categories
    breakdown_categories ||--o{ breakdown_problems : is
    submissions ||--o{ waste_quantities : waste
    waste_categories ||--o{ waste_quantities : is
    templates ||--o{ monthly_signoffs : "signed"
```

**Global masters (controlled documents):**

| Table | Holds |
|---|---|
| `categories` | QUALITY, ATTRIBUTE, INSPECTION, BREAKDOWN, WASTE (menu groups, icons, order) |
| `templates` | One row per form, its stable identity: key (`ivaf05`), category, form kind (`grid`, `five_s`, `slider`, `breakdown`, `waste`), menu order, active. Departments and users are mapped to the form. |
| `template_versions` | One row per revision of a form: version no., status (draft / published / retired, at most one published per form), doc code, w.e.f., title, name, the layout flags of the approved portal (shift-based, symbol mode, checked-by, production, E1 sign, line incharge, item row, separate M/C No., …), print layout (`paper:<key>` for the 20 approved paper forms, `standard` for designed forms), change note, who created and published it. A published version is never edited. |
| `template_specs` | Measured characteristic of a version: nominal, + / − tolerance, scale min/max, step, unit. Min and max are derived. |
| `template_fields` | Extra header / footer fields of a version (Lot No., Die No., temperature …): key (stable across versions), label, type (text, number, date, time, select, person, machine, item), required, choices, unit, limits |
| `template_sections`, `template_points` | Sections (operators, engineering, E1 & above, 5S areas, slider points) and their points: frequency (daily / weekly / monthly), check or number with limits, second-language name |
| `template_notes`, `template_signoff_roles` | The printed notes and monthly sign-off boxes |
| `reasons` | ✗ reasons (`nok`) and out-of-standard reasons (`oos`); "Other" needs details |
| `waste_categories`, `breakdown_categories` | The ten waste columns with responsibility; S/P/H/E/M/O |

**Plant masters:**

| Table | Holds |
|---|---|
| `departments` | Code, name, head (default approver), default engineer |
| `department_templates` | Sheets used by the department |
| `shifts` | A, B, C with start/end times and symbols √ ○ △ |
| `machines` | M/C type, M/C Sr. No., type (CLOSE DEVELOP / OPEN DEVELOP / MODULE); code shown as "F4100801-M / 67" |
| `items` | 3VS … 08VS C/O/M |
| `user_profiles` | Per portal user: employee ID, designation, department, shift (null = General), engineer, approver, "all department sheets", receives emails |
| `user_templates` | Operator sheet mapping |
| `notification_settings` | Per plant: which emails are sent (submitted / resubmitted → approver, sent back → operator, approved → operator), daily reminder on/off, after how many hours, at what time, last day sent |

**Transactions:**

| Table | Holds |
|---|---|
| `submissions` | One filled form. Record no. (sequence, shown CS-000123), plant, department, form and the exact version it was filled on, kind, date, shift, item, machine (id and text as written), M/C No., checked by, engineer, E1 sign, line incharge, production, remarks, submitted by, approver (id and name), status, decision (by, at, remark), row version |
| `submission_responses` | One answer per point (two on the slider: operator and line incharge). Point id, and section and point name as written, frequency, type, result (ok / nok / na), value, remark, reason, details. |
| `submission_readings` | Samples: value, status (ok / above / below), reason, remarks |
| `submission_photos` | Stored files of the portal's secure upload service. Images only, checked by content. |
| `submission_history` | Submitted, approved, sent back, resubmitted: who, when, remark |
| `slider_details`, `breakdown_details`, `breakdown_problems`, `waste_quantities` | Kind-specific values |
| `submission_field_values` | Answers to the version's extra fields; key and label kept as they were when filled; numbers also stored as numbers for reports |
| `monthly_signoffs` | Per sheet, month and subject (machine, or item on the waste record): role box, name, date, who entered it |

**Platform table used by the module:** `platform.email_outbox`. Every email any module sends: recipients, subject, HTML and text body, module, kind, record, status (queued / sending / sent / failed), attempts, next attempt, last error. A background sender in the API sends it through SMTP (or writes `.eml` files in development). It retries with growing delays (1, 5, 15, 60, 240 min) and is safe with several servers. The rows stay as the email log.

**Designed for hundreds of forms:**
- Forms are rows, not tables. A new form is new rows in `templates` / `template_versions` / sections / points / fields, made in Admin Settings ▸ Forms (permission `checksheets.forms.manage`). It needs no code, migration or deployment.
- Every record points to the version it was filled on, and copies point names, section titles and field labels. When a form is revised, old records, monthly sheets and reports still show exactly what was filled.
- Data entry, approvals, emails and reports work from the definition, so a designed form gets all of them. It prints on the standard layout generated from its definition; the 20 approved forms keep their exact paper layouts.
- Slider change, machine breakdown and daily waste are registers with their own fields and reports. They keep their dedicated tables and cannot be created from the builder.

**Design notes:**
- **Names stay as written.** Names on a sheet (checked by, engineer …) are stored as text, and point names are copied into each answer, so a sheet prints the same years later even after a master changes.
- **Seeding.** All 20 forms (as published version 1, sharing the form's id) and the global masters are added at start-up when missing, and never overwrite later edits. Plant masters (VS Assembly, shifts, the 33-machine master, items) are added for plants listed in `CheckSheets:SeedPlants`.
- **Scope.**
  - Reads go through the `sheets.view` data scope: the plant, plus optional department or own rules.
  - Approvals go through the approver rule.
  - Operators see only sheets mapped to them.
- **Paper forms.** The printed layouts (vector drawings of the 20 paper forms and the box coordinates) are static design assets in the web module. They are loaded only when a monthly sheet is opened.

## 3. Delivery phases on branch `checksheets`

| Phase | Content | Status |
|---|---|---|
| 1 | Database design, migration, seeding of the 20 forms and masters; API for bootstrap, submissions (all five kinds), photos, approvals, sign-offs, admin settings; tests | **Done** |
| 2 | Web: the approved shell (top menu, drawer, bottom tabs), Data Entry for every form kind, Approvals and My Submissions, record dialog with history and photos | **Done** |
| 2b | Form versions, extra fields and the form builder's API; email notifications (platform outbox, approver / operator emails, daily reminder, settings, test email, log); email links open the record | **Done** |
| 3 | Monthly sheets on the original paper forms (print / PDF) and on the standard layout for designed forms, digital view, sign-off | **Done** |
| 4 | Dashboard, Analytical View, the 8 reports, CSV / Excel export | **Done** |
| 5 | Admin Settings screens (users, departments, shifts, machines, notifications and email log, form builder); merge to `develop`, then `main` | **Done** — review on a real 10–11" Lenovo tablet still to do |

**Email configuration (server):** section `Email` in appsettings: `Mode` (Disabled / Smtp / Pickup), `PortalBaseUrl` (for links), `FromAddress`, `FromName`, `Smtp:Host`, `Smtp:Port`, `Smtp:Security` (StartTls / SslOnConnect / None), `Smtp:UserName`. The SMTP password goes in the protected secrets file as `Email:Smtp:Password`. Until the customer's mail server details are set, emails wait in the outbox and are sent once email is switched on.


## 4. Where the build follows the approved prototype, and where it deliberately does not

The approved HTML was used as the reference for screens, flow and behaviour. Nothing was copied that would lower the
security of the portal:

| Prototype | In the portal | Why |
|---|---|---|
| Pages built as HTML strings (`innerHTML`) | React components; values are rendered as text. The fixed labels of the paper-form drawings pass a strict whitelist (span, b, small, br). | No HTML injection (XSS) from user data |
| Scripts from CDNs (SheetJS, html2canvas, jsPDF) | None. Excel is built on the server (ClosedXML) with formula-injection protection; CSV in the browser; PDF through the browser's print window ("Save as PDF", A4 landscape) | The portal's Content-Security-Policy allows only its own scripts; the CDN SheetJS version has known vulnerabilities |
| Data in the browser (session storage, "Backup") | PostgreSQL, server-side validation of every rule, audit log, approval guard | Real saving, one source of truth |
| Users and passwords created in Admin Settings | Logins, passwords and roles in the portal's user administration (password policy, lockout, sessions); Check Sheets Admin Settings keeps shift, department, approver, sheet mapping and email opt-out | One identity system for every module |
| Photos mandatory (before V12) | Optional, as V12; compressed in the browser, checked by content on the server | As approved |

**Test data in development:** the development seed creates `checks.user` (operator), `checks.manager` (manager) and `checks.admin`
(admin, also form designer). Emails are written as `.eml` files in development (`Email:Mode = Pickup`).
