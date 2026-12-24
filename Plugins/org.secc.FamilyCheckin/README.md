# org.secc.FamilyCheckin

> Southeast's custom check-in stack — kiosk/kiosk-type models, a library of check-in workflow actions, a cached check-in state layer, mobile/touchless check-in, and the consent and quick-check-in UI blocks.

## Overview

FamilyCheckin replaces and extends Rock's stock check-in for Southeast's children's and event
ministries. It ships its own **Kiosk** and **KioskType** entities (so a physical device's
configuration, theme, label printer, and grace window live in plugin tables), ~25 custom check-in
**workflow actions** that override Rock's load/filter/save pipeline, a custom cache layer that
keeps check-in state and mobile reservations hot, a **MobileCheckinRecord** entity for phone/SMS
reservations, and the kiosk-facing UI blocks (quick check-in, quick search, medical consent,
pre-registration, mobile start). Used by check-in staff and parents at kiosks and on phones.

## Project Info

- **Project file:** `org.secc.FamilyCheckin.csproj`
- **Root namespace:** `org.secc.FamilyCheckin`
- **Target framework:** .NET Framework 4.7.2
- **Deploys to:** `RockWeb/bin/` (assembly), `RockWeb/Plugins/org_secc/` (block `.ascx` markup),
  `RockWeb/Themes/` (check-in themes), and `RockWeb/Scripts/CheckinClient/` (`ZebraPrint.js`)
- **Cross-plugin dependency:** [org.secc.DevLib](../org.secc.DevLib/README.md)

## Project Layout

```
/Model/          Kiosk, CheckinKioskType, MobileCheckinRecord entities + services (EF, custom tables)
/Data/           FamilyCheckinContext — plugin EF DbContext (NullDatabaseInitializer; uses RockContext db)
/Cache/          CheckinCache<T> + KioskType/MobileCheckinRecord/Attendance/Occurrence caches;
                 CheckinKeyList maintains each cache type's key list
/Workflows/      ~25 custom CheckInActionComponent actions (load, filter, save, reserve, labels)
/Rest/           FamilyCheckinController + session-enabled route/controller handlers
/Jobs/           Quartz IJob — expire mobile reservations, reset disabled group-location-schedules
/FieldTypes/     CheckinGroupFieldType (single/multi check-in group picker)
/Attribute/      CheckinGroupFieldAttribute (block-attribute helper for the above)
/UI/ /Controls/  CheckinGroupPicker control, archiving-aware group row
/Utilities/      CheckinLabelGen, LabelPrinter, KioskDeviceHelpers, Constants
/Exceptions/     CheckInStateLost
/org_secc/FamilyCheckin/   UI blocks (.ascx + .ascx.cs)
/Themes/         SE Kids + SEKids2020 (+ Shine / Students) check-in themes
/Scripts/        ZebraPrint.js (client-side label printing)
/Migrations/     Rock plugin migrations (entities, defined types, pages, attributes)
```

## Components

### Custom Models (EF entities in plugin tables)

| Entity | Table | Purpose |
|--------|-------|---------|
| `Kiosk` | `_org_secc_FamilyCheckin_Kiosk` | A check-in device: name, KioskType, IP, printer device, print-from/to override. `ISecured`, `ICategorized`. |
| `CheckinKioskType` | `_org_secc_FamilyCheckin_KioskType` | Reusable kiosk config: check-in template, campus, minutes-valid / grace minutes, theme. `ISecured`. |
| `MobileCheckinRecord` | `_org_secc_FamilyCheckin_MobileCheckinRecord` | A mobile/SMS check-in reservation, keyed by a unique `AccessKey` and `UserName`, with an expiration. |

### REST Endpoints

Registered via `FamilyCheckinController` (`IHasCustomHttpRoutes`); routed through a
session-enabled handler so check-in state persists in `HttpContext.Session`.

**Rock 16 note — case-sensitive controller registration:** Rock 16's
`RockHttpControllerSelector` copies the controller map into a case-sensitive dictionary.
The custom route's `controller` default is set to `"FamilyCheckin"` (matching the class
name exactly). A lowercase value causes the controller to fail registration in
**Security → Rest Controllers** and its auth rules get silently deleted. Request routing
itself remains case-insensitive, so the symptom is an auth-rule loss, not a 404. If you
rename the controller class, update the route default to match.

**Stable REST GUIDs** (used by Rock to track auth rules across deployments):

| Scope | GUID |
|-------|------|
| `FamilyCheckinController` (controller) | `33C6C91B-09DC-47AE-B929-DA4D7C7DC6E5` |
| `Family` action | `D6923A3F-BA89-490B-B624-97A8971432EF` |
| `KioskStatus` action | `0B70C51E-87BA-4D5C-92AD-7526E9AC6B1B` |
| `ProcessMobileCheckin` action | `AD172A95-FDCC-4066-9100-373FA6FD6F23` |

