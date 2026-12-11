# org.secc.OAuth

> A self-hosted **OAuth 2.0 authorization server** for Rock — issues tokens against Rock `UserLogin` credentials, with admin-managed clients/scopes and a small set of profile REST endpoints.

> **Doc tier: deep.** This plugin is externally-facing security infrastructure (it stands up an OWIN OAuth authorization server inside Rock and brokers credentials), so it's documented at the deeper technical tier — token flow, the OWIN provider contract, config attributes, and edge cases. Most SECC plugins use the lighter standard tier.

## Overview

OAuth turns Rock into its own OAuth 2.0 provider. It wires an OWIN authorization server into the Rock pipeline at startup, hosts a login/authorize/logout portal on a dedicated Rock site, and lets staff register **clients** (API key/secret + callback URL) and **scopes** through an admin block. Third-party apps send users to the Authorize page, the user signs in with their Rock credentials and consents to scopes, and the app exchanges the resulting code for a bearer token it can use against the `api/oauth/*` endpoints (or any Rock REST endpoint). It also ships "service provider" blocks so one Rock instance can act as an OAuth *client* of another (auth chaining / SSO between Rock sites).

## Project Info

- **Project file:** `org.secc.OAuth.csproj`
- **Root namespace:** `org.secc.OAuth`
- **Target framework:** .NET Framework 4.7.2
- **Deploys to:** `RockWeb/bin/` (assembly + `Microsoft.Owin.Security.OAuth/Cookies`, `System.Web.Http.Owin`, `Microsoft.AspNet.Identity.Core`, `DotNetOpenAuth*`) and `RockWeb/Plugins/org_secc/` (block markup)

## Project Layout

```
/                       Startup.cs — IRockOwinStartup hook that builds the OAuth server; OAuthClient.cs — client-side helper
/Data/                  OAuthContext (EF DbContext on RockContext) + base OAuthService<T>
/Model/                 Client, Scope, ClientScope, Authorization entities + services; AuthToken + AuthTokenService (sproc-backed code storage)
/Rest/Controllers/      OAuthController — api/oauth/* profile + family endpoints (bearer-gated)
/Utilities/             TokenResponse — DTO for deserializing a token endpoint response
/Migrations/            Rock plugin migrations (tables, OAuth site/pages, admin page, Family/Profile scopes, token storage, sample-client deactivation)
/org_secc/OAuth/        UI blocks (.ascx + .ascx.cs): Authorize, Login, Logout, Configuration, OAuthServiceProvider, OAuthRestorer, AuthLogout
/org.secc.OAuth.Tests/  xunit tests that run migrations 4-6 against a temporary SQL Server database
```

## How the OAuth Server Works

`Startup` implements `Rock.Utility.IRockOwinStartup`; Rock calls `OnStartup(IAppBuilder)` and the plugin registers cookie auth, an OAuth authorization server, and bearer authentication onto the OWIN pipeline. Endpoint paths and lifespans come from the `OAuthSettings` global attribute (a key/value list).

```mermaid
flowchart TD
    A[Client app redirects user to /OAuth/Authorize] --> B[Authorize block]
    B --> C{User logged in?<br/>OAuth identity?}
    C -->|no| D[/OAuth/Login block<br/>validates Rock UserLogin/]
    D --> B
    C -->|yes, scopes not yet granted| E[Show scope consent<br/>rptScopes; user clicks Grant]
    E --> F[Persist Authorization rows<br/>per client+scope]
    F --> B
    C -->|yes, scopes approved| G[OWIN issues authorization code<br/>CreateAuthenticationCode]
    G --> H[(AuthToken sproc storage<br/>_org_secc_OAuth_Token)]
    G --> I[Redirect to client CallbackUrl with code]
    I --> J[Client POSTs code to /OAuth/Token<br/>Basic auth = ApiKey:ApiSecret]
    J --> K[ValidateClientAuthentication<br/>+ ReceiveAuthenticationCode]
    K --> L[Bearer access token returned]
    L --> M[Client calls api/oauth/profile etc.<br/>HostAuthenticationFilter Bearer]
```

