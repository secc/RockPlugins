# org.secc.Rest

> Custom Rock REST controllers for SECC's apps — account/SMS login, the Groups mobile app, and content-channel/sermon feeds.

> **Doc tier: deep.** This is an externally-facing API surface (several endpoints back native/mobile apps and OAuth clients), with non-trivial auth contracts that differ per controller — so it's documented at the deeper tier (per-endpoint reference, auth model, request/response shapes, extending). Most SECC plugins use the lighter standard tier.

## Overview

This plugin adds Web API controllers to Rock that aren't part of core. They fall into a few groups: **Account / Security** endpoints that back OAuth-client account creation and SMS/forgot-password login flows; the **GroupApp** family that powers SECC's Groups mobile app (group list, members, attendance/self-check-in, schedule and location editing, leader communication); and read-only **content feeds** (`ChannelItems`, `SermonFeed`). Controllers are discovered by Rock's standard Web API routing; one (`SecurityController`) maps its own session-enabled routes.

## Project Info

- **Project file:** `org.secc.Rest.csproj`
- **Root namespace:** `org.secc.Rest` (the sermon controller lives under `org.secc.SermonFeed.Rest`)
- **Target framework:** .NET Framework 4.7.2
- **Deploys to:** `RockWeb/bin/` (assembly only, via `xcopy` PostBuildEvent). Building with `-p:CopyToRockWeb=false` skips the copy, for this plugin and for the plugins it references; `org.secc.Rest.Tests` passes that property to the plugins it builds.
- **Cross-plugin dependencies:** [org.secc.OAuth](../org.secc.OAuth/README.md), [org.secc.Authentication](../org.secc.Authentication/README.md), [org.secc.PersonMatch](../org.secc.PersonMatch/README.md)

## How Routing & Auth Work

Most controllers extend Rock's `ApiControllerBase` (or `ApiController`) and declare their routes with `[Route(...)]` attributes, so Rock's standard Web API route discovery registers them. `SecurityController` is the exception: it implements `IHasCustomHttpRoutes` and registers its own `api/org.secc/People/{action}` route against a `SessionRouteHandler` so those calls run with ASP.NET session state.

> **Rock 16 note — case-sensitive controller name in custom routes.** Rock 16's REST-controller registration lookup is case-sensitive. When `AddRoutes` maps the custom `api/org.secc/People/{action}` route, the `controller` default must be `"Security"` — matching the controller class name's exact casing. Any other casing causes the route to 404 at runtime even though the assembly loads successfully.

### REST GUIDs (stable identifiers)

Rock 16+ assigns stable GUIDs to controllers and actions so REST endpoint registrations survive renames. The GUIDs for `SecurityController` are:

| Scope | GUID |
|-------|------|
| Controller (`[RestControllerGuid]`) | `23B0A764-52A6-4F32-A4C1-F0B5445D3504` |
| `Post` action (`[RestActionGuid]`) | `D3D6E170-CD7E-43BC-B277-6D0CDA0C20D3` |
| `CurrentUser` action (`[RestActionGuid]`) | `7080335B-8BD0-4A04-8C16-F4CA54A87C5B` |

```mermaid
flowchart TD
    A[HTTP request to api/...] --> B{Route source}
    B -->|attribute route| C[Rock Web API discovery]
    B -->|IHasCustomHttpRoutes| D[SecurityController.AddRoutes -> SessionRouteHandler]
    C --> E{Auth model on the action}
    D --> E
    E -->|"[Authorize] + OAuth client check"| G[ASP.NET principal == OAuth API key, client.Active]
    E -->|UserLoginService.GetCurrentUser| H[Logged-in Rock user, else 401/403]
    G --> I[Handler logic]
    H --> I
```

**Auth models in use (they are not uniform — confirm per endpoint):**
- **`[Authorize]` + OAuth client gate** — `AccountController` resolves the ASP.NET identity name as an OAuth API key via `ClientService.GetByApiKey(...)` and requires `client.Active`. Backs OAuth-client app flows.
- **`UserLoginService.GetCurrentUser()`** — the GroupApp controllers call `GetCurrentUser()` and return `401` if null, then do their own per-group leader/member checks (`group.IsAuthorized`, group-member role queries) before acting.
- **`[Authenticate, Secured]` + `IsAuthorized(VIEW, ...)`** — `RecordAccessController` uses Rock's own REST security, so Rock checks View on the REST action (inherited from the controller unless overridden) before the endpoint checks each record.
- **`GetPerson()` + `IsAuthorized(VIEW, ...)`** — the content feeds resolve the caller's person and check VIEW on the content channel.

