# org.secc.Mapping

> Computes and caches driving distance/time from an address to a set of Rock entities (campuses, groups) via the Azure Maps Route Matrix API, exposed as a REST endpoint and a workflow action.

## Overview

Mapping answers "which of these is closest to me?" for a supplied address. A REST endpoint takes
an address plus a defined-value that names a mappable entity set (a campus list, a group type, a
parent group's children, or a location-valued attribute), resolves each entity's address, asks
Azure Maps for driving distance and time, and returns them ordered by **shortest travel time**
(`OrderBy(TravelDuration)`), nearest-first. Results are cached
(in-memory + a backing table) so repeat lookups don't re-hit the paid API. It also ships a
"Closest Campus" workflow action for use inside Rock workflows.

## Project Info

- **Project file:** `org.secc.Mapping.csproj`
- **Root namespace:** `org.secc.Mapping`
- **Target framework:** .NET Framework 4.7.2
- **Deploys to:** `RockWeb/bin/` (assembly + `.pdb`, via the PostBuildEvent `xcopy`). The
  PostBuildEvent also xcopies an `org_secc` folder, but none ships in source (no `.ascx` markup).

## Project Layout

```
/Azure/        AzureDistanceMatrix — calls the Azure Maps Route Matrix API, merges cached results
/Data/         MappingContext (EF DbContext on RockContext) + base MappingService<T>
/Model/        Destination (transient DTO) + LocationDistanceStore entity & service (distance cache)
/Rest/Controllers/  DistanceController — api/mapping/distance endpoint, per-entity-type resolvers
/Utilities/    CampusUtilities, GroupUtilities (build destination lists), Constants (defined-type Guid)
/Workflow/     ClosestCampusAction — "Closest Campus" workflow action
/Migrations/   Rock plugin migrations (distance table, "Distance Mappable Entities" defined type)
```

## Components

### REST Endpoints

| Route | Method | Purpose |
|-------|--------|---------|
| `api/mapping/distance/{definedValueId}/{address}` | GET (authenticated) | Order the entities described by `{definedValueId}` by travel **time** from `{address}` (results are sorted by `TravelDuration`). Returns a `{ entityId: distanceInMiles }` dictionary — the *values* are the travel distance in miles, but the *ordering* is by duration. |

`{definedValueId}` must be a value in the **Distance Mappable Entities** defined type
(`Constants.UniversalDefinedTypeGuid` = `7F70ABE9-1705-4DED-BABE-6D720EC52914`); otherwise the
endpoint returns `BadRequest`. The defined value's **EntityType** attribute selects the resolver:

| EntityType | EntityId means | Resolver |
|------------|----------------|----------|
| `Campus` | (ignored) | All campuses with a `Location.Street1` (`CampusUtilities.OrderCampusesByDistance`). Returns an ordered `List<CampusCache>`, nearest-first — **not** a dictionary like the other resolvers. |
| `ParentGroup` | parent group Id | Active, non-archived, public child groups of that group that also have a group-location whose `PostalCode` is non-empty (`GroupUtilities.GetGroupsDestinations`). Groups with no usable location are dropped. |
| `GroupType` | group type Id | Active, non-archived, public groups of that type, same group-location/`PostalCode` filter as `ParentGroup`. |
| `Attribute` | attribute Id | Locations referenced by that attribute's values (each value is parsed as a `Location` Guid; non-Guid/empty values are skipped). |

### Workflow Actions

| Action (ComponentName) | Category | Purpose | Key settings |
|------------------------|----------|---------|--------------|
| `ClosestCampusAction` ("Closest Campus") | SECC > Mapping | Resolve the campus closest to an address and write its Guid to a Campus attribute. | **Origin** (text-or-attribute, Lava), **Campus** (Campus attribute, output) |

The action runs the async lookup synchronously (`Task.Run(...).Wait()`); exceptions are logged to
the workflow action and execution still returns `true`. If no campus distance can be calculated (the
origin can't be geocoded, Azure Maps fails, or the per-minute budget is used up), the action logs
"No campus distance could be calculated for the origin" and leaves the Campus attribute unchanged.

### Models

| Type | Table | Notes |
|------|-------|-------|
| `LocationDistanceStore` | `_org_secc_Mapping_LocationDistanceStore` | Persistent distance cache: `Origin`, `Destination` (both formatted-address strings, indexed), `TravelDistance` (miles), `TravelDuration` (minutes), `CalculatedBy`. `Model<T>`, `ISecured`, `IRockEntity`. |
| `Destination` | — | Transient DTO (not persisted). Holds `EntityId`, `LocationId`, `Address` (lazily resolved from `LocationId` via `LocationService`), optional `Latitude`/`Longitude` (used before any geocode; campuses fill them), and the computed distance/duration. `LavaVisible` on `EntityId`. |

`LocationDistanceStoreService.LoadDurations` checks an in-memory `RockCache` region
(`org.secc.Mapping.LocationDistance`) first, then the `LocationDistanceStore` table, before
`AzureDistanceMatrix` calls the API for anything still uncalculated. New results are written to the
table only (`AddOrUpdate`); the in-memory region is filled the next time `LoadDurations` reads them
from the table.

Origins and destinations are matched case-insensitively and with surrounding spaces trimmed
(`LocationDistanceStoreService.MatchKey`), in the cache, in `LoadDurations` and in `AddOrUpdate`.
The table's SQL collation is case-insensitive, so before this a stored row whose address differed from
the group's address only in letter case was found by SQL but not matched in C#, and was re-requested
from Azure and updated in place on every search. Existing rows keep their stored text.

The **Attribute** resolver drops values whose Location no longer exists (an unmatched Guid gives no
`LocationId`), instead of turning them into a blank-address destination.

The Route Matrix API takes coordinates, not addresses, so `AzureDistanceMatrix` works in two steps:

1. **Coordinates.**
   - The origin (a typed address or zip code) is geocoded with the Azure Maps Geocoding API. A bare
     zip code (`12345` or `12345-6789`) is sent as `postalCode` with `countryRegion=US`, so a zip such
     as 40223 (also a German postal code) resolves in the US. Anything else is sent as `query`, with
     no country: Azure Maps returns 400 when `countryRegion` is combined with `query`.
   - The origin is geocoded before the destination budget is checked. An uncached origin costs 1 unit
     of the per-minute budget, so a stream of unique origins is rate-limited. If Azure can't find it
     (or the call fails), nothing is routed and no destination budget is used. The origin unit and
     the destinations are charged as one request, so a cold search that is the only activity in its
     minute still gets the brake's first-request exemption and can warm the cache. If another search
     charges the brake while the origin is being geocoded, the exemption doesn't apply.
   - The destinations are charged before their coordinates are resolved, so a search the brake
     denies makes no destination geocode calls. Units for destinations that end up with no
     coordinates (never sent to Azure) are given back afterwards, so the count matches what is
     billed.
   - Each destination uses the first coordinates it can find: its own `Latitude`/`Longitude` (campuses
     fill these from `CampusCache.Location`), then its Rock Location's `GeoPoint`, then a cached
     geocode, and only then a geocode of its address.
   - Geocode results are cached in the `org.secc.Mapping.Geocode` `RockCache` region: found
     addresses for 24 hours, addresses Azure can't find for 6 hours.
   - A geocode result counts as **not found** (cached for 6 hours, not routed) when, in
     `features[0].properties` of the Geocoding 2023-06-01 response, `confidence` is `Low`; or
     `matchCodes` contains `Ambiguous` and `confidence` isn't `High`; or `type` is `CountryRegion` or
     `AdminDivision1` (a whole country or state, whose centre point gives a meaningless distance). A
     result with no `confidence` field is used.
   - Destination geocodes run at most **4 at a time**, at most **50 per request**, and stop at a
     **20-second deadline** for the geocoding step (calls still running then are cancelled and not
     logged). Destinations left over are skipped for that request and filled in on later searches,
     once their geocodes are cached. Cached geocodes are always used.
   - After the first failed geocode call (HTTP error or timeout), no new geocode calls start for that
     request (calls already running finish; cached geocodes are still used), so an Azure outage writes
     about one geocode error-log row per request, not one per destination. A rejected key can add a
     second row from the route matrix call.
2. **Route matrix.**
   - One synchronous `POST route/matrix?api-version=2025-01-01` request per batch of up to 100
     destinations, `travelMode: driving`.
   - Only cells with `statusCode` 200 and a destination index, distance and duration are used; an
     incomplete cell is skipped rather than failing the batch. A 2xx response with no `properties.matrix` array is
     logged (status and the first 500 characters of the body) and treated as a failed batch.
   - A cell with a 4xx status (other than 429) means Azure can't route that pair. The origin and
     destination pair is remembered for 24 hours in the `org.secc.Mapping.Unroutable` `RockCache`
     region and left out of later requests, so it isn't billed on every search. 5xx and 429 cells are
     treated as transient and retried next time. Nothing is written to the table for these.
   - Each batch is saved as it comes back. If a batch fails, the rest are skipped and the saved
     batches are kept.

The key is sent in the `subscription-key` header. Versions before 2026-11-30 calculated no distance
with Azure from the Bing-to-Azure switch (Sep 2025) until this fix, for two reasons: they sent the
key in the `Ocp-Apim-Subscription-Key` header, which Azure Maps rejects with 401; and they posted
addresses to the v1 route matrix API, which takes only coordinates and returned 400. If
`AzureMapsKey` is empty, no request is sent, the per-minute budget isn't used, and an error is logged
at most once every 10 minutes.

## Dependencies & Integrations

- **Rock:** `RockContext`, `DefinedValueCache` / `CampusCache` / `GlobalAttributesCache`, `RockCache`,
  `LocationService` / `GroupService` / `GroupLocationService` / `AttributeValueService`, workflow
  engine (`ActionComponent`), Rock REST (`ApiControllerBase`, `[Authenticate]`), plugin migrations,
  EntityFramework 6.
- **Third-party:**
  - Azure Maps **Route Matrix API** (`atlas.microsoft.com/route/matrix`, api-version `2025-01-01`) and
    **Geocoding API** (`atlas.microsoft.com/geocode`, api-version `2023-06-01`). Both use the key from the
    `AzureMapsKey` global attribute; the Azure account is `secc-prod-rock-azure-maps`.
  - Newtonsoft.Json.

## Migrations

Ships Rock plugin migrations under `/Migrations/`:

- `001_Init` — creates `_org_secc_Mapping_LocationDistanceStore` (the distance cache table).
- `002_AddDefinedType` — creates the **Distance Mappable Entities** defined type (under Tools) with
  two attributes: `EntityType` (DDL field; `values` qualifier
  `GroupType^Group Type,ParentGroup^Child Groups of Group,Campus^Campus,Attribute^Address Attribute`)
  and `EntityId` (text field). It seeds four defined values: **Campus** (`EntityType=Campus`),
  **Home Groups** (`GroupType`, EntityId `60`), **Blankenbaker Home Groups** (`ParentGroup`, EntityId
  `820057`), and **Content Channel Attributes** (`Attribute`, EntityId `89281`).

## Observations

*Noticed while documenting — not a full audit.*

- **Improvement:** The `ComputeBrake` per-minute budget counts route-matrix destinations and an
  uncached origin geocode. Destination geocode calls are billed separately and aren't counted. They
  are bounded per request instead (at most 50, see above), and most destinations use stored
  coordinates and cached geocodes.
- **Improvement:** `AzureDistanceMatrix.OrderDestinations` returns **only** destinations where
  `IsCalculated == true`, sorted by `TravelDuration`. Any address Azure can't route (bad/foreign
  address, API failure) is silently dropped from the results rather than reported, so the caller can't
  distinguish "far away" from "couldn't be calculated." Note the sort key is travel *time*, while the
  REST response values are travel *distance* in miles — the two can disagree on ordering.
- **Improvement:** `Destination.Address`'s getter constructs a new `RockContext` and runs a
  `LocationService.Get` on first access — a side effect hidden in a property getter, and one context
  per uncached destination when building large lists.

## Making Changes

- To add a new mappable entity kind, add a `case` in `DistanceController.GetDistance` (and a matching
  resolver) and extend the `EntityType` attribute's DDL `values` qualifier in a new migration; the
  endpoint dispatches purely on the defined value's `EntityType`.
- The Azure Maps request shapes live in `Azure/AzureDistanceMatrix.cs`, including the geocode and
  route-matrix URLs, travel mode, batch size and auth header. Distance is converted to miles and
  duration to minutes there.
- Caching behavior (in-memory region + `LocationDistanceStore` table, and the address matching rule)
  is in `Model/LocationDistanceStoreService.cs`. The geocode and unroutable caches, the geocoding
  limits and the confidence rule are in `Azure/AzureDistanceMatrix.cs`.
- The "Closest Campus" workflow action is MEF-discovered (`[Export(typeof(ActionComponent))]`); see
  [org.secc.Workflow](../org.secc.Workflow/README.md) for the broader library of SECC workflow actions.

Last updated: 2026-12-11