These GUIDs are pinned via `[RestControllerGuid]` / `[RestActionGuid]` attributes and
must not be changed once deployed; Rock ties per-controller auth rules to them.

| Route | Method | Auth | Purpose |
|-------|--------|------|---------|
| `api/org.secc/familycheckin/Family/{param}` | GET | Kiosk-session gated | Run the configured check-in workflow for a phone-number search and return matching families. Requires `Session["BlockGuid"]` to resolve to the **QuickSearch** kiosk block type; enforces the block's min/max phone length server-side (a leading country "1" is dropped; anything else over-length returns no results rather than being trimmed to a different number); rate-limited per session (history in session state); returns a projected result (`Caption`, `SubCaption`, `Group.Id`) rather than the full check-in graph. See ROCK-8765. |
| `api/org.secc/familycheckin/ProcessMobileCheckin/{param}` | GET | `[Authenticate, Secured]` | Process a mobile (UserLogin-search) check-in; adds the user's primary family to check-in state. Requires an authenticated caller (anonymous is always 403). Verifies the caller owns the session's `UserLogin`, using the same gate as MobileCheckinStart's `?UserName=` impersonation (`MobileCheckinAuthorization.IsImpersonationAllowed`): exempt if the caller has block **ADMINISTRATE**, or — for any *logged-in* caller — while the block's **DebugMode** attribute is on. DebugMode is a debug/load-test switch; leave it **off** outside testing or the ownership check is reduced to login-only. Load tests must supply a valid `.ROCK` auth cookie (see `Tools/LoadTests/Mobile Kiosk Tests.jmx`, `SessionCookieValue`). Note: Rock's `[Secured]` filter rejects PIN-authenticated logins (401) before the action runs. |
| `api/org.secc/familycheckin/KioskStatus/{param}` | GET | Anonymous (by design) | Report whether a kiosk type is currently open / has available locations. Returns only an `{active: bool}` boolean; kiosks are unauthenticated browsers, so this stays open. |

### Workflow Actions

Category in Rock: **SECC > Check-In**. All subclass Rock's `CheckInActionComponent`
(except `Save SMS Attendance`, which subclasses `ActionComponent`) and are MEF-exported, so they
drop into a check-in workflow with no code change.

| Action (ComponentName) | Purpose |
|------------------------|---------|
| Load All Groups / Group Types / Locations / Cacheless / Override | Custom replacements for Rock's load steps (cache-backed and override variants). |
| Custom Find Families | Family search step. |
| Load Person By PIN / Load Person By Parent's phone number | Alternate person-lookup load steps. |
| Search By PIN | PIN search step. |
| Select All People | Auto-select everyone in the family. |
| Filter Groups By Ability / Birthday / Grade (Custom) / Membership | Custom group-filter steps. |
| Sideload Groups | Add additional groups into check-in state. |
| Historical Preselect | Pre-select based on prior attendance. |
| Reserve Attendance | Create a (mobile) attendance reservation. |
| Save Attendance Custom | Save attendance. |
| Save Attendance And Remove Session | Save, then clear the mobile reservation/session. |
| Save SMS Attendance | Save attendance arriving via SMS. |
| Remove Full GroupLocationSchedules | Drop locations that are at capacity. |
| Aggregate Checkin Label / Create Event Labels / Create Medication Labels / Reprint Aggregate | Label generation and reprinting. |
| Load All Override | Group-type load override. |
| S&F Childcare Receipt / Deduct Sports Fitness Chidcare Credits | Sports & Fitness childcare receipt + credit deduction. |

### Blocks

Category in Rock: **SECC > Check-in** (medical-consent block: **SECC > Family Check In**).