**Conventions / contracts:**
- **Startup ordering** is `0` (does not matter). The hook runs `app.UseCookieAuthentication`, `app.UseOAuthAuthorizationServer`, and `app.UseOAuthBearerAuthentication`.
- The OWIN `OAuthAuthorizationServerProvider` delegates drive the server lifecycle: `OnValidateClientRedirectUri`, `OnValidateClientAuthentication`, `OnGrantResourceOwnerCredentials`, `OnGrantClientCredentials` (all in `Startup`).
- **Authorization codes** are generated as two concatenated GUIDs and persisted via `AuthTokenService` (stored procedures `_org_secc_OAuth_spAddToken/spGetTicket/spDeleteToken`); a code is single-use — `ReceiveAuthenticationCode` deletes it on consumption.
- **Refresh tokens** are serialized OWIN tickets with an optional lifespan from `OAuthRefreshTokenLifespan` (hours).
- **Scopes** are carried as `urn:oauth:scope` claims. A request only gets the intersection of requested scopes and the client's active `ClientScope` rows.
- **Credential validation** reuses Rock's `AuthenticationContainer` components — the same providers Rock uses for normal login (password, SMS, etc.), respecting `IsConfirmed` / `IsLockedOut`.
- **`.ROCK` cookie from bearer tokens.** The first middleware in `OnStartup` turns any request whose OWIN user has a name into a Rock forms login (`.ROCK` cookie). Mobile-app web views (e.g. the Group App) depend on this: the app calls a Rock URL with its bearer token and the web view keeps the cookie. The cookie is set again when the request already carries a `.ROCK` cookie that is expired, unreadable or for a different user, so a web view that kept the last user's cookie switches to the token's user.
- **Rock OpenID Connect tokens are honored too.** Tokens from Rock's own OIDC server (`/Auth/*`) are validated by Rock before plugin middleware runs, but their identity has no name. `SignInRockOidcBearerUser` maps the token's `username` claim to the Rock user, so these tokens get the same sign-in and `.ROCK` cookie as this plugin's tokens. It only does so when all of these hold:
  - The token's client (`AuthClient`) is active and has `AllowUserApiAccess` on. Rock 1.16 has no setting for this on the OpenID Connect Clients page; set it in the database: `UPDATE [AuthClient] SET [AllowUserApiAccess] = 1 WHERE [ClientId] = '<client id>'`. New clients default to off.
  - The login exists, is confirmed, is not locked out and doesn't need a password change.
  - The login still belongs to the person in the token's `sub` claim (their primary alias guid). A user name that was renamed or reused doesn't sign in someone else.
  - Limits: the `.ROCK` cookie lasts for the forms timeout in `web.config`, not the token's lifetime, and it is not a two-factor login, so a person whose protection profile requires two-factor is sent to the login page.
- Entities are EF models on a dedicated `OAuthContext` that shares the `RockContext` connection but has its EF initializer set to `null` (no auto-migration).

## Components

### REST Endpoints

Routes registered via `IHasCustomHttpRoutes`. The controller suppresses default host auth and applies a `HostAuthenticationFilter` for `OAuthDefaults.AuthenticationType` (bearer).

| Route | Method | Scope required | Purpose |
|-------|--------|----------------|---------|
| `api/oauth/userlogin` | GET (bearer) | — | Returns `{ "Value": <username> }` for the token's current user. |
| `api/oauth/profile` | GET (bearer) | `profile` | Returns a `Profile` (name, gender, birthdate, email, previous person ids). |
| `api/oauth/family` | GET (bearer) | `family` | Returns the user's family members, each with role + `Profile`. |

The token (`/OAuth/Token`) and authorize (`/OAuth/Authorize`) endpoints are **OWIN** endpoints registered in `Startup`, not MVC/WebApi routes — their paths are configured by `OAuthSettings`.

### Blocks

Categories in Rock: **SECC > Security** and **SECC > OAuth**.

| Block | Category | Purpose |
|-------|----------|---------|
| OAuth Configuration | SECC > Security | Admin page: edit `OAuthSettings`, manage clients (key/secret/callback/scopes) and scopes. |
| OAuth Authorize | SECC > Security | The authorization endpoint UI — consent/scope grant, restricted-group auth enforcement. |
| OAuth Login | SECC > Security | Username/password login during the OAuth flow (issues the OWIN application cookie). |
| OAuth Logout | SECC > Security | Signs the user out of the OAuth (OWIN) session. |
| OAuth Service Provider | SECC > OAuth | Makes *this* Rock an OAuth **client** of another provider (kicks off the code flow, exchanges the code, logs the user in). |
| OAuth Session Restorer | SECC > OAuth | Replays a stored `OAuthQueryString` cookie back into the Authorize page (auth chaining). |
| Auth Logout | SECC > OAuth | Chained logout: signs out locally then forwards to an upstream provider's logout URL. |

#### OAuth Configuration  *(SECC > Security)*
Keys in **bold** are the block attribute keys.

| Setting | Type | Notes |
|---------|------|-------|
| **OAuthConfigAttributeKey** | text (default `OAuthSettings`) | Which global attribute holds the server settings. |
| **OAuthSite** | site (default `1`) | The OAuth portal site whose page routes populate the path dropdowns. |

Saving writes the route/SSL/lifespan choices back into the `OAuthSettings` global attribute and flushes the attribute + global caches.

