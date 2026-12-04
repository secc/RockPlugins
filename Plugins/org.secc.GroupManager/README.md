# org.secc.GroupManager

> A suite of Rock blocks for self-service group management — leader rosters, attendance, group finder, and a "Publish Group" model that lets ministries advertise and register groups.

## Overview

GroupManager is Southeast's catch-all groups plugin. The bulk of it is 21 Rock UI **blocks**
that group leaders and members use directly: roster views, mark-attendance screens, a map-based
group finder, group creation/recommit flows, and camp-specific leader tools. It also ships its
own EF entity — `PublishGroup` — that wraps a Rock `Group` with publishing metadata (schedule,
audience, registration/childcare options, contact info) so ministries can list groups publicly
and take registrations. A single REST endpoint backs the group finder's distance search.

## Project Info

- **Project file:** `org.secc.GroupManager.csproj`
- **Root namespace:** `org.secc.GroupManager`
- **Target framework:** .NET Framework 4.7.2
- **Deploys to:** `RockWeb/bin/` (assembly + `.pdb`) and `RockWeb/Plugins/org_secc/` (block `.ascx` markup), via the PostBuildEvent `xcopy`
- **Cross-plugin dependency:** [org.secc.Mapping](../org.secc.Mapping/README.md)

## Project Layout

```
/org_secc/GroupManager/   UI blocks (.ascx + .ascx.cs) — rosters, attendance, finder, registration
/Model/                   PublishGroup entity + service (the publishable-group data model)
/Data/                    GroupManagerContext (EF DbContext) + generic GroupManagerService<T>
/Rest/Controllers/        GroupManagerController — distance-based home-group lookup
/UI/                      GroupManagerBlock — shared base block (current group/member, filters)
/Exceptions/              NonExistantFilter exception
/Migrations/              Rock plugin migrations (PublishGroup table evolution + allergy proc)
```

## Components

### REST Endpoints

| Route | Method | Purpose |
|-------|--------|---------|
| `api/groupmanager/homegroups/{groupTypeId}/{zipcode}` | GET (authenticated) | Returns a map of `groupId -> travel distance` for active/public groups of a type, ranked by distance from a 5-digit ZIP (uses [org.secc.Mapping](../org.secc.Mapping/README.md)). |

### Base Block

`UI/GroupManagerBlock` (subclass of Rock `RockBlock`) is the shared base for several member-facing
blocks. It resolves the current group (from `GroupId` page param or the `CurrentGroupManagerGroup`
user preference), the current group member, and an optional member-attribute filter, then enforces
access. Block settings: **Home Page** (redirect target), **GroupType** (restrict to one type),
**Leaders Only** (leaders-only access).

**Member filter.** The filter turns on only when the current group's type inherits directly
(`InheritedGroupTypeId`) from the group type named by the `FilterGroupType` **global** attribute.
The member-attribute key comes from the `FilterAttribute` **group-type** attribute on that group
type:

- The value is a comma-separated list of GroupMember attribute keys. Keys are trimmed and blank
  entries dropped; a null or blank value means no filter.
- Only the **first** key is used. In `Grade,Campus`, members are filtered by `Grade` and `Campus`
  is ignored.
- Leaders see only members whose value for that key equals their own. A leader with a blank value
  sees only members whose value is also blank.
- Keys are case-sensitive and must name a GroupMember attribute on the group.

In production (2026-10-14), `FilterGroupType` is type 178 "Filtered Group Parent", and its
children 176 (`TableLeader`) and 375 (`TableNumber`) are the only filtered types.

### Blocks

Categories in Rock: **SECC > Groups**, **SECC > Camp**, and **Groups**.

