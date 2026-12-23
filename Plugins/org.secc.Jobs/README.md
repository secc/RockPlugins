# org.secc.Jobs

> A grab-bag of Southeast's custom Rock scheduled jobs (Quartz `IJob`s) for data maintenance, attendance, communications, and one-off migrations.

## Overview

This plugin is Southeast's collection of custom Rock **scheduled jobs**. Each class implements
Quartz's `IJob` and is wired up as a Rock Job (Admin > System Settings > Jobs), configured entirely
through Rock job attributes — no code change is needed to schedule or re-point one. The jobs span
ongoing maintenance (closing workflows, syncing attendance, cleaning phone numbers) and targeted
one-time data fixes (pickleball-credit migration, facilities-team relocation). It also ships three EF
plugin migrations that stand up supporting data and two tables.

## Project Info

- **Project file:** `org.secc.Jobs.csproj`
- **Root namespace:** `org.secc.Jobs`
- **Target framework:** .NET Framework 4.7.2
- **Deploys to:** `RockWeb/bin/` (assembly + `.pdb`, via the PostBuildEvent `xcopy`)
- **Cross-plugin dependency:** [org.secc.FamilyCheckin](../org.secc.FamilyCheckin/README.md)

## Project Layout

```
/ (root)        Most jobs — workflow, communication, attendance, person/device maintenance
/Event/         Event-area jobs: camp-placement import, event check-in relationships, GivesBack
/Rock13/        Jobs targeting Rock v13 behavior (phone-number type cleanup)
/Migrations/    Rock plugin migrations (group-type roles, camp-import and communication-override tables)
```

## Components

### Jobs

Each is a Quartz `IJob`; most carry `[DisallowConcurrentExecution]`. Configuration is per-job via
Rock job attributes (read from the `JobDataMap`).