### OData query options

`QueryOptionsStartup` (an `IRockStartup`) adds `QueryOptionsHandler` as the first Web API message handler, so it sees every `api/...` request, core and plugin, after the route is matched and before controller selection and the `[Authenticate]`/`[Secured]` checks. A request whose `$expand`, `$select`, `$filter` or `$orderby` query option refers to a property named `Users` (in any letter case) gets a `400` with the message "The query specified in the URI is not valid." Quoted string values in `$filter`, the other query options and other query-string keys are not checked, except as follows. A request on one of the GroupMembers controller's convention (`api/{controller}...`) or OData routes, such as `api/GroupMembers`, `api/GroupMembers/{id}` or `api/GroupMembers({key})`, gets the same `400`, with any HTTP method, when its query string has an `IncludeDeceased` key with any value after `=` (including an empty one; the key in any letter case). The controller's attribute-routed actions (`api/GroupMembers/KnownRelationship` and `api/GroupMembers/GetGroupPlacementGroupMembers`) and requests to other controllers, such as `api/People`, are not affected.

## REST Endpoints

### Account / Security

| Route | Method | Auth | Purpose |
|-------|--------|------|---------|
| `api/account/create` | POST | `[Authorize]` + active OAuth client | Match-or-create a person; any `UserLogin` it creates (Internal or SMS) is **unconfirmed** and triggers a confirmation email — a matched existing person is **never** auto-confirmed (the login is unusable until the emailed code is redeemed). A match with **no** username creates no login and returns an "account already exists" message. Email match is case-insensitive. A failed confirmation-email send returns a retryable `503` rather than a success response; on the username path the just-created login is also deleted so the username isn't trapped. The minimum-age (13) check applies when a `Username` is supplied, i.e. when a login is being created. |
| `api/account/confirmaccount` | POST | `[Authorize]` + active OAuth client | Confirm an account by Rock confirmation code, or by the 6-digit mobile code from the confirmation email. The mobile code is random, single use, and expires 60 minutes after it is issued. |
| `api/account/family` | GET | `[Authorize]` | Family members of the current user (`UserLoginService.GetCurrentUser`). |
| `api/account/forgotpassword` | POST | `[Authorize]` + active OAuth client | Send a forgot-username/password email for resettable logins matching an address. Each email goes to one stored email address, without its surrounding spaces and tabs, and lists the people of each stored address the request's lookup found that has a person with a resettable login and is the same as it apart from surrounding spaces and tabs and the case of the letters A to Z. A non-blank request is counted before the lookup: at most 25 per caller address and 200 per connecting address for the client, then 3 per email address from any caller (compared on its first 254 characters after trimming, NFKC-normalized when they are valid Unicode, in lower case, keeping only visible ASCII characters, `!` through `~`, so no spaces), per 15 minutes on each server. Past a limit it gets `429` "Too many password reset requests. Please try again later." Each stored email address (compared the same way) gets these emails from at most 3 requests per 15 minutes on each server; past that, it gets no email. Stored addresses that compare the same get one email per request between them. Only stored addresses with a person who has a resettable login are considered, in the order of their lowest person Id. The email goes to the first of them made up only of `!` through `~` (ignoring surrounding spaces and tabs), or to the first of them when there is none, and lists the people of the considered addresses that match it as described above; the others get no email from that request. Each email has `ConfirmAccountUrl` (PublicApplicationRoot + `ConfirmAccount`) and, for each person it lists, `SupportsChangePassword`: the usernames of their logins whose provider supports changing the password. A request with a blank email gets `Error` "No accounts associated with this email address are able to be reset via email."; every other request that isn't refused gets `Success` "If an account with that email address can be reset by email, we've sent instructions to it.", whether or not an email was sent. |
| `api/account/profile` | GET | `[Authorize]` | Current user's `Profile`. |
| `api/account/smslogin` | POST | `[Authorize]` + active OAuth client | Start SMS auth: match a single living person of min age by phone, send code via Rock's `SMSAuthentication`. |
| `api/org.secc/People/CurrentUser` | GET | session route; current **session user only** | Returns a small person report (name, campus, gender) for the current session user. Registered via `IHasCustomHttpRoutes`. |
| `api/org.secc/People/Post` | POST | session route | Echoes the posted `phone` string. |