| Block (DisplayName) | Base | Purpose |
|---------------------|------|---------|
| Group List | GroupManagerBlock | Members of a group in roster format. |
| Group Roster | GroupManagerBlock | Members of a group in roster format. |
| LWYA Roster | GroupManagerBlock | Roster variant (Live Where You Are). |
| Group Detail Lava | GroupManagerBlock | Group info rendered via Lava. |
| Group Manager Attendance | GroupManagerBlock | List members for an occurrence and mark attendance. A Rock Next Gen kiosk check-in shows unchecked with a "Checked in" note until a leader checks it; unchecking one whose check-in configuration has Enable Presence keeps the check-in and only clears the present mark (`Model/AttendancePresenceRules.cs`). |
| Group Member Tracker | GroupManagerBlock | Let a leader confirm a member attended after check-in. In a group whose check-in configuration has Enable Presence, a Rock Next Gen kiosk check-in stays under "Checked in" until the leader taps Has Arrived, which marks it present (`Model/AttendancePresenceRules.cs`). |
| Group Registration Modal | GroupManagerBlock | Register a person for a group (modal). |
| Group Creator | RockBlock | Create new groups. |
| Group Recommit | RockBlock | Sign up to lead a new group or copy an existing one. |
| Group Finder Map | RockBlockCustomSettings | Map-based group search by parameters/location. |
| Group Lava | RockBlock | Output groups via Lava. |
| Group Detail Button Inject | ContextEntityBlock | Add custom buttons to the core Group Detail block. |
| Small Group Content | RockBlockCustomSettings | Dynamic, paginated small-group content for a group. |
| Personal Group Information Panel | RockBlockCustomSettings | Edit a person's sports/fitness status. |
| Breakout Group Migration | RockBlock | Tool to migrate kids into groups. |
| Camp Group | RockBlock | Camp leaders view their group. |
| Camp Allergies | RockBlock | Campers in a group who have allergies (backed by a stored proc). |
| Publish Groups Lava | RockBlock | Output PublishGroups via Lava. Settings: `Lava Template`, `Campus Parameter Name` (default `CampusId`), `Category Parameter Name` (default `CategoryId`), `Filter Categories` (defined-value guid list limiting the category filter), `Category Filter Display Mode` (1 = hidden, 2+ = shown). Hides groups whose **Active** member count has reached `GroupCapacity`; group/publish-group attributes load via Rock's bulk `LoadAttributes` (qualifier filtering, inherited attributes, default values). |
| Publish Group List | RockBlock | List of PublishGroups. |
| Publish Group Registration | RockBlock | Register a person for a published group. The confirmation email is sent **From `noreply@secc.org`** with the publish group's `ConfirmationFromName`; the publish group's stored `ConfirmationEmail` is used as the **Reply-To**, falling back to `ContactEmail` when blank. Home groups pre-fill it from `ContactEmail` (legacy rows may still store `noreply@secc.org`). |
| Publish Group Request | RockBlock | Display a publish-group request. Saving keeps the listing's Guid in every case but one (see *Publishing lifecycle* below). Schedule fields are populated from the Group's Schedule for every group type, including Home Groups; a Group with no Schedule loads with blank, disabled Time, Start Date and Custom Schedule fields, while Day of Week stays editable and keeps its stored value (as it does for a custom schedule). Block settings: **Home Group Types** (defaults to the Home Group type; groups of these types get postal-code-only location, forced registration, no childcare, locked confirmation From Name and Subject, and the confirmation Body reset to the Home Group value on every load (the HTML editor itself stays editable); the confirmation email field stays editable because it is the Reply-To; clearing the From Name, Subject, or Body setting brings back its default, because Rock uses the default for a blank block setting; the same applies to Home Group Types, so Home Group handling can't be turned off by clearing it and needs no setup after deploy), **Home Group Confirmation From Name**, **Home Group Confirmation Subject**, **Home Group Confirmation Body** (`{{ GroupName }}` (any inner spacing) is replaced with the group name; other Lava is left for the confirmation email). |

### Models

| Model | Table | Notes |
|-------|-------|-------|
| `PublishGroup` | `_org_secc_GroupManager_PublishGroup` | Wraps a Rock `Group` with publishing metadata: title/description/image, start/end window, weekly or custom schedule, audience (`DefinedValue` many-to-many via `_org_secc_GroupManager_PublishGroupAudienceValue`), requestor/contact aliases, registration + childcare options/links, confirmation email fields, status, slug. Implements `ISecured`/`IRockEntity`; exposes Lava-visible helpers (`Title`, `ScheduleText`, `IsActive`, `IsFull`). |

Enums on the model: `PublishGroupStatus` (PendingApproval/Approved/Denied/Draft/PendingIT),
`RegistrationRequirement`, `ChildcareOptions`.

#### Publishing lifecycle (Publish Group Request save)

A group can have one live (Approved) listing and, while it is being edited, a Draft beside it.
What a save does to the listing's row, and so to its Guid:

- **Saving a non-Approved listing** (Draft, PendingApproval, PendingIT, Denied) edits that row in
  place. The Guid doesn't change.
- **Saving an Approved listing as anything but Draft** (an approver edit, or a leader edit that
  goes to PendingApproval/PendingIT) edits the live row in place. The Guid doesn't change.
  (Before ROCK-9153 this cloned the row with a new Guid and deleted the original.)
- **Saving an Approved listing as a Draft** clones it: the live row stays published and the Draft
  is a new row with a new Guid.
- **Publishing a Draft that sits beside a live listing** keeps the Draft row and deletes every
  other listing for the group, so the public Guid changes to the Draft's. This is the one case
  that still breaks Guid-based links, which is why contact and registration links should use the
  listing's **Slug** (it is the same on both rows).

Audience links are updated on the existing row: deselected audiences are removed and kept ones
are not re-inserted.

`PublishGroupService` (and the generic `GroupManagerService<T>`) provide standard Rock service
access; `GroupManagerContext` is a `Rock.Data.DbContext` with a null initializer (no EF-managed
schema — see Migrations).

## Dependencies & Integrations

- **Rock:** Rock block/UI framework (`RockBlock`, `RockBlockCustomSettings`, `ContextEntityBlock`),
  `RockContext` + Rock services (`GroupService`, `GroupTypeService`), attribute framework, Lava
  (DotLiquid), `ApiControllerBase` for REST, plugin migrations (`Rock.Plugin`).
- **Cross-plugin:** [org.secc.Mapping](../org.secc.Mapping/README.md) — `GroupUtilities.GetGroupsDestinations`
  powers the distance search in the REST endpoint and Group Finder Map.
- **Third-party:** EntityFramework 6, Newtonsoft.Json.

## Migrations

Ships Rock plugin migrations under `/Migrations/` that build up the `PublishGroup` table over time
(all `MigrationNumber` 1–11):

- `001_Init` — create the `_org_secc_GroupManager_PublishGroup` table.
- `002_SpouseRegistration` — add spouse-registration support.
- `003_MeetingDetails` — meeting schedule/time/location columns.
- `004_RegistrationOptions` — `RegistrationRequirement` (migrated from the old `RequiresRegistration` flag).
- `005_ChildcareOptions` / `006_ChildcareDescription` — childcare options + description columns.
- `007_RegistrationDescription` — registration description column.
- `008_AddKeys` — foreign key to `[Group]`.
- `009_RequestedChanges` — `IsHidden`/`Slug` columns + indexes.
- `010_DropRequiresRegistration` — drop the obsolete `RequiresRegistration` column.
- `011_AddCampAllergyReportProc` — create the `_org_secc_CampManager_GetGroupMemberAllergies`
  stored procedure (backs the Camp Allergies block).

## Observations

*Noticed while documenting — not a full audit.*

- **Improvement:** `GetFilteredMembers` / `GetCurrentGroupFilterValues` call `member.LoadAttributes()`
  inside a loop over `CurrentGroup.Members`, so attribute loading is per-member (N round-trips) on
  every render of the filtered roster blocks. Fine for small groups, costly for large ones.
- **Improvement:** Several blocks live under different Rock categories (`SECC > Groups`,
  `SECC > Camp`, plain `Groups`); consolidating naming would make them easier to find in the block
  picker. Three roster blocks (Group List / Group Roster / LWYA Roster) share the identical
  description "Presents members of group in roster format."

## Making Changes

- To change a roster/attendance/finder block, edit the matching `*.ascx` / `*.ascx.cs` in
  `org_secc/GroupManager/`; member-facing blocks inherit shared current-group/filter logic from
  `UI/GroupManagerBlock.cs`.
- Distance/location search behavior lives in [org.secc.Mapping](../org.secc.Mapping/README.md), not
  here — the REST endpoint and Group Finder Map just call into it.
- Schema changes to `PublishGroup` belong in a new numbered migration under `/Migrations/` (the
  `GroupManagerContext` uses a null initializer, so EF won't manage the schema) — don't hand-edit
  migrations that have already run.
- The Camp Allergies stored procedure is defined inline in `011_AddCampAllergyReportProc`; change
  it with a new migration rather than editing the proc in the database directly.

**Last updated:** 2026-12-04