| Job (class) | Purpose | Key settings |
|-------------|---------|--------------|
| `CloseDeseasedPastoralWorkflows` | Close Active pastoral-care workflows whose person is marked deceased (see [below](#closedeseasedpastoralworkflows)). | Hospital Admission / Nursing Home Resident / Homebound Person workflow types |
| `CompleteWorkflows` | Bulk-close workflows of the selected type(s) past an expiration age. | Workflow Types, Close Status, Expiration Age, Expiration Calc Last Used |
| `DisableCommunicationsForInactivePeople` | Turn off email/SMS for inactive people; save original prefs to `_org_secc_Jobs_InactiveCommunicationOverride`. | Lookback Days, Dry Run |
| `RestoreCommunicationsForReactivatedPeople` | Restore email/SMS prefs for re-activated people from the saved prefs. | Dry Run |
| `EasterChildrensAttendance` | Pull Easter SEKids vs. worship-service attendance analytics. | Easter Sunday Date, SE!Kids / Worship Schedule Categories, Command Timeout |
| `SendAttendanceReminderForCheckIns` | Rock's legacy group-type attendance reminder, except kiosk check-ins a leader has not confirmed do not count as attendance entered (see [below](#sendattendancereminderforcheckins)). | Group Type, System Communication, Send Reminders, Send Using, Campuses, Parent Group |
| `SetFirstAttendanceDate` | Backfill each person's first-attendance date (batched SQL). | Command Timeout, Take |
| `StoreAttendanceFromInteraction` | Convert WiFi-presence interactions into attendance records. | Interaction Channel, Component Campus Mapping, Operation, Group Type, Date Range |
| `GroupLeaderMedicationNotifications` | Notify small-group leaders of campers with medications. | Parent Group, Communication List, Medication Checkin Days, Communication Template |
| `RemoveDevicesFromPersons` | Remove personal devices for people in a DataView. | DataView (Person) |
| `FrontPorchDeviceRemoval` | Delete stale personal devices via the Front Porch external API. | Date Range |
| `PushPayDownloadCheckNumbers` | Backfill check numbers on PushPay check transactions via the PushPay API. | Transaction Source, Currency Type, Check Number Attribute, Date Range |
| `MigratePickleballCredits` | One-off: migrate pickleball session credits to a Group Fitness group. | Pickleball / Group Fitness groups + attribute keys, Note Type |
| `UpdateFacilitiesTeamLocation` | One-off: migrate facilities staff & requisitions to a central support location. | Central Support Location, Facilities Ministry Area, Location / Ministry Area attribute keys |
| `Event.AddEventCanCheckinRelationships` | Create "Event Can/Allow Checkin" known-relationships for a registration template. | Registration Template, Expiration Date Time |
| `RemoveEventCanCheckinRelationships` | Remove the "Event Can/Allow Checkin" relationships. | (none) |
| `Event.CopyCommunityGivesBackSchools` | Copy Community Gives Back school records into a new campaign. | Destination Campaign Name, Source Campaign, Copy Inactive Schools |
| `Event.CampPlacementImportBackgroundJob` | Background runner for a camp-placement CSV import (driven by a `RunId`). | RunId (passed via JobDataMap, not a job attribute) |
| `Rock13.PhoneNumberCleanup` | Clean up duplicate phone-number types (Rock v13). **Note: not in the `.csproj` `<Compile>` list, so it is not currently built.** | (none) |

### Inactive communication preferences

The disable job saves the current email preference and SMS flags for inactive people. The restore
job applies them once the person is active again, only to phone numbers still on their record.
Both jobs filter by saved person Id in SQL, recheck eligibility before changing a person and save
the preferences and snapshot together. A cancelled save leaves both unchanged and is reported
separately. An invalid saved email preference leaves the snapshot in place and raises a job warning.
See [the deployment and rollback steps](../../Tools/ROCK-9642/README.md) before upgrading.

### SendAttendanceReminderForCheckIns

ROCK-9556. A copy of Rock's `Rock.Jobs.SendAttendanceReminder` (Rock 1.16.12.1) with one change.
Rock skips a group's reminder when its occurrence has any attendee. Next Gen check-in with Enable
Presence saves each kiosk tap as an attendee with a check-in session and no present time, so one
kiosk tap used to stop the leader's reminder before the leader took attendance.

This job counts an occurrence as entered when it is marked did not meet, or it has an attendee that
is not an unconfirmed kiosk check-in (no check-in session, or a present time). Records a leader adds
in Group Manager or the Group App, and legacy SECC kiosk records, have no check-in session and count
as before. A Group App confirm stamps the present time on a Next Gen kiosk check-in, so it counts.
Confirming a kiosk check-in in the Group Tracker, or ticking one that sits on the group's own
occurrence in Group Manager, only sets `DidAttend` and leaves no present time, so that leader still
gets the reminder.
Like Rock's job, it only looks at occurrences that have a schedule, so the Group App saves a
leader-added record on the group's own schedule when the app sends none.

The settings and their keys match Rock's job. Moving a job to this class (Jobs, edit the job, change
Job Type) shows the settings empty again, so re-enter them. It is meant for the HSM and MSM Group
Attendance Reminder jobs on PROD, which run Rock's job until they are moved to this class after
deploy. Tests live in `org.secc.Jobs.Tests`.

### CloseDeseasedPastoralWorkflows

- **Selection:** Active, not-yet-completed workflows of the three configured types whose `PersonToVisit` /
  `HomeboundPerson` attribute points to a person with `IsDeceased` set.
- **Closing:** each workflow is re-fetched and saved in its own `RockContext`, after re-checking it is still
  Active and not completed. Its open activities are marked complete (already-completed activities keep their
  original completion times), then the workflow is set to `Completed`. A failed save is written to the
  Exception Log and the job keeps going, finishing as a warning. A save cancelled by a workflow trigger is
  not counted as closed.
- **Audit:** every workflow the job closes gets the WorkflowLog entry
  `Closed by CloseDeseasedPastoralWorkflows: person is deceased.`, even when the workflow type's logging
  level is None. The job result lists the closed workflow Ids.
- **Reopened workflows:** a workflow that already has that log entry was closed by this job and then reopened
  by staff (the PastoralCare list blocks' **Reopen** button), so the job leaves it open. A workflow reopened
  before the job ever closed it is closed once.
- **First run after the 2026-10 fix:** before then the job reported closures but never saved them, so the
  first run completes the whole backlog of qualifying workflows, not just recent ones. Count them before the
  first scheduled run if the size matters.

### Migrations-driven data

| Migration | Installs |
|-----------|----------|
| `001_EventRelationshipRoles` | "Event Can Checkin" / "Event Allow Checkin By" roles on the Known Relationships group type. |
| `002_CampPlacementImportRun` | `_org_secc_CampPlacementImportRun` table tracking camp-import run status/progress. |
| `003_InactiveCommunicationOverrides` | `_org_secc_Jobs_InactiveCommunicationOverride` table holding inactive people's original email/SMS preferences, filled from the old "Inactive Person Communication Overrides" Defined Type. |

## Dependencies & Integrations

- **Rock:** Quartz job framework (`IJob`, `JobDataMap`), `RockContext` and Rock services, workflow
  engine, defined types/values, attribute framework, plugin migrations (`Rock.Plugin`).
- **Cross-plugin:** [org.secc.FamilyCheckin](../org.secc.FamilyCheckin/README.md) — `StoreAttendanceFromInteraction`
  uses `org.secc.FamilyCheckin.Utilities`.
- **Third-party APIs:** PushPay (the account's `ApiUrl`, default `api.pushpay.com`; OAuth token obtained reflectively from
  `com.pushpay.RockRMS.dll`), Front Porch device API (host + token from Global Attributes).
- **Other:** Newtonsoft.Json (snapshot serialization), Ical.Net / NodaTime (transitive).

## Migrations

Ships Rock plugin migrations under `/Migrations/`:

- `001_EventRelationshipRoles` — adds the event check-in known-relationship roles (`MigrationNumber 1`).
- `002_CampPlacementImportRun` — creates the camp-placement import tracking table (`MigrationNumber 2`).
- `003_InactiveCommunicationOverrides` — creates the communication-override table and copies the old Defined
  Values into it (`MigrationNumber 3`). Deploy steps, cleanup and rollback: `Tools/ROCK-9642/README.md`.

## Observations

*Noticed while documenting — not a full audit.*

- **Improvement:** Two files are present on disk but **not referenced in the `.csproj`** `<Compile>`
  list, so they never compile or run: `Migrations/AddOtherPhoneTypes.cs` and `Rock13/PhoneNumberCleanup.cs`.
  `AddOtherPhoneTypes` also declares `[MigrationNumber(1, "1.13.0")]`, which would collide with
  `001_EventRelationshipRoles` (also number 1) if it were ever included. Worth wiring up, removing, or
  renumbering as appropriate.
- **Improvement:** `PushPayDownloadCheckNumbers` loads `com.pushpay.RockRMS.dll` via reflection at
  runtime (`Assembly.LoadFrom` + `GetMethod("GetAccessToken")`). This is a brittle, hard-to-detect
  coupling — a rename in that plugin breaks this job only at runtime. Since ROCK-9037 the Result
  reports updated / pending / not found / errors (by status), the job ends as Warning when anything
  failed, and calls that throw (timeouts, connection or database errors) are logged to the
  Exception List; HTTP error statuses are counted in the Result instead. A check number that
  can't be saved is logged too and counted as a `SaveFailed` error; five in a row stop the run.
- **Improvement:** `AssemblyInfo.cs` still carries the default scaffolded company/copyright
  (`"Microsoft"`, `"Copyright © Microsoft 2017"`) rather than Southeast Christian Church.

## Making Changes

- To add a job, drop a new `IJob` class in the matching folder (root, `Event/`, or `Rock13/`),
  decorate it with `[DisplayName]`/`[Description]` and its Rock `*Field` attributes, then register
  it as a Rock Job in the admin UI; follow an existing sibling as a template.
- Most jobs read their config from `context.JobDetail.JobDataMap` — keep the attribute `Key` and the
  `GetString(...)` lookup in sync.
- New supporting data (roles, tables, defined values) belongs in a new numbered migration under
  `/Migrations/` — don't hand-edit migrations that have already run.
- Related: the pastoral workflows closed by `CloseDeseasedPastoralWorkflows` are installed by
  [org.secc.PastoralCare](../org.secc.PastoralCare/README.md); attendance utilities live in
  [org.secc.FamilyCheckin](../org.secc.FamilyCheckin/README.md).

Last updated: 2026-12-23
