# org.secc.Communication

> SMS/keyword administration, communication-list tooling, schedule-reminder jobs, and a Twilio message-history sync for Southeast's messaging.

## Overview

This plugin bundles Southeast's messaging extensions: admin blocks for managing Twilio-backed
phone numbers and their keywords (via an external SECC Messaging API), self-service and staff
communication-list tooling, a job that builds reminder communications ahead of a schedule, and a
job/block that pulls Twilio SMS delivery history into a local `TwilioHistory` table for reporting.
It talks to a SECC-hosted Messaging API (REST) for phone/keyword data and directly to Twilio for
message history.

## Project Info

- **Project file:** `org.secc.Communication.csproj`
- **Root namespace:** `org.secc.Communication`
- **Target framework:** .NET Framework 4.7.2
- **Deploys to:** `RockWeb/bin/` (assembly) and `RockWeb/Plugins/org_secc/` (block `.ascx` markup)
- **Cross-plugin dependency:** `org.secc.DevLib` (`SettingsComponent` infrastructure)

## Project Layout

```
/Components/        MessagingServiceSettings — DevLib SettingsComponent (API url/key, SMS defined type, approver roles)
/Data/              CommunicationDataContext + generic CommunicationDataService<T>
/Messaging/         MessagingClient DTOs (Keyword, MessagingPhoneNumber, MessagingPerson, ...) + reorder item
/Model/             TwilioHistory entity + TwilioHistoryService (maps Twilio MessageResource -> entity)
/Jobs/              SendScheduleReminder, SyncTwilioHistory (SycnTwilioHistory) Quartz jobs
/Twilio/            TwilioDownloader — pulls Twilio MessageResource records via the SDK
/Migrations/        Rock plugin migrations (TwilioHistory table + indexes)
/org_secc/Communication/   UI blocks (.ascx + .ascx.cs)
MessagingClient.cs  REST client for the external SECC Messaging API
SECCMessagingSettings.cs   Plain settings POCO returned by the settings component
```

## Components

### Blocks

Category in Rock: **SECC > Communication**.

| Block | Purpose | Key settings |
|-------|---------|--------------|
| Communication List Wizard | Build a communication targeted at a public communication-list group. The list's grid-column member attributes become filters. A Campus or Campuses attribute gets a multi-campus picker; selected campuses are matched against that attribute's own values by its `AttributeId` (not by its key, since other groups reuse the `Campus` key) as a whole GUID in the stored comma-separated value. The matching member IDs stay a subquery of the group-member query rather than a list loaded into memory (see Making Changes). | (none) |
| Manage Communication Lists | Let users manage their communication-list subscriptions; can confirm via SMS keyword. On each list panel whose effective medium is Text Message, renders the mobile-number input, then an unchecked SMS consent checkbox (`SmsDisclosure.ConsentText()`), then the carrier-required disclosures (`SmsDisclosure.Html()`), then Subscribe. The `Subscribe/{keyword}` deep-link panel has no mobile-number input (the number on file is used), so there the checkbox and disclosures sit directly above Subscribe. Both paths gate on the same effective medium, so on a list carrying both Email and Text Message a person whose preference resolves to Email is not asked to consent to texts. The checkbox is a hard gate: an SMS subscribe is refused while it is unticked, and it fails closed if the control is missing. | `AttributeKey` (Type), `KeywordKey` (Keyword), `FromSMSNumber` (confirmation SMS from; a system phone number) |
| Messaging Phone Numbers | List active phone numbers from the SECC Messaging API. | `DetailPage` (linked page) |
| Messaging Phone Number Detail | View/edit a phone number and its keywords via the Messaging API. | (none) |
| Messaging Phone Number Keywords | List/manage keywords for a phone number. The status filter includes Pending Approval, but no approval workflow is driven from this block. Phrases to Match use a `ValueList`; on save the block trims each phrase, drops blank rows and exact duplicates, and rejects the save server-side if no phrase remains. If the Messaging API fails to return a keyword when opening or saving (deleted keyword, error status, or unreadable response), the block shows an error instead of falling back to a blank form (which would have created a duplicate on save). Phrases cannot be drag-reordered (order is not used by anything in the plugin). Phrases are HTML-encoded when shown in the grid. | `ShowFilter` (bool, default true), `EnforceResponseLimit` (bool, default true) |
| Sync Twilio History | Manually trigger a Twilio history sync for a date range. | (none) |

The Messaging blocks call `MessagingClient`, which reads its base URL and function key from the
**SECC Messaging Settings** component.

### Jobs

| Job (class) | Purpose | Key settings |
|-------------|---------|--------------|
| `SendScheduleReminder` (DisplayName **SECC \| Send Schedule Reminders**) | A configured number of days before a schedule's occurrence, create Approved Email and/or SMS communications from a `SystemCommunication` template to everyone in a dataview. | `Schedule`, `CommunicationTemplate`, `DistributionDataview` (Person dataview), `DaysBeforeToSend` (default 1), `SendTime` (default `08:00 am`), `CommunicationMethod` (Email/SMS check-list; empty = all) |
| `SycnTwilioHistory` (no `[DisplayName]` — registered under the class name) | Loop back `DaysBack` days (default 2) and upsert each day's Twilio messages into `TwilioHistory`. | `DaysBack` (default 2) |

### Settings Component

