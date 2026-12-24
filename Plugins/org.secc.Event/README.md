# org.secc.Event

> Southeast's custom event/registration blocks — calendar Lava, a customized registration detail block, QR event passes, camp-placement import, and the Community Gives Back program.

Last updated: 2026-12-23

## Overview

This plugin is a collection of Rock **UI blocks** (`.ascx` user controls) covering Southeast's
public events and registration flows. It includes Lava-driven calendar/event displays, SECC's own
fork of Rock's stock `RegistrationDetail` block, QR-based "Event Pass"
generation and request, a CSV camp-placement importer for
campers or leaders, and the self-contained "Community Gives Back" school-sponsorship sub-area.
Blocks are configured through Rock block settings and used by ministry/communications staff and
public registrants.

## Project Info

- **Project file:** none — **no `.csproj`; RockWeb-compiled.** The `.ascx` controls use
  `CodeFile=` + `Inherits=`, so RockWeb compiles the code-behind at runtime; there is no built
  assembly for this plugin.
- **Root namespace:** `RockWeb.Plugins.org_secc.Event` (calendar blocks use `RockWeb.Blocks.Event`;
  Community Gives Back uses `RockWeb.Plugins.org_secc.CommunityGivesBack`)
- **Target framework:** n/a (compiled in-place by RockWeb, .NET Framework 4.7.2)
- **Deploys to:** `RockWeb/Plugins/org_secc/Event/` (`.ascx` markup + `.ascx.cs` code-behind)

## Project Layout

```
/org_secc/Event/                     Event & registration blocks (.ascx + .ascx.cs)
/org_secc/Event/CommunityGivesBack/  Community Gives Back program blocks
```

## Components

### Blocks

Category in Rock: **SECC > Event** (Community Gives Back blocks: **SECC > Community Gives Back**).

| Block (DisplayName) | Purpose | Key settings |
|---------------------|---------|--------------|
| Yearly Calendar Lava (`CalendarLava`) | Renders an event calendar (Day/Week/Month/Year) via Lava, with campus/audience filters. | Event Calendar, Default View Option, Lava Template, campus/audience filter modes, Cache Duration, Cache Tags |
| Calendar Event Item Lava (`EventItemLava`) | Renders a single calendar event item via Lava, optionally resolved by URL slug. | EventItem, Lava Template, URL Slug Attribute, Set Page Title, Event Not Found template |
| Event Redirect (`EventRedirect`) | Interprets event slugs and forwards to the right page. | Base Route (default `upcomingevents`) |
| Registration Detail (`RegistrationDetail`) | SECC fork of Rock's registration-detail block (view/manage a registration). | (stock registration-detail settings) |
| Event Pass (`EventPass`) | Displays a QR "Event Pass" for registrants of an event. | Include Registrants on Waitlist, Include Registrar's Registrations, Pass Not Found Header/Message |
| Generate Event Pass (`RequestEventPass`) | Public form that launches a workflow to request an Event Pass. Shows an unchecked SMS consent checkbox (`SmsDisclosure.OneTimeConsentText()` — an event pass is a single text, so the recurring-program wording is not used) above the carrier-required disclosures (`SmsDisclosure.Html()` — program name, short code 733733, frequency, rates, STOP/HELP, linked se.church Privacy Policy and Mobile Terms) directly beneath the Mobile Phone field, per the Twilio audit of short code 733733. The checkbox is enforced only on the Text Message delivery path. Requires `org.secc.Communication.dll` to be deployed. | Block Title, Event Pass Workflow Type, Pass Person Attribute, Contact Fields Editable |
| Family Registration List Lava (`FamilyRegistrationLava`) | Lava sidebar listing a family's children's registrations. | Lava Template, Max Results, Date Range, Limit To Owed |
| Camp Placement Import (`CampPlacementImport`) | Imports a CSV to place camp registrants into placement groups; queues a background import run. Supports both camper imports and leader imports. | Default Group Member Status, Batch Size |
| Community Gives Back Registration (`CommunityGivesBackRegistration`) | Public registration for the Community Gives Back program (launches a workflow on submit, with an acknowledgement step). | Community Gives Back Schools (defined type), Acknowledgement Text, Confirmation Text, Registration Complete Text, Registration Workflow Type, Auto Populate Registration Data, Campaign |
| Community Gives Back Registrations List (`CommunityGivesBackRegistrations`) | Lists CGB registrations by school. | Community Gives Back Schools (defined type), Registration Workflow Type, School List Page |
| Community Gives Back School List (`SchoolList`) | Lists CGB schools / sponsorship registrations. | Community Gives Back Schools (defined type), Registration Workflow Type, School Registration Page |

`RegistrationDetail` (2,799 lines) is a large SECC-maintained copy of the stock Rock block; treat it as
a fork kept in sync with upstream.

### Community Gives Back registration behavior

- The School Selection step requires a school and sibling-group choice. If either is missing, the
  visitor stays on that step with a warning instead of seeing an error. Schools with no sponsorships
  left are not listed.
- The school list and seat counts are loaded once when the visitor opens the page and kept for that
  visit. Finish checks the school and sibling answer again against that list, but it does not re-count
  seats, so a school can still be oversubscribed if several visitors register at the same time.
- If the registration workflow reports an error, it is written to the Rock exception log. The visitor
  still sees the Complete step when the workflow was saved, because a saved workflow already counts as
  a registration. If nothing was saved, the visitor stays on the Confirmation step with an error.

### Camp Placement Import behavior

- **Campers:** the import adds or restores memberships using the target group type's default role.
- **Leaders:** the import adds or restores memberships using the first target group type role marked
  `IsLeader`. If the person is already in the group with a non-leader role, that membership is
  promoted to the leader role instead of creating a duplicate membership.
- **Prerequisite for leader imports:** every target placement group type must have a role marked
  `IsLeader`, or those rows will be reported as errors during processing.

## Dependencies & Integrations

- **Rock:** `RockBlock` / `RockContext`, event-calendar & registration models
  (`EventItem`, `RegistrationInstance`, `RegistrationRegistrant`, `PersonSearchKey`), Lava, the
  workflow engine (Generate Event Pass), defined types (Community Gives Back schools).
- **Cross-plugin:**
  [org.secc.Jobs](../org.secc.Jobs/README.md) — `CampPlacementImport` queues and runs
  `org.secc.Jobs.Event.CampPlacementImportRunner` and reads its `ImportRunStatus`.
  [org.secc.QRManager](../org.secc.QRManager/README.md) — `EventPass` builds QR URLs against the
  same `GetQRCode.ashx` handler / person search-key codes.
- **Third-party:** Newtonsoft.Json (registration serialization).

## Observations

*Noticed while documenting — not a full audit.*

- **Improvement:** `RegistrationDetail` is a large fork of a stock Rock block.
  When upgrading Rock, diff it against the upstream version so SECC customizations aren't lost
  and upstream fixes are picked up.

## Making Changes

- Block markup and behavior live together in `org_secc/Event/<Block>.ascx` + `.ascx.cs`; because
  there is no `.csproj`, edits compile when RockWeb next loads the control — no separate build step.
- Camp-placement import is split: this block (`CampPlacementImport`) handles upload/queueing, but the
  actual placement work runs in [org.secc.Jobs](../org.secc.Jobs/README.md)
  (`Event.CampPlacementImportRunner` / `CampPlacementImportBackgroundJob`); change the import logic there.
- QR/pass URL conventions are shared with [org.secc.QRManager](../org.secc.QRManager/README.md).