| Block | Purpose |
|-------|---------|
| QuickCheckin | Helps parents check in their whole family quickly. |
| QuickSearch | Helps parents find their family quickly. |
| Mobile Check-in Start | Start page for the mobile check-in process. |
| Family Check-In Consent | Consent screen shown during check-in. |
| My Account Medical Consent | Prompts a parent for medical consent for minors in their family. |
| Childrens Pre-Registration | Pre-register families (children's-ministry oriented). |
| AutoConfigure | Auto-configures a kiosk's check-in setup. |
| Kiosk List / Kiosk Detail | Admin CRUD for `Kiosk` records. |
| Kiosk Type List / Kiosk Type Detail | Admin CRUD for `CheckinKioskType` records. |

**Mobile-reservation validation in QuickCheckin:** when a family with an active
`MobileCheckinRecord` arrives at a kiosk, the block validates the reservation against the
**persisted** Attendance → Occurrence → Group records, not `OccurrenceCache`. A reserved room can
be closed (its group-location-schedule detached) between reservation and arrival, which makes the
occurrence unresolvable in cache even though the reservation is still valid and completable — the
completion path works straight off the attendance records. By design, closing a room does **not**
cancel existing mobile reservations for it; the children's team moves those attendees manually.

**Server label printing:** `Utilities/LabelPrinter.cs` sends server-printed labels to each label's printer IP
address on port 9100, one connection per printer in the order the printers first appear, with a delay cut
(`^XB`) on all but that printer's last label so its strip is cut once. Labels with no printer address, or whose
label file isn't found, are skipped. If a printer doesn't answer within 5 seconds, or printing to it fails, the
error is written to the Exception Log (`Could not connect to the label printer at <address>.` or
`Could not print to the label printer at <address>.`) and the other printers and the check-in continue.

### Jobs

Quartz `IJob`s (both `[DisallowConcurrentExecution]`); scheduled in Rock, not self-registered.

| Job | Purpose |
|-----|---------|
| `RemoveExpiredMobileReservations` | Cancels mobile check-in records that are expired or created before today. |
| `ResetGroupLocationSchedules` | Re-enables group-location-schedules parked in the "disabled GLS" defined type. |

### Field Type

| Field type | Purpose |
|------------|---------|
| `CheckinGroupFieldType` | Picks a single or (configurably) multiple check-in groups; stores `Group.Guid`. Backed by `CheckinGroupPicker` and `CheckinGroupFieldAttribute`. |

## Dependencies & Integrations

- **Rock:** check-in engine (`CheckInState`, `CheckInActionComponent`), workflow engine,
  `RockContext`, EF `DbContext`, `RockCache` / message bus, REST (`ApiController`,
  `IHasCustomHttpRoutes`), defined types, Quartz scheduler, field-type framework.
- **Cross-plugin:** [org.secc.DevLib](../org.secc.DevLib/README.md).
- **Third-party:** EntityFramework, CacheManager.Core, Newtonsoft.Json, ASP.NET Web API; client-side
  Zebra label printing via `ZebraPrint.js`.
- **Related:** scannable check-in codes are produced by
  [org.secc.QRManager](../org.secc.QRManager/README.md).

## Migrations

Ships Rock plugin migrations that install the plugin's entities, pages, defined types, and
attributes (don't hand-edit ones that have already run):

- `001_Init` — initial Kiosk / KioskType schema.
- `002_Message`, `003_UpdateCacheTags` — messaging + cache-tag setup.
- `004_Touchless`, `007_SearchType` — touchless / search-type config.
- `005_KioskCategories`, `006_KioskNameIndex` — kiosk categorization + unique-name index.
- `008_MobileCheckinRecord`, `009_ExpirationTime`, `014_AccessKey` — mobile-reservation table,
  expiration, and access key.
- `010_AttendanceQualifiers`, `013_GroupFilterAttributes` — attendance qualifiers + group-filter attributes.
- `011_KioskTypeTheme` — kiosk-type theme.
- `012_CheckinCampusFamilyDT`, `021_DisabledGLSsDT` — campus/family + disabled-GLS defined types.
- `020_FamilyCheckinWorkflow`, `022_CheckinGroupTypes`, `027_MoveGroupTypes` — workflow + group-type data.
- `023`–`026` — Kiosk-Type / Family / Super / Mobile check-in pages.
- `030_LastMedicationCheckinAttribute`, `031_MedicalConsentKioskTypeAttributes`,
  `032_KioskTypeEntityUpdates` — medication/medical-consent attributes and kiosk-type entity updates.

## Observations

*Noticed while documenting — not a full audit.*

- **Improvement (done):** The REST `Family` and `ProcessMobileCheckin` handlers now share the
  activate-workflow / process / save-state block via the private `RunCheckinWorkflow` helper, and
  the `?UserName=` impersonation gate is shared with the MobileCheckinStart block via
  `Utilities/MobileCheckinAuthorization.cs`.

## Making Changes

- To change a check-in step (load/filter/save/label), edit the matching action in `Workflows/`;
  follow a sibling as a template and keep `[ActionCategory("SECC > Check-In")]` + the MEF export so
  Rock discovers it. The aggregate label actions live in `CreateLabelsAggregate` / `ReprintAggregate`.
- Kiosk/KioskType/MobileCheckinRecord shape changes go in `Model/` plus a new numbered migration
  under `/Migrations/`; the cache wrappers in `Cache/` must be kept in sync (see the desync checks
  in `MobileCheckinRecordCache`).
- **Cache key lists (ROCK-8772):** each `CheckinCache<T>` type keeps a list of its cached keys
  (`AllKeys`), maintained by `Cache/CheckinKeyList.cs`. The published list is a read-only snapshot:
  every change builds and publishes a new list, so callers can enumerate `AllKeys(...)` without
  copying or locking it, and must never cast it back to a mutable list. A null list means "not
  loaded"; an empty list is a valid cached result. The key factory (a DB query) runs outside the
  update lock and is throttled to one reload per 10 seconds (monotonic clock); changes made while it
  runs are replayed onto its result. `CheckinCacheConsumer` ignores messages from its own node and
  applies other nodes' adds/removes through `CheckinCache<T>.ApplyRemoteKeyChange` rather than
  dropping the list. Unit tests: `../org.secc.FamilyCheckin.Tests` (build with MSBuild, passing
  `/p:SolutionDir=` your Rock checkout, then `dotnet test` the output DLL).
- **Cache loads never overwrite newer writes (ROCK-8818):** a load reads from the DB and then
  caches what it read. `Cache/CheckinWriteGuard.cs` makes sure that copy is dropped if a live
  update (`AddOrUpdate`, `Remove`, `Clear`, or a message from another node via
  `CheckinCacheConsumer`) changed the same key after the load began. Every cache write goes
  through the guard: live writes call `RecordWrite`/`RecordClear`, and loads call
  `BeginLoad` → `AddLoaded` → `EndLoad`, taking the stamp **before** the query. Keep the cache
  writes in-memory only, because they run under the guard's lock.
- **AttendanceCache bulk load (ROCK-8818):** `AttendanceCache.All()` loads cache misses in bulk
  instead of one query per key. When at least half the keys are missing (a cold cache), it runs
  one query over today's attendance. Otherwise it queries the missing ids in chunks of 500. The
  occurrence lookup (`OccurrenceCache.CreateLookup()`) is built before the attendance query. Only
  one bulk load runs at a time (`Cache/SingleFlight.cs`): callers that arrive mid-load share its
  result, or its exception, and do not queue to repeat it. Keys with no matching attendance, and
  keys that aren't exactly `AttendanceCache:<id>`, are removed from the key list after the load.
  When every key is cached (the warm path, e.g. CheckinMonitor's per-room calls every 10 s), `All()`
  returns a list sized to the key count, which stays off the Large Object Heap up to ~10,600 keys.
  A local integration harness (fixture SQL + a localhost-only `.ashx`) lives in
  `../org.secc.FamilyCheckin.Tests/Harness/`; see its README. Never deploy it to a shared server.
- **What AttendanceCache holds (ROCK-9442):** attendance created today **and** dated today
  (`AttendanceCache.TodayFilter`). Attendance entered today for another date, such as a group leader
  recording last Sunday's small group, is left out, so it never adds to a room's count in
  CheckinMonitor (OZ), RoomScanner, QuickCheckin's room buttons or `IsFull`, and never prints a
  label. Before ROCK-9442 the cache only checked the created date, so a back-dated entry showed up
  in today's rooms. The key list, the bulk load, `Verify` and
  `OccurrenceCache.IsFull`'s database recount all use that one filter; `IsToday` is the same rule
  in memory, and unit tests check that the two agree. Change the rule there, not in a copy.
- **Labels come from check-ins only (ROCK-9442):** `CheckinLabelGen` builds a person's labels, security
  code and merge fields (including the QR `AttendanceGuid`) from their cached attendance that has a
  security code. Every check-in path sets one (kiosk, mobile, OZ and RoomScanner moves); attendance a
  leader records in Group App or a group attendance block does not. Before this, a student who
  checked in to serve on a day their MSM/HSM group attendance was recorded got an extra MSM/HSM
  Groups label. That attendance still shows in the cache (and so in CheckinMonitor) when it is
  dated today.
- **Mobile records can share attendance (ROCK-9645):** when a family cancels a mobile check-in and makes the
  same one again, Rock reuses the attendance rows, so canceled `MobileCheckinRecord`s and the active one point
  to the same attendance. `MobileCheckinRecordCache.GetByAttendanceId` returns the active record, or the newest
  if none is active. It reads the database, because a new record isn't cached until `CreateLabelsAggregate`
  runs, so call it for one attendance and not for each row of a list. Code that ends a mobile attendance must
  also clear `QualifierValueId`; otherwise a later kiosk check-in that reuses the row counts as a mobile
  reservation and RoomScanner refuses it.
- **Attendance with no person:** an attendance with no `PersonAlias` is cached as `PersonId` 0 /
  "Unnamed Person". It counts toward `OccurrenceCache.IsFull`, matching the DB row count. It is
  excluded from RoomScanner's volunteer count, because it can't count as a known adult in the room.
- Kiosk-facing UI lives in `org_secc/FamilyCheckin/*.ascx[.cs]`; visual theming lives under
  `/Themes/`.
- Related: scannable codes come from [org.secc.QRManager](../org.secc.QRManager/README.md);
  shared helpers from [org.secc.DevLib](../org.secc.DevLib/README.md).

**Last updated:** 2026-12-23