The caller-address and connecting-address limits on `create`, `confirmaccount` and `forgotpassword` are kept per OAuth client (every form of its ApiKey that the client check accepts is the same client). The caller address is `CallerAddress.ForRequest` (described in the org.secc.Authentication README) and the connecting address is `REMOTE_ADDR`. A request counts toward the connecting address's limit only when its caller address is within its own limit.

### GroupApp (Groups mobile app)

All require a logged-in user (`GetCurrentUser`, else `401`) and apply per-group authorization as noted.

| Route | Method | Authorization | Purpose |
|-------|--------|---------------|---------|
| `api/GroupApp/GroupList/` | GET | current user | Groups the user is an active member of, within configured GroupApp group types. |
| `api/GroupApp/GetGroup/{groupId}` | GET | active member, or EDIT **and** MANAGE_MEMBERS permission on the group (not through a group role) | Group summary; optional `getContent` / `getAllowEmailParents`. |
| `api/GroupApp/GetGroupMembers/{groupId}` | GET | active member, or EDIT **and** MANAGE_MEMBERS permission on the group (not through a group role) | Members; leaders also see address/email/phone/parent contact and an `IsMinor` flag (leader-gated). Table-based groups show only the caller's own table (`TableNumber` match is case-sensitive, surrounding whitespace ignored); a caller with no table gets `200 { "NotAssignedToTable": true, "Message": "You are not assigned to a table" }` (older builds sent the bare string). |
| `api/GroupApp/GroupMembers/{groupId}/Communicate` | POST | EDIT **and** MANAGE_MEMBERS | Send an email to all/one member (optionally parents). Recipients are the caller's scope from `GetGroupMembers` (own table for table-based groups; `400` if the caller has no table) and only **Active** members. The target `GroupMemberId` must be in that scope (else `404`) and Active (else `400`). Individual sends to a minor auto-CC the minor's parents/guardians, or return `400` if no parent email is on record (see minor-communication policy below). `SendToParents` follows the Group Manager website: family adults receive the email themselves, minors' parents receive it for them. |
| `api/GroupApp/GroupMembers/{groupId}/Add` | POST | EDIT **and** MANAGE_MEMBERS | Match-or-create a person and add as a member. Table-based groups: the new member gets the caller's `TableNumber`; a caller with no table gets `400 "You are not assigned to a table"` (no staff exception, so no member is created that no table can see); a person already in the group at another table stays there and the call returns `400`. |
| `api/GroupApp/GroupMembers/{groupId}/Remove/{groupMemberId}` | DELETE | EDIT **and** MANAGE_MEMBERS | Hard-delete a group member. The target must be in the caller's scope from `GetGroupMembers` (own table for table-based groups) and not archived, else `404`. A caller with no table in a table-based group gets `400`, unless they hold EDIT + MANAGE_MEMBERS through Rock security (not a group role), in which case the whole group is in scope. Refuses the last active member of the scope whose role has `CanEdit` (`400`), since that role flag is what grants these permissions to group members. Registrant links are cleared first, so a member placed by an event registration deletes cleanly. |
| `api/GroupApp/Attendance/{groupId}/{occurrenceDate}` | GET | active leader, or EDIT **and** MANAGE_MEMBERS permission on the group (not through a group role) | Attendance for an occurrence. Each row has a `Status`: `Present` (in group) or `CheckedIn` (checked in at a Rock kiosk whose check-in configuration has Enable Presence, and not marked present yet). By default only `Present` rows are returned; `includeCheckedIn=true` adds the `CheckedIn` rows. One row per person: when someone has several records that day, a `Present` one is returned first. A row is `Present` when it has no check-in session or has a present time; in a group whose check-in configuration does not have Enable Presence every attended row is `Present`. |
| `api/GroupApp/Attendance/` | POST | leader | Mark a member (of this group) present. Reconciles with the member's existing attendance for the group+date: with `locationId`, matches within that room (+`scheduleId`); without it, matches by group+person+date, preferring a kiosk-origin row, so a kiosk check-in is flipped rather than duplicated. Creates a row if none exists, at the group's attendance location and, without a `scheduleId`, on the group's own schedule. On a Rock kiosk check-in (a row with a check-in session) whose check-in configuration has Enable Presence it also sets the present time and who confirmed, without touching the check-in status. The present time is now, or the check-in's start time when the date is before today or the check-in is already checked out. |
| `api/GroupApp/Attendances/{attendanceId}` | DELETE | leader | Take back a leader's confirm. A Rock kiosk check-in whose check-in configuration has Enable Presence is kept and only loses its present mark; every other record is deleted. |
| `api/GroupApp/Attendance/SelfReport` | GET / POST | member (POST: adult only) | Read/set the current user's own attendance, gated to a window around the occurrence start. POST records against the group's attendance location. On an existing Rock kiosk check-in whose check-in configuration has Enable Presence it leaves the note and start time alone. Both use the same in-group rule as the leader's attendance list. |
| `api/GroupApp/Attendance/DidNotMeet` | POST | leader | Mark an occurrence as "Did Not Meet" and clear its attendance. A Rock kiosk check-in whose check-in configuration has Enable Presence keeps its check-in and only loses the present mark. Every other record in that occurrence is set to not attended and noted "Group did not meet". Kiosk check-ins with Enable Presence keep their own note. With Enable Presence, kiosk check-ins on other rooms or service times that day also lose their present mark; nothing else outside the occurrence is touched. Without a `locationId`, records against the group's attendance location (see *Attendance location* below). |
| `api/GroupApp/AttendanceSchedules/{groupId}` | GET | active leader, or EDIT **and** MANAGE_MEMBERS permission on the group (not through a group role) | Past-12-months occurrence list (scheduled + recorded). |
| `api/GroupApp/Groups/{groupId}/Schedule` | GET / PUT | leader | Read/update the group's weekly schedule as iCal (forks a shared schedule on edit). |
| `api/GroupApp/Groups/{groupId}/Location` | GET / PUT | GET: member, PUT: leader | Read/replace the group's single location; PUT runs Rock address `Verify` (geocode). |

