# Check Sheets module: requirements

**Status:** the module shell is ready on branch `feature/checksheets`. The features are to be specified below.

## Ready now

| Part | Where |
|---|---|
| Module in the launcher ("Check Sheets", key `checksheets`, page `/checksheets`, API `/api/checksheets`) | `src/PlantDigitalization.Modules.CheckSheets/CheckSheetsModule.cs` |
| Permissions (draft, see section 2) | `CheckSheetPermissions` in the same file |
| Data scope types: plant, section, line, own | same file |
| Own database schema `checksheets` (no tables yet) | `Data/CheckSheetsDbContext.cs` |
| API with one endpoint (`GET /overview`: your plants and what you may do) | `Endpoints/CheckSheetEndpoints.cs` |
| Web start page, loaded only for users with access | `web/src/modules/checksheets/index.tsx` |
| Development user `checks.user` (lands straight in Check Sheets) | `src/PlantDigitalization.Api/Startup/DevSeed.cs` |
| Tests: every endpoint 401/403, module boundary, launcher and landing | `tests/PlantDigitalization.Tests` |

Machine Monitoring stays as it is, as a separate module. The two modules don't share tables. If Check Sheets needs machines, from the list or a machine's status, the core publishes a small interface for it (see `docs/architecture.md` §2).

## What to decide

Answer what applies and leave the rest blank. Short answers are fine.

### 1. Who uses it
- [ ] The roles involved (for example operator, line in-charge, quality, supervisor, admin). What does each do?
- [ ] Is it per plant, per line, or per machine? Should an operator see only their own line or machines?
- [ ] Which languages? (The demo had Punjabi.)
- [ ] Which devices? (Shop-floor tablet, phone, PC, wall display.) Does it need to work offline?

### 2. Permissions (draft)

| Key | Meaning | Keep / change? |
|---|---|---|
| `checksheets.sheets.view` | See filled sheets and results in scope | |
| `checksheets.sheets.fill` | Fill the sheets that are due | |
| `checksheets.sheets.review` | Review or approve other people's sheets | |
| `checksheets.templates.manage` | Create and change templates | |
| `checksheets.reports.export` | Download reports | |

### 3. Templates (the blank sheet)
- [ ] Examples of real sheets: a photo or an Excel file of each paper sheet.
- [ ] Item types: OK/Not OK, number with limits (min/max, unit), text, choice list, photo, signature, other?
- [ ] Which items are mandatory, and what does "out of limit" trigger?
- [ ] Who may change a template? Do changes need versions, so old filled sheets keep the old version?

### 4. When sheets are due
- [ ] Frequency: per shift, every N hours, daily, weekly, at start-up or changeover, on demand?
- [ ] For what: plant, line, machine, product?
- [ ] Grace time before a sheet counts as missed or late, and who is told?

### 5. Filling
- [ ] Is a sheet filled in one go, or saved and finished later?
- [ ] Can a submitted sheet be corrected, and by whom? (Every change is audited.)
- [ ] Scanning: QR on the machine or on the sheet to open it?
- [ ] Attachments: photos of defects? (Uploads are checked by the core: type, size, no macros.)

### 6. Review and approval
- [ ] Does every sheet need a review, or only sheets with a failed item?
- [ ] How many levels (for example line in-charge, then quality)? Can a sheet be sent back with a note?
- [ ] (Built into the platform: nobody approves their own sheet, and every status change is audited.)

### 7. Follow-up on failures
- [ ] Does a failed item raise an action or ticket? Who owns it, and how is it closed?
- [ ] Does it stop the machine or line (a signal to Machine Monitoring)?

### 8. Views and reports
- [ ] Today's board: due, done, late, missed, failed, by line or machine.
- [ ] History of one sheet, machine or line; trends for measured values.
- [ ] Exports (Excel, PDF), and what goes in them.
- [ ] A Home card: what should it show?

### 9. Data and retention
- [ ] How long are filled sheets kept? Do they need to be printable for audits (customer, ISO, IATF)?
- [ ] Is existing data to be imported? (Excel or paper history?)

## Reference: the GNA demo

Branch `demo` has a simple check sheet feature that can be reused as a starting point:
- **Templates:** items of type OK/Not OK or number with limits, with a frequency (per shift or interval) and a grace time.
- **Filling** per machine; **Check Reports**; Punjabi names; **QR scanning**.

Say which parts to bring over.