`MessagingServiceSettings` (exported as a DevLib `SettingsComponent`, display name **SECC Messaging
Settings**) holds the integration config consumed by `MessagingClient`.

| Setting | Type | Notes |
|---------|------|-------|
| **MessagingApiUrl** | url (required) | Base URL of the SECC Messaging API. |
| **MessagingApiKey** | encrypted text (required) | Function key; decrypted before use. |
| **SMSDefinedType** | defined type | "Twilio SMS Phone Numbers" defined type (default Guid = `COMMUNICATION_SMS_FROM`). |
| **KeywordApproverRoles** | group list | Security roles allowed to approve keyword updates. |

### Migrations-driven data

`TwilioHistory` (`_org_secc_Communication_TwilioHistory`) stores synced Twilio messages: `SID`,
`Body`, `DateCreated`/`DateSent`, `Direction`, `To`/`From`, `Status`, `Price`, `NumberOfSegments`.
`Direction` and `Status` are persisted as a local enum mapping (see `TwilioHistoryService`) so the
Twilio SDK enums aren't needed to read the data.

## Dependencies & Integrations

- **Rock:** `RockContext`, Rock job framework (Quartz `IJob`), `CommunicationService` /
  `SystemCommunicationService`, `ScheduleService`, `DataViewService`, the block/UI framework, and
  the Twilio `TransportComponent` (read for the account SID/token).
- **Third-party:** Twilio .NET SDK (`MessageResource.Read`), RestSharp (Messaging API calls),
  Newtonsoft.Json.
- **External service:** SECC Messaging API (REST) for phone-number and keyword CRUD/reorder.
- **Cross-plugin:** [org.secc.DevLib](../org.secc.DevLib/README.md) (`SettingsComponent`).

## Migrations

- `001_Init` — creates `_org_secc_Communication_TwilioHistory` (PK, person-alias FKs, Guid index).
- `002_Index` — adds non-unique indexes on `SID` and `DateCreated`.

## Observations

*Noticed while documenting — not a full audit.*

- **Improvement:** The job class is misspelled `SycnTwilioHistory` (typo for "Sync") — renaming the
  class would break the existing scheduled-job registration in the database, so review before
  changing.
- **Improvement:** `SendScheduleReminder.Execute` opens one `RockContext` and then
  `CreateCommunications` opens a second, and `TwilioDownloader.SyncItems` opens a fresh
  `RockContext` per message inside its loop (`MessagingClient` likewise news up a `RestClient` per
  call). Fine for jobs/one-offs but wasteful at scale.

## Making Changes

- To change phone/keyword admin behavior, edit the matching `*.ascx.cs` under
  `org_secc/Communication/`; remote calls go through `MessagingClient.cs`. To change which API it
  hits, update the **SECC Messaging Settings** component, not code.
- Reminder-communication logic lives in `Jobs/SendScheduleReminder.cs`; Twilio history sync lives
  in `Jobs/SyncTwilioHistory.cs` + `Twilio/TwilioDownloader.cs`.
- New columns on `TwilioHistory` need a matching property in `Model/TwilioHistory.cs` and a new
  numbered migration under `/Migrations/` (don't hand-edit migrations that have already run).
- In the Communication List Wizard's campus filter, keep the matching member IDs as an
  `IQueryable` subquery — don't add `.ToList()` before `matchingEntityIds.Contains( gm.Id )`. A
  materialized list reaches SQL Server as a literal `IN (...)` with one constant per ID; on a large
  list (with the filter then keyed on attribute key across every group) that failed on PROD with
  "The query processor ran out of internal resources and could not produce a query plan"
  (Freshservice #17066).
- Related: [org.secc.Workflow](../org.secc.Workflow/README.md) (the `SMS Send` workflow action and
  Twilio Lookup action).
- The SMS consent and disclosure text is a carrier-compliance requirement (Twilio audit of
  short code 733733, ticket #28958126). Both live in one place — the public static
  `SmsDisclosure.ConsentText()`, `SmsDisclosure.OneTimeConsentText()` (single sends such as an event pass) and `SmsDisclosure.Html()` helpers in `SmsDisclosure.cs`
  (compiled into `org.secc.Communication.dll`) — and are called by Manage Communication Lists
  and by `RequestEventPass` in org.secc.Event. Edit the wording only there, and only after
  re-checking the CTA template filed with the carrier. The terms/privacy URLs are hardcoded on
  purpose — they are the links filed with the carrier — so don't swap them for CMS-driven
  values without re-filing.
- The consent checkbox must never ship pre-checked and must keep blocking the subscribe. That
  combination *is* the opt-in record — there is no separate consent audit table — so weakening
  either half silently removes the proof the carrier asked for.
- **The pages behind those two links are not ours, and each exists twice.** `se.church/terms` and
  `se.church/privacy-policy` are **Webflow** pages owned by the web/comms team; near-identical
  copies also live in Rock at `/terms` (page 1166, block 2274) and `/privacy-policy` (page 1165,
  block 2273). The **Webflow** URLs are the ones filed with the carrier, so don't "fix" the links
  to point at the Rock copies we can edit — that silently breaks the filing. Their *content* is
  carrier-mandated too (the terms page must carry the short code, message frequency, rates,
  STOP/HELP, the support contact from the HELP response, and a carrier-liability line; the privacy
  policy must state that personal information is not shared with third parties for marketing).
  Changing either page is a compliance change, not a copy edit.

_Last updated: 2026-12-23_