### Record access

| Route | Method | Auth | Purpose |
|-------|--------|------|---------|
| `api/org.secc/RecordAccess/{entityType}?ids=1,2,3` | GET | `[Authenticate, Secured]` | Which of these records may the caller view? Returns `{ "ViewableIds": [1, 3] }`. `entityType` is `Group`, `ConnectionOpportunity`, `ConnectionRequest` or `RegistrationInstance` (any letter case). |

For API clients that show records to people. It calls each record's `IsAuthorized(VIEW)`, so inherited rules, group roles with View and connectors' access to their own requests all count.

- 1 to 200 different ids per request. A blank list, more ids, or anything that isn't a positive whole number returns `400`, as does an unsupported entity type.
- A record that doesn't exist (or an archived group) is left out, the same as one the caller can't view.
- Treat any response other than `200` as "nothing is viewable".
- Controller GUID `38B7B67F-8668-4BA6-9191-BD3FECBDB720`, action GUID `5F4F0605-89AD-441E-A8CF-C03EB604495D`.

### Content / retired

| Route | Method | Auth | Purpose |
|-------|--------|------|---------|
| `api/ChannelItems/{contentChannelId}[/{tag}]` | GET | content-channel VIEW | Paged content-channel items with attributes, tags, child/parent ids; query-string keys filter on attribute values. |
| `api/ChannelItem/{identifier}` | GET | content-channel VIEW | One item by id or slug. |
| `api/sermonfeed/[{slug}/]` | GET | none declared | Speaker-filtered sermon series feed (1-hour `RockCache`). Hardcodes content-channel ids (24/23) and the Speaker attribute id (30285). |
| `api/People/MatchOrCreatePerson` | POST | none | **Retired** (ROCK-8827). Always returns `410 Gone`. *(RetiredEndpointsController)* |

`api/secc/FinancialTransactions/GetContributionTransactions/{groupId}[/{personId}]` was removed in ROCK-9312 and now returns `404`. It returned any person's giving with no check that the caller could see it. Contribution statements use Rock core's `StatementGenerator` / `FinancialGivingStatement` endpoints.

## Detailed Reference

Keys / ids in **bold** are load-bearing in code.

### GroupApp group-type configuration *(GroupAppGroupListController / MembersController)*

GroupApp behavior is driven by **defined types** resolved by Guid (not block settings):

| Defined Type Guid | Meaning |
|-------------------|---------|
| **`f75bdfa7-582b-4e0d-9715-5e47b0eb57cf`** | Group types surfaced in the app's group list. |
| **`90526a36-fda6-4c90-997c-636b82b793d8`** | "Table-based" group types — roster, communications and member removal are scoped to the caller's own `TableNumber` (`GroupMemberServiceHelper.GetScopedGroupMembers`). |
| **`3780965b-3da0-4609-9577-cf8d39ec601a`** | "Student" group types. |

