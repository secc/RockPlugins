# org.secc.Connection

> Public-facing volunteer signup blocks that turn Rock connection opportunities into configurable, partition-driven signup pages.

## Overview

This is Southeast's volunteer "Signup Wizard" plugin (packaged as `SignupWizard.plugin`). It
provides Rock blocks that let a person browse and sign up for connection opportunities from the
public website: a wizard block that renders a configurable, multi-partition signup grid (campus /
defined-type / role / schedule) via Lava, and a form block that captures the registrant, matches or
creates the person, and writes a `ConnectionRequest`. A third block (Opportunity Search) is a Rock
opportunity-search variant kept in source but excluded from the packaged plugin.

## Project Info

- **Packaged plugin:** `SignupWizard.plugin` (built by `BuildPlugin.ps1`, zipped via 7-Zip)
- **Root namespace:** `org.secc.Connection`
- **Build model:** No plugin `.csproj` or compiled assembly — block code-behind (`.ascx.cs`)
  compiles in RockWeb; the plugin ships markup + Lava only. `org.secc.Connection.Tests.csproj` at the
  plugin root is a test project only: it compiles the Volunteer Signup Form - Connections code-behind
  for its tests and is not packaged or deployed.
- **Deploys to:** `RockWeb/Plugins/org_secc/Connection/` (block `.ascx`/`.ascx.cs`, Lava templates,
  CSS)

## Project Layout

```
/org_secc/Connection/
  VolunteerSignupWizard.ascx(.cs)            Configurable signup-grid block (RockBlockCustomSettings)
  VolunteerSignupFormConnections.ascx(.cs)   Registrant form → person match/create → ConnectionRequest
  ConnectionOpportunitySearch.ascx(.cs)      Opportunity search block (excluded from the .plugin package)
  VolunteerSignupWizard.css                  Styles for the card layouts
  VolunteerGenius.lava / VolunteerGenius/    "Genius" table-style signup output
  CardPage.lava       / CardPage/            Single-page card-panel output
  CardWizard.lava     / CardWizard/          Animated left-to-right card output (Single/Multiple mode)
BuildPlugin.ps1                              Packages /org_secc into SignupWizard.plugin
org.secc.Connection.Tests.csproj             Test project (xUnit): links VolunteerSignupFormConnections.ascx.cs
/org.secc.Connection.Tests/                  Tests and a test-only partial declaring the block's controls
```

## Components

### Blocks

Category in Rock: **SECC > Connection**.

| Block | Type | Purpose |
|-------|------|---------|
| Volunteer Signup Wizard | `RockBlockCustomSettings` | Renders a configurable signup grid from a set of partitions (campus / defined type / role / schedule) and a selectable Lava output template. |
| Volunteer Signup Form - Connections | `RockBlock` | Collects a registrant, matches or creates the person, and creates a `ConnectionRequest` for the chosen opportunity. |
| Connection Opportunity Search | `RockBlock` | Lists active opportunities for a configured connection type with name/campus/attribute filters. Present in source but removed by `BuildPlugin.ps1`, so not shipped in the `.plugin`. |

### Block Settings

**Volunteer Signup Wizard** — settings are edited through the block's custom-settings panel:

| Setting | Type | Notes |
|---------|------|-------|
| **Settings** | code (JSON) | Serialized `SignupSettings` (partitions, entity type/guid, signup page). |
| **Counts** / **Groups** | key-value list | Count and group maps used to build the partition tree. |
| **Lava** | code | Output template; defaults to a switch that `include`s `VolunteerGenius`, `CardPage`, or `CardWizard`. |
| **Enable Debug** | bool (default false) | Show available Lava merge fields. |