#### OAuth Authorize  *(SECC > Security)*
| Setting | Type | Notes |
|---------|------|-------|
| **OAuthConfigAttributeKey** | text, required (default `OAuthSettings`) | Server settings source. |
| **RestrictedSecurityGroups** | enhanced-list (groups) | Members of these groups are limited to specific auth providers. |
| **ApprovedAuthenticationProviders** | components (`AuthenticationContainer`) | Auth providers permitted for restricted-group members. |
| **RejectedAuthenticationPage** | linked page | Where to send a restricted user who used a disallowed method. |
| **AcceptableDomain** | text | If set and the request host differs, redirects to `https://<domain>` (fixes legacy bad URLs). |

When the user isn't signed in, the block sends them to `OAuthLoginPath` with a `ReturnUrl` pointing back to the authorize request. The return URL is encoded twice, the same way Rock encodes it for its own login redirects, because Login (Legacy) and SMS Login decode it twice. The plugin's own **OAuth Login** block accepts it either way. Rock's newer Obsidian **Login** block decodes the return URL completely, which loses escaped characters inside `state` or `redirect_uri`, so keep Login (Legacy) on the OAuth login page. The logout link on the consent screen builds its login URL the same way.

The block also writes the authorize query string to the `OAuthQueryString` cookie. Login (Legacy) sends the user to the home page when a return URL contains `<`, `>`, `*`, or a `:` that isn't part of `http://` or `https://` (a port or a custom scheme in `redirect_uri`, for example). For those requests the `ReturnUrl` is the authorize page with only `OAuthRestore=true`, and the block puts the query string back from the cookie when the user returns. The **OAuth Session Restorer** reads the same cookie.