Each defined value's `Value` is parsed as an integer GroupTypeId. Other in-code constants: `GroupTracker` is set for GroupTypeId 107/109 on CampusId 1; home/meeting location types resolved via Rock system Guids.

### Minor-communication policy *(GroupAppGroupMembersController.Communicate)*

Org policy: communications may not be sent to minors unless another adult is included. For `POST .../Communicate` with a non-zero `GroupMemberId` and `SendToParents = false`:

- **Minor** = `Person.AgeClassification == AgeClassification.Child`. Rock's classification folds in birthdate, family role, and `IsLockedAsChild`, so minors with no birthdate on record are still caught. `== Child` (not `!= Adult`) because businesses are skipped by Rock's classifier and stay `Unknown` — they must not be treated as minors. The same predicate drives the roster's `IsMinor` flag and parent-info display.
- If the target is a minor, all parent/guardian emails (family adults via `GetParents`, deduplicated) are set on `Communication.CCEmails`, so parents receive a copy of the individual email.
- If the target is a minor and **no** parent has an email on record, the request fails with `400` and a descriptive message.
- Parents sends (`SendToParents = true`) deliver to minors' parents and to adult members directly; whole-group sends (`GroupMemberId = 0`) include adult leaders as recipients, which satisfies the policy.
- CC is safe here because an individual send has exactly one recipient; Rock CCs per recipient, so CC must **not** be used for multi-recipient sends.

### Account create *(AccountController)*

| Field | Notes |
|-------|-------|
| **EmailAddress** | Compared **case-insensitively** to an existing person for a confident match; mobile last-10 also compared. |
| **Username / Password** | Optional; password validated via `UserLoginService.IsPasswordValid`. |
| **Birthdate** | Min age **13** (`MINIMUM_AGE`). The check applies when a `Username` is supplied, i.e. when a login is being created. |
| **SmsOptIn** | Optional boolean. When true, the mobile number saved for a newly created person is enabled for SMS messaging; otherwise it is not. Ignored when the request matches an existing person; that person's phone numbers are not changed. |
| Match path | `PersonService.GetByMatch`; single match + matching email → reuse the existing person, else create a Web-Prospect/Pending person. **Any login created is unconfirmed and requires email confirmation — a match is never auto-confirmed.** A match with no supplied username creates no login (returns "account already exists"). |
| Confirmation email | Sent to the person's **stored** address. `RockMessage.Send()` returns `false` (doesn't throw) on failure, so both paths fail closed with a retryable `503` instead of a `200` claiming an email was sent. Username path: the login was already committed by `UserLoginService.Create`, so it is deleted — otherwise it orphans the account and traps the username against the uniqueness check. Email-only/SMS path: the `SMS_<personId>` login and its confirmation-code rows are saved before the email is sent and are kept when the send fails; `SMSAuthentication.SendSMSAuthentication` finds that login by name at the next SMS login, and the unused code expires and is removed by the expired-code cleanup. The **person** record survives either way (`SaveNewPerson` commits it), so a retry of the email-only path matches that person and returns "account already exists". |

### ChannelItems query filtering *(ChannelItemController)*
Reserved query keys (`contentchannelid`, `tag`, `take`, `page`, `hideInactive`, `orderby`, `reverse`) control paging/sort; **any other query key** is treated as a content-channel-item **attribute key** and filtered on exact attribute value.

**Same-key collision precedence:** the same attribute key can exist on both a `ContentChannelTypeId`-qualified and a `ContentChannelId`-qualified attribute. In both `ChannelItems` and `ChannelItem` responses the **channel-qualified value wins** the collision (previously this crashed with an HTTP 500), and query-string attribute filtering applies the same precedence — when a key exists in both scopes, only the channel-scoped attribute's values are matched, so filtering and the returned `Attributes` dictionary agree.

## Dependencies & Integrations

- **Rock:** `Rock.Rest` (`ApiControllerBase`, `IHasCustomHttpRoutes`), Web API, `RockContext` and many services (Person, Group, GroupMember, Attendance, Communication, ContentChannelItem, Schedule, Location), `RockCache`, defined values, `SMSAuthentication`, Rock email/communication.
- **Cross-plugin:** [org.secc.OAuth](../org.secc.OAuth/README.md) (client/API-key validation in `AccountController`), [org.secc.Authentication](../org.secc.Authentication/README.md), [org.secc.PersonMatch](../org.secc.PersonMatch/README.md) (`GetByMatch`).
- **Third-party:** Newtonsoft.Json, ASP.NET Web API, EntityFramework, System.Linq.Dynamic (used for the `orderby` string in `ChannelItems`).