If the connection opportunity (or group) chosen in **Settings** is later deleted, the wizard shows a
warning ("This signup isn't configured: its connection opportunity no longer exists.") instead of
rendering, and the settings panel still opens so an admin can pick a new one (issue #57).

**Volunteer Signup Form - Connections** — standard block attributes:

| Setting | Type | Notes |
|---------|------|-------|
| Display Phone / Birthdate / Comments | bool | Toggle form fields. |
| **Connect Button Text** | text (default "Connect") | Submit button label. |
| **Lava Template** | code (Lava) | Response message; default `OpportunityResponseMessage.lava`. |
| Enable Campus Context | bool (default true) | Use page campus context as a filter. |
| **Connection Status** | defined value | Status for newly created individuals (default Web Prospect). |
| **Record Status** | defined value | Record status for newly created individuals (default Pending). |
| **UrlKeys** / **FormKeys** | text (CSV) | Group-member attribute keys set from the URL / shown as edit controls. |
| Display Add Another | bool (default false) | Show "Connect and Add Another". |
| Comment label text / Comments Required | text / bool | Comment box label and requirement. |

#### How a signup is placed

- Signups are taken only when the opportunity and its connection type are both active. Otherwise
  the form shows "This opportunity isn't taking signups right now." (or "The requested opportunity
  does not exist." when there is no such opportunity) and Connect creates nothing.
- Each request's group and role come from the link: `GroupId` with `GroupTypeRoleId` or
  `GroupTypeRole` (a role Guid; the group type's default role when neither is given), or the
  `RoleRequests` JSON, whose entries carry `GroupId` with `GroupTypeRoleId` or `GroupTypeRole`.
- A request is placed (`AssignedGroup`, role and member status set) only when the group is active,
  not archived, not a role group, and its group type plus the requested role match one of the
  opportunity's group configs. The member status comes from that config. The group must also be on
  the opportunity's group list, unless any of the opportunity's group configs for that group type
  (for any role) has **Use All Groups of This Type** set to Yes.
- Otherwise the request is still created, with no group, role or member status.
- **Signup-Blocking Requirement Types** and group member attribute values apply only to placed
  requests.

#### How `UrlKeys` values reach a connection request

Every key listed in **UrlKeys** is read off the query string / route and merged into each entry of
the `RoleRequests` collection before the form binds. Two details matter:

- **The merge always runs.** It is not limited to links that omit a `RoleRequests` JSON. A
  `CardWizard` in `Multiple` mode sends a JSON whose `Attributes` dictionary holds only the *final*
  partition's value, while earlier partitions (a leading DefinedType, say) arrive as plain URL
  parameters — so both sources have to be combined or the earlier partition values never reach
  `ConnectionRequest.AssignedGroupMemberAttributeValues`, and the wizard's remaining-spots count
  never sees them (ROCK-9055).
- **A non-empty JSON value wins.** The URL is consulted only where the JSON has no value for that
  key, or has one that is blank/whitespace. Key matching is case-insensitive, matching how
  `PageParameter` resolves route and query keys, so a camel-cased JSON key still takes precedence
  over the same key spelled differently in the block setting.

**UrlKeys** values (from the query string, route or `RoleRequests` JSON) apply only to group member
attributes of these field types: Defined Value, Campus, Campuses, Single-Select, Multi-Select, Text,
Schedule, Schedules and Location. For an attribute of any other field type the value is ignored, as
if the link did not include that key.

A key must also exist as an attribute on the target group member, and hold a non-empty value, to be
applied — see `AddGroupMemberAttributes` in `VolunteerSignupFormConnections.ascx.cs`. Member
attribute values, from the link or the form, are written to a request only when that request gets a
placement group; a request created without a group carries none.

**Connection Opportunity Search** — `Lava Template`, `Enable Debug`, `Enable Campus Context`,
`Set Page Title`, `Display Name/Campus/Attribute Filters`, `Detail Page` (linked page),
`Connection Type Id` (integer).

### Lava Output Templates

The wizard's `Lava` setting selects one of three prebuilt outputs. Each delegates row rendering to
a `Partition.lava` partial in a matching folder; `CardPage/` and `CardWizard/` additionally carry
per-partition-type partials (`CardCampus`, `CardDefinedType`, `CardRole`, `CardSchedule`), while
`VolunteerGenius/` has only `Partition.lava`.

| Template | Output style |
|----------|--------------|
| `VolunteerGenius.lava` | Structured table, similar to common signup-genius tools. |
| `CardPage.lava` | Single page of card panels (best for 1–2 partitions). |
| `CardWizard.lava` | Animated left-to-right cards; `CardWizardMode` `Single` or `Multiple` (default `Single`). |

In the `CardWizard/` card partials, a card is a link when its partition is unlimited (its count is
blank or `!`, so `Limit` is null) or still has spots left. A full card shows "Full" and is not a
link.

Some prod wizards include their own copies of these partials from `Content/Lava/Shine`,
`Content/Lava/24HoursofPrayer` and `Content/Lava/18DaysofPrayer` (`CardWizard/`). Those live on the
Content share and are copied there by hand, so a change to the partials here has to be made there too.

## Dependencies & Integrations

- **Rock:** `RockContext`, connection model (`ConnectionRequest`, `ConnectionOpportunity`,
  `ConnectionType`), `PersonService` (`FindPersons`, `SaveNewPerson`, `AddPersonToFamily`),
  `GroupMemberService`, `GroupService`, `GroupTypeRoleService`, `ScheduleService`,
  `SecuritySettingsService` (account protection profiles ignored for duplicate matching), defined
  types/values, `HistoryService`, the Rock block/Lava framework, campus context.
- No cross-plugin dependencies (an earlier reflective call into `org.secc.PersonMatch` never ran and
  was removed) and no third-party APIs.

## Observations

*Noticed while documenting — not a full audit.*

- **Improvement:** Several services are constructed with their own `new RockContext()` inline
  (e.g. `GroupTypeRoleService`, `ScheduleService`, `DefinedTypeService`) rather than reusing one
  per request, so a single render/bind can spin up multiple contexts. Acceptable, but tidy-able.
- **Improvement:** `ConnectionOpportunitySearch` is shipped in source but explicitly deleted by
  `BuildPlugin.ps1` before packaging. If it's genuinely unused it could be removed; if it's meant
  to ship, the build script's `rm` line is hiding it. Worth confirming intent.

## Making Changes

- To change the signup grid's appearance, edit the Lava in `VolunteerGenius/`, `CardPage/`, or
  `CardWizard/` (the wizard's `Lava` block setting chooses which one is `include`d); copy a template
  rather than editing the defaults, as the in-code default comment advises.
- To change registrant capture, person matching, or `ConnectionRequest` creation, edit
  `VolunteerSignupFormConnections.ascx.cs` (`btnConnect_Click`).
- Person matching runs in two steps. `PersonService.FindPersons` (name + email, filtered to the
  entered birthdate when the picker is shown) reuses a person only when there is exactly one match
  with the entered email. When that fails — typically a parent signing up a child with the parent's
  own email — `FindHouseholdMember` looks in the families of whoever owns the entered email
  (email only; a phone number is not private enough for an anonymous form) for the entered name,
  preferring an exact birthdate, then none on file, then a likely typo (identical copies on the
  exact tier reuse the oldest); people whose account protection profile Rock ignores for duplicate
  detection are never reused, and High/Extreme never are whatever that setting says. With no hit, a minor is
  added to the owning adults' family with the child role when the adults share one family, someone
  there has the last name, nobody has the first name, and no one anywhere in Rock has that name and
  birthdate; otherwise a new family is created as before. A minor entered with someone else's email
  never gets that email or phone (the parent's phone on the child is what makes family check-in
  show a second family); the parent's contact info goes into the request comments instead. For a
  person matched by name and email, `SavePhone` adds a number only when none of that type is on
  file and never replaces one (only the signed-in person may change their own) — SECC keeps the
  account-protection duplicate-ignore list empty on purpose, so this is the guard against an
  anonymous post redirecting someone's mobile.
- Placement rules live in `ResolvePlacement`; the per-request build (placement, then the
  signup-blocking requirement check, then member attribute values) is `BuildConnectionRequest`.
- Re-package with `BuildPlugin.ps1` (Windows + 7-Zip) — note it intentionally excludes
  `ConnectionOpportunitySearch.ascx*` from the `.plugin`.
- If a URL-supplied attribute value isn't landing on the connection request, check the merge in the
  `RoleRequests` getter and the apply step in `AddGroupMemberAttributes` — a key has to survive both.

Last updated: 2026-11-16