Because of the `ReturnUrl`, the login page's Login (Legacy) block for external providers doesn't need a **Redirect Page** pointing at the restorer. That setting overrides the `ReturnUrl` for external logins, so leaving it set sends other flows that share the login page (such as Rock's OpenID Connect `/Auth/Authorize`) to the restorer instead of back to where they started.

#### OAuth Login  *(SECC > Security)*
Mirrors Rock's stock login block: **NewAccountPage**, **HelpPage**, **ConfirmCaption**, **ConfirmationPage**, **ConfirmAccountTemplate**, **LockedOutCaption**, **HideNewAccount**, **NewAccountButtonText**, **PromptMessage**. On success it sets the Rock auth cookie and creates the OWIN OAuth identity (name + first/nick/last name claims).

#### OAuth Service Provider  *(SECC > OAuth)*
| Setting | Type | Notes |
|---------|------|-------|
| **OAuthClient** | dropdown (from `_org_secc_OAuth_Client`) | The client record (key/secret/callback) used against the upstream provider. |
| **AuthorizationURI** | text | Upstream authorize endpoint. |
| **TokenURI** | text | Upstream token endpoint. |
| **UserLoginEndpoint** | text | Upstream `api/oauth/userlogin`-style endpoint used to resolve the username. |

### Data Model

The four EF entities below are `DbSet`s on `OAuthContext` and each is a `Rock.Data.Model<T>` implementing `Rock.Security.ISecured`. `AuthToken` is **not** on the context and is **not** `ISecured` — it's a plain `internal` POCO accessed only via stored procedures:

| Entity | Table | On `OAuthContext`? | Notes |
|--------|-------|--------------------|-------|
| `Client` | `_org_secc_OAuth_Client` | yes | ClientName, ApiKey (Guid), ApiSecret (Guid), CallbackUrl, Active. |
| `Scope` | `_org_secc_OAuth_Scope` | yes | Identifier, Description, Active. |
| `ClientScope` | `_org_secc_OAuth_ClientScope` | yes | Which scopes a client may request (Active). |
| `Authorization` | `_org_secc_OAuth_Authorization` | yes | A user's per-client, per-scope consent (Active). |
| `AuthToken` | `_org_secc_OAuth_Token` | no (sproc-backed) | Authorization-code storage; `internal` POCO, not `ISecured`, accessed only via `AuthTokenService` sprocs. |

## Dependencies & Integrations

- **Rock:** `IRockOwinStartup`, `RockContext`, `UserLoginService` / `AuthenticationContainer`, `Rock.Security.Authorization`, `GlobalAttributesCache`, `RockBlock`, Rock REST (`IHasCustomHttpRoutes`), plugin migrations.
- **Third-party:** OWIN / Katana (`Microsoft.Owin.Security.OAuth`, `.Cookies`), `Microsoft.AspNet.Identity.Core`, `DotNetOpenAuth.OAuth2` (the client-side `WebServerClient` in `OAuthClient`), `Newtonsoft.Json`, EntityFramework 6.
- **Cross-plugin:** none required at build time.

## Migrations

Ships Rock plugin migrations under `/Migrations/`:

- `201605171249414_InitialCreate` — the four OAuth tables (Client, Scope, ClientScope, Authorization).
- `201605201037000_CreatePlugin` — `OAuthSettings` global attribute, the OAuth **site**, portal/login/authorize/logout pages + routes, and the portal blocks.
- `201605271634000_CreateAdminPage` — the **OAuth Configuration** admin page/block under Rock RMS.
- `201605311211000_CreateClientScopes` — the `Family` and `Profile` scopes.
- `202507111500_CreateTokenStorage` — `_org_secc_OAuth_Token` table + `spAddToken`/`spGetTicket`/`spDeleteToken` stored procedures for authorization-code storage.
- `202610281539_DeactivateLocalhostTestClient` — deactivates active clients named *Localhost Test* with callback `https://localhost:44300/`, the sample client that earlier versions of `CreateClientScopes` created, and active clients with that sample client's ApiKey and ApiSecret, whatever their name or callback. Clients are created on the **OAuth Configuration** page.

## Edge Cases & Constraints

- **SSL is enforced two ways.** `Startup` passes `AllowInsecureHttp = !OAuthRequireSsl`, and the Authorize block throws `"OAuth requires SSL."` on non-HTTPS when `OAuthRequireSsl` is true. Turning SSL off is a deliberate, global toggle in `OAuthSettings`.
- **Authorization codes are single-use and server-stored.** `ReceiveAuthenticationCode` deletes the row on use; there is no built-in expiry/cleanup of unconsumed `_org_secc_OAuth_Token` rows (worth a janitor job if codes are abandoned often).
- **Default `OAuthSettings` seed has a duplicate key.** The migration default string contains `OAuthTokenPath` twice (`/OAuth/Logout` then `/OAuth/Token`) and no `OAuthRefreshTokenLifespan`; values are normally corrected through the Configuration block on first save.
- **Service-provider block needs a session.** `OAuthServiceProvider.OnInit` sets a dummy `Session["MockData"]` to guarantee a session exists before DotNetOpenAuth prepares the user-authorization request.

## Observations

*Noticed while documenting — not a full audit.*

- **Improvement:** `OAuthContext`, `RockContext`, and the various services are newed up per request/method (and several per call inside `GrantResourceOwnerCredentials`). Fine for an auth path, but the repeated `clientScopeService.Queryable()...` calls in the grant/authorize loops re-query the same client scopes multiple times.
- **Improvement:** `AuthToken`/`AuthTokenService` bypass EF and call raw sprocs; the rest of the model uses `OAuthContext`. Two storage idioms in one plugin — intentional (the token table was added much later, in the 2025 migration) but worth a note for maintainers.

## Extending

To register a new bearer-protected endpoint, add an action to the partial `OAuthController` and gate it on a scope claim:

```csharp
// Rest/Controllers/OAuthController.Partial.cs
[System.Web.Http.Route( "api/oauth/giving" )]
public HttpResponseMessage GetGiving()
{
    var id = ( ClaimsIdentity ) User.Identity;
    if ( id == null || !id.Claims.Any( c => c.Type == "urn:oauth:scope" && c.Value.ToLower() == "giving" ) )
    {
        return ControllerContext.Request.CreateResponse( HttpStatusCode.Forbidden, "Forbidden" );
    }
    var currentUser = UserLoginService.GetCurrentUser();
    // … build and return the payload …
    return ControllerContext.Request.CreateResponse( HttpStatusCode.OK, /* dto */ null );
}
```

Then create a matching **Scope** (Identifier `giving`) in the OAuth Configuration block and add it to each client that should be allowed to request it. No code change is needed to wire scopes to clients — that's all admin data.

## Making Changes

- Server behavior (token lifespans, grant logic, scope claim handling) lives in `Startup.cs`; endpoint paths and SSL are data in the `OAuthSettings` global attribute, edited via the **OAuth Configuration** block (`org_secc/OAuth/Configuration.ascx.cs`).
- Consent UI and scope-grant persistence are in `org_secc/OAuth/Authorize.ascx.cs`; the login screen is `Login.ascx.cs`.
- New tables, pages, or seed clients/scopes belong in a new numbered migration under `/Migrations/` — don't hand-edit migrations that have already run.
- Each `org.secc.OAuth.Tests` test that runs a migration creates a temporary database on `(localdb)\MSSQLLocalDB`, or on the SQL Server named by `ORG_SECC_TEST_SQLSERVER`, and drops it when the test finishes. Building the tests with MSBuild from the command line builds the plugin with `CopyToRockWeb=false`, so nothing is copied into RockWeb.
- For Rock-acting-as-client (SSO between sites), configure the **OAuth Service Provider** block and `OAuthClient.cs`; pair with **OAuth Session Restorer** / **Auth Logout** for chained login/logout.

---

**Last updated:** 2026-12-08