## Edge Cases & Constraints

- **Hardcoded ids.** `SermonController` hardcodes content-channel ids (24, 23) and a Speaker attribute id (30285); `GetGroups` hardcodes GroupTypeIds 107/109 and CampusId 1; these break if the target environment's ids differ. (Location types are resolved by Rock system Guids everywhere in the GroupApp controllers.)
- **Attendance location.** `GroupAppAttendanceController` records attendance, "Did Not Meet" and self check-in against one location per group: its Meeting Location, else its Home location, else its first location (lowest GroupLocation Id), else none — the same order the GroupApp location endpoint uses for the address it shows. It never uses location 0 (before ROCK-9170, groups whose only location had no type got 0 and every "Did Not Meet" and self check-in failed with a foreign-key error). The weekly schedule list links a saved occurrence to a scheduled date only when the location matches, so if a group's attendance location changes (e.g. a Meeting Location is added later), older occurrences at the previous location show as separate dates.
- **Schedule edit forks shared schedules.** `PUT .../Schedule` creates a new `Schedule` if the current one is shared by another group/group-location, then repoints the group; legacy `WeeklyDayOfWeek`/`WeeklyTimeOfDay` are cleared in favor of iCal.
- **Location PUT is destructive.** It deletes *all* existing `GroupLocation` rows for the group before adding one (single-location app requirement).

## Observations

*Noticed while documenting — not a full audit.*

- **Improvement:** Several handlers `new RockContext()` per request (`GetGroupMembers` calls `_personService.Get` and `GetFamily` per member — an N+1).
- **Improvement:** `AssemblyInfo.cs` still carries the Visual Studio template metadata (`AssemblyCompany("Microsoft")`, `Copyright © Microsoft 2016`) — cosmetic, but worth fixing to SECC.
- **Improvement:** The `.csproj` lists `Rock.Rest` and `DotLiquid` `ProjectReference`s twice each (duplicate entries) — harmless but worth cleaning.

## Extending

Add a controller alongside the others under `Controllers/` (file convention `*Controller.Partial.cs`); attribute routes are picked up by Rock's Web API discovery — no registration step. For GroupApp endpoints, follow the existing auth pattern:

```csharp
public partial class GroupAppExampleController : Rock.Rest.ApiControllerBase
{
    [HttpGet]
    [System.Web.Http.Route( "api/GroupApp/Example/{groupId}" )]
    public IHttpActionResult GetExample( int groupId )
    {
        var currentUser = UserLoginService.GetCurrentUser();
        if ( currentUser == null )
            return StatusCode( HttpStatusCode.Unauthorized );

        var group = new GroupService( new RockContext() ).Get( groupId );
        if ( group == null )
            return NotFound();

        // per-group check — an active member (ActiveLeaderOf for leaders), or EDIT + MANAGE_MEMBERS permission on the group
        // var isGroupMember = new GroupMemberService( new RockContext() ).Queryable()
        //     .Any( GroupMemberServiceHelper.ActiveMemberOf( groupId, currentUser.Person.Id ) );
        // if ( !isGroupMember && !GroupMemberServiceHelper.HasSecurityGrant( action => Rock.Security.Authorization.Authorized( group, action, currentUser.Person ) ) )
        //     return StatusCode( HttpStatusCode.Forbidden );

        return Ok( /* dto */ );
    }
}
```

Only `SecurityController` needs the `IHasCustomHttpRoutes.AddRoutes` + `SessionRouteHandler` machinery (for session state); the rest do not.

## Making Changes

- New API methods go in the matching `Controllers/*.Partial.cs`; DTOs live in `Models/` (or inline response classes for the account/security controllers).
- GroupApp group-type behavior is configured through the three **defined types** above, not block settings — add/remove GroupTypeIds there rather than editing code.
- Account/login flows depend on [org.secc.OAuth](../org.secc.OAuth/README.md) (active client check) and Rock's `SMSAuthentication`; person matching/creation defers to [org.secc.PersonMatch](../org.secc.PersonMatch/README.md).
- Watch the hardcoded ids in `SermonController` and `GetGroups` when promoting between environments.

---

**Last updated:** 2026-12-23
