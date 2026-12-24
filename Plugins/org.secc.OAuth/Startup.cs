// <copyright>
// Copyright Southeast Christian Church
//
// Licensed under the  Southeast Christian Church License (the "License");
// you may not use this file except in compliance with the License.
// A copy of the License should be included with this file.
//
// Unless required by applicable law or agreed to in writing, software
// distributed under the License is distributed on an "AS IS" BASIS,
// WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
// See the License for the specific language governing permissions and
// limitations under the License.
// </copyright>
//
using System;
using System.Linq;
using System.Security.Claims;
using System.Security.Principal;
using System.Web;
using System.Web.Security;
using Microsoft.AspNet.Identity;
using Microsoft.Owin;
using Microsoft.Owin.Security;
using Microsoft.Owin.Security.Cookies;
using Microsoft.Owin.Security.Infrastructure;
using Microsoft.Owin.Security.OAuth;
using org.secc.OAuth.Data;
using org.secc.OAuth.Model;
using Owin;
using Rock;
using Rock.Data;
using Rock.Model;
using Rock.Security;
using Rock.Web.Cache;

namespace org.secc.OAuth
{
    public partial class Startup : Rock.Utility.IRockOwinStartup
    {
        /// <summary>
        /// Specify the startup order (This doesn't matter so return zero)
        /// </summary>
        public int StartupOrder
        {
            get
            {
                return 0;
            }
        }

        /// <summary>
        /// This actually runs the startup for the OAuth implementation in OWIN
        /// </summary>
        /// <param name="app">The OWIN Builder object</param>
        public void OnStartup( IAppBuilder app )
        {

            var settings = GlobalAttributesCache.Value( "OAuthSettings" ).AsDictionary();

            int tokenLifespan = settings["OAuthTokenLifespan"].AsIntegerOrNull() ?? 10;

            // Go ahead and set the .ROCK authentication cookie
            app.Use( async ( context, next ) =>
            {
                SignInRockOidcBearerUser( context );

                await next();
                var cookieName = System.Web.Security.FormsAuthentication.FormsCookieName;
                var userName = context.Authentication?.User?.Identity?.Name;
                if ( !string.IsNullOrWhiteSpace( userName ) )
                {
                    // Set the cookie when there isn't one, when its ticket can't be read or is expired,
                    // or when it belongs to someone else (a web view that kept the last user's cookie).
                    FormsAuthenticationTicket ticket = null;
                    var cookieValue = context.Request.Cookies[cookieName];
                    if ( !string.IsNullOrWhiteSpace( cookieValue ) )
                    {
                        try
                        {
                            ticket = FormsAuthentication.Decrypt( cookieValue );
                        }
                        catch ( Exception )
                        {
                            // Decrypt throws on a damaged cookie or one from another environment. Treat it as missing.
                        }
                    }

                    if ( ticket == null || ticket.Expired || !string.Equals( ticket.Name, userName, StringComparison.OrdinalIgnoreCase ) )
                    {
                        try
                        {
                            Rock.Security.Authorization.SetAuthCookie( userName, false, false );
                        }
                        catch ( System.Web.HttpException )
                        {
                            // Just eat this exception.  It's thrown when headers have already been sent
                        }
                    }
                }

                // Pull the SetCookie header out of Owin and push it into HttpContext so Rock honors it
                if ( context.Response.Headers.GetValueOrNull( "Set-Cookie" ) != null )
                {
                    foreach ( string value in context.Response.Headers.GetValueOrNull( "Set-Cookie" ) )
                    {
                        var cookieParts = value.Split( new[] { '=' }, 2 );
                        if ( cookieParts[0].Contains( DefaultAuthenticationTypes.ApplicationCookie ) )
                        {
                            var cookie = new HttpCookie( cookieParts[0], cookieParts[1] );
                            HttpContext.Current.Response.Cookies.Add( cookie );
                        }
                    }
                }
            } );

            //Enable Application Sign In Cookie
            app.UseCookieAuthentication( new CookieAuthenticationOptions
            {
                AuthenticationType = DefaultAuthenticationTypes.ApplicationCookie,
                AuthenticationMode = AuthenticationMode.Passive,
                LoginPath = new PathString( "/" + settings["OAuthLoginPath"].Trim( '/' ) ),
                LogoutPath = new PathString( "/" + settings["OAuthLogoutPath"].Trim( '/' ) ),
                SlidingExpiration = false,
                ExpireTimeSpan = new TimeSpan( 0, tokenLifespan, 0 )
            } );


            //Setup Authorization Server
            app.UseOAuthAuthorizationServer( new OAuthAuthorizationServerOptions
            {
                AuthorizeEndpointPath = new PathString( "/" + settings["OAuthAuthorizePath"].Trim( '/' ) ),
                AccessTokenExpireTimeSpan = new TimeSpan( 0, tokenLifespan, 0 ),
                TokenEndpointPath = new PathString( "/" + settings["OAuthTokenPath"].Trim( '/' ) ),
                ApplicationCanDisplayErrors = false,
                AllowInsecureHttp = AllowInsecureHttp(),

                //Authorization server provider which controls the lifecycle fo the Authorization Server
                Provider = new OAuthAuthorizationServerProvider
                {
                    OnValidateClientRedirectUri = ValidateClientRedirectUri,
                    OnValidateClientAuthentication = ValidateClientAuthentication,
                    OnGrantResourceOwnerCredentials = GrantResourceOwnerCredentials,
                    OnGrantClientCredentials = GrantClientCredentials,
                },

                //Authorization code provider who creates and receives authorization code
                AuthorizationCodeProvider = new AuthenticationTokenProvider
                {
                    OnCreate = CreateAuthenticationCode,
                    OnReceive = ReceiveAuthenticationCode,
                },

                //Refresh token provider which creates and receives refresh token
                RefreshTokenProvider = new AuthenticationTokenProvider
                {
                    OnCreate = CreateRefreshToken,
                    OnReceive = ReceiveRefreshToken
                }

            } );

            app.UseOAuthBearerAuthentication( new OAuthBearerAuthenticationOptions() );
        }

        #region Rock OpenID Connect Bearer Sign In

        /// <summary>
        /// The claim Rock's OpenID Connect server puts the client id in.
        /// </summary>
        private const string OidcClientIdClaim = "client_id";

        /// <summary>
        /// The claim Rock's OpenID Connect server puts the Rock user name in.
        /// </summary>
        private const string OidcUsernameClaim = "username";

        /// <summary>
        /// The claim Rock's OpenID Connect server puts the person's primary alias guid in.
        /// </summary>
        private const string OidcSubjectClaim = "sub";

        /// <summary>
        /// Signs in the Rock user for a request that carries a valid access token from Rock's
        /// OpenID Connect server (/Auth), the same way a token from this plugin's OAuth server does.
        /// </summary>
        /// <remarks>
        /// Rock's OpenID Connect middleware runs before plugin middleware and validates the bearer
        /// token, but the identity it creates has no name (the access token has no "name" claim).
        /// Rock pages, Lava webhooks and the .ROCK cookie code below all go by the identity name,
        /// so without this the request is treated as anonymous and no .ROCK cookie is set. Web views
        /// opened from a mobile app (such as the Group App) rely on that cookie.
        /// Only clients with "Allow User API Access" turned on are honored, which matches what
        /// Rock's REST API requires for the same tokens.
        /// The login must also still belong to the person the token was issued to (the "sub" claim).
        /// Refresh tokens keep the user name from the first sign in, and a user name can be renamed
        /// or reused, so the user name alone could sign in a different person.
        /// </remarks>
        /// <param name="context">The OWIN context.</param>
        private static void SignInRockOidcBearerUser( IOwinContext context )
        {
            try
            {
                var principal = context.Authentication?.User;
                if ( principal == null || !string.IsNullOrWhiteSpace( principal.Identity?.Name ) )
                {
                    return;
                }

                var oidcIdentity = principal.Identities.FirstOrDefault( i => i.IsAuthenticated
                    && i.HasClaim( c => c.Type == OidcClientIdClaim )
                    && i.HasClaim( c => c.Type == OidcUsernameClaim ) );

                if ( oidcIdentity == null )
                {
                    return;
                }

                var clientId = oidcIdentity.FindFirst( OidcClientIdClaim ).Value;
                var userName = oidcIdentity.FindFirst( OidcUsernameClaim ).Value;

                var personAliasGuid = oidcIdentity.FindFirst( OidcSubjectClaim )?.Value.AsGuidOrNull();

                if ( string.IsNullOrWhiteSpace( clientId ) || string.IsNullOrWhiteSpace( userName ) || personAliasGuid == null )
                {
                    return;
                }

                using ( var rockContext = new RockContext() )
                {
                    var authClient = new AuthClientService( rockContext ).GetByClientId( clientId );
                    if ( authClient == null || !authClient.IsActive || !authClient.AllowUserApiAccess )
                    {
                        return;
                    }

                    var userLogin = new UserLoginService( rockContext ).GetByUserName( userName );
                    if ( userLogin == null
                        || userLogin.IsLockedOut == true
                        || userLogin.IsConfirmed == false
                        || userLogin.IsPasswordChangeRequired == true )
                    {
                        return;
                    }

                    // The token's subject is the person's primary alias guid. Make sure the user name
                    // still belongs to that person.
                    var personId = new PersonAliasService( rockContext ).GetPersonId( personAliasGuid.Value );
                    if ( personId == null || personId != userLogin.PersonId )
                    {
                        return;
                    }

                    var identity = new ClaimsIdentity( oidcIdentity.Claims, oidcIdentity.AuthenticationType, ClaimTypes.Name, ClaimTypes.Role );
                    identity.AddClaim( new Claim( ClaimTypes.Name, userLogin.UserName ) );

                    context.Authentication.User = new ClaimsPrincipal( identity );
                }
            }
            catch ( Exception ex )
            {
                // Never fail the request over this; it just stays anonymous.
                ExceptionLogService.LogException( new Exception( "Could not sign in the user for a Rock OpenID Connect bearer token.", ex ) );
            }
        }

        #endregion

        #region Refresh Token Provider
        private void CreateRefreshToken( AuthenticationTokenCreateContext context )
        {
            var settings = GlobalAttributesCache.Value( "OAuthSettings" ).AsDictionary();
            if ( settings.ContainsKey( "OAuthRefreshTokenLifespan" ) && settings["OAuthRefreshTokenLifespan"].AsInteger() > 0 )
            {
                context.Ticket.Properties.ExpiresUtc = new DateTimeOffset( DateTime.Now.AddHours( settings["OAuthRefreshTokenLifespan"].AsInteger() ) );
            }
            context.SetToken( context.SerializeTicket() );
        }

        private void ReceiveRefreshToken( AuthenticationTokenReceiveContext context )
        {
            context.DeserializeTicket( context.Token );
        }
        #endregion

        #region Authentication Token Provider

        private void CreateAuthenticationCode( AuthenticationTokenCreateContext context )
        {
            context.SetToken( Guid.NewGuid().ToString( "n" ) + Guid.NewGuid().ToString( "n" ) );
            var authToken = new AuthToken
            {
                Token = context.Token,
                Ticket = context.SerializeTicket()
            };
            AuthTokenService.AddToken(authToken);
        }

        private void ReceiveAuthenticationCode( AuthenticationTokenReceiveContext context )
        {
            string value = AuthTokenService.GetTicket(context.Token);
            if (!string.IsNullOrWhiteSpace(value))
            {
                AuthTokenService.DeleteToken(context.Token);
                context.DeserializeTicket(value);
            }
        }
        #endregion


        #region Auth Server Provider
        private System.Threading.Tasks.Task GrantClientCredentials( OAuthGrantClientCredentialsContext context )
        {
            var identity = new ClaimsIdentity( new GenericIdentity( context.ClientId, OAuthDefaults.AuthenticationType ), context.Scope.Select( x => new Claim( "urn:oauth:scope", x ) ) );
            context.Validated( identity );

            return System.Threading.Tasks.Task.FromResult( 0 );
        }

        private System.Threading.Tasks.Task GrantResourceOwnerCredentials( OAuthGrantResourceOwnerCredentialsContext context )
        {
            if ( !string.IsNullOrEmpty( context.UserName ) && !string.IsNullOrEmpty( context.Password ) )
            {
                var rockContext = new RockContext();
                var userLoginService = new UserLoginService( rockContext );
                var userName = context.UserName;

                var userLogin = userLoginService.GetByUserName( userName );
                if ( userLogin != null && userLogin.EntityType != null )
                {
                    var component = AuthenticationContainer.GetComponent( userLogin.EntityType.Name );
                    if ( component != null && component.IsActive
                        && ( !component.RequiresRemoteAuthentication || component.TypeName == "Rock.Security.ExternalAuthentication.SMSAuthentication" ) )
                    {
                        if ( component.Authenticate( userLogin, context.Password ) )
                        {
                            if ( ( userLogin.IsConfirmed ?? true ) && !( userLogin.IsLockedOut ?? false ) )
                            {
                                OAuthContext oAuthContext = new OAuthContext();
                                ClientScopeService clientScopeService = new ClientScopeService( oAuthContext );
                                AuthorizationService authorizationService = new AuthorizationService( oAuthContext );
                                ClientService clientService = new ClientService( oAuthContext );

                                var scopes = ( context.Scope.FirstOrDefault() ?? "" ).Split( ',' );

                                bool scopesApproved = false;
                                Client OAuthClient = clientService.GetByApiKey( context.ClientId.AsGuid() );
                                string[] authorizedScopes = authorizationService.Queryable().Where( a => a.Client.Id == OAuthClient.Id && a.UserLogin.UserName == userName && a.Active == true ).Select( a => a.Scope.Identifier ).ToArray<string>();
                                if ( !clientScopeService.Queryable().Where( cs => cs.ClientId == OAuthClient.Id && cs.Active == true ).Any() ||
                                    ( authorizedScopes != null && scopes.Where( s => !authorizedScopes.Select( a => a.ToLower() ).Contains( s.ToLower() ) ).Count() == 0 ) )
                                {
                                    scopesApproved = true;
                                }

                                if ( scopesApproved )
                                {
                                    var identity = new ClaimsIdentity( new GenericIdentity( userName, OAuthDefaults.AuthenticationType ) );

                                    //only allow claims that have been requested and the client has been authorized for
                                    foreach ( var scope in scopes.Where( s => clientScopeService.Queryable().Where( cs => cs.ClientId == OAuthClient.Id && cs.Active == true ).Select( cs => cs.Scope.Identifier.ToLower() ).Contains( s.ToLower() ) ) )
                                    {
                                        identity.AddClaim( new Claim( "urn:oauth:scope", scope ) );
                                    }
                                    UserLoginService.UpdateLastLogin( new UpdateLastLoginArgs { UserName = userName } );
                                    context.Validated( identity );
                                    return System.Threading.Tasks.Task.FromResult( 0 );
                                }
                                else
                                {
                                    context.Rejected();
                                    context.SetError( "Authentication Error", "All scopes are not authorized for this user." );
                                }
                            }
                            if ( !userLogin.IsConfirmed ?? true )
                            {
                                context.Rejected();
                                context.SetError( "Authentication Error", "Account email is unconfirmed." );
                            }
                            if ( userLogin.IsLockedOut ?? false )
                            {
                                context.Rejected();
                                context.SetError( "Authentication Error", "Account is locked." );
                            }
                        }
                        else
                        {
                            context.Rejected();
                            context.SetError( "Authentication Error", "Invalid Username/Password." );
                        }
                    }
                    else
                    {
                        context.Rejected();
                        context.SetError( "Authentication Error", "Invalid Authentication Configuration." );
                    }
                }
                else
                {
                    context.Rejected();
                    context.SetError( "Authentication Error", "Invalid Username/Password." );
                }
            }
            else
            {
                context.Rejected();
                context.SetError( "Authentication Error", "Invalid Username/Password." );
            }

            return System.Threading.Tasks.Task.FromResult( 0 );
        }

        private System.Threading.Tasks.Task ValidateClientAuthentication( OAuthValidateClientAuthenticationContext context )
        {
            string clientId;
            string clientSecret;

            if ( context.TryGetBasicCredentials( out clientId, out clientSecret ) ||
                context.TryGetFormCredentials( out clientId, out clientSecret ) )
            {

                try
                {
                    ClientService clientService = new ClientService( new OAuthContext() );
                    Client client = clientService.Queryable().Where( c => c.ApiKey.ToString() == clientId && c.ApiSecret.ToString() == clientSecret ).FirstOrDefault();

                    if ( client != null && client.Active )
                    {
                        context.Validated();
                    }
                    else
                    {
                        context.Rejected();
                        context.SetError( "Authentication Error", "Client is not active." );
                    }
                }
                catch ( System.Security.Authentication.AuthenticationException authEx )
                {
                    context.Rejected();
                    context.SetError( "Authentication Error", authEx.Message );
                }


            }
            return System.Threading.Tasks.Task.FromResult( 0 );
        }

        private System.Threading.Tasks.Task ValidateClientRedirectUri( OAuthValidateClientRedirectUriContext context )
        {


            try
            {
                ClientService clientService = new ClientService( new OAuthContext() );
                Client client = clientService.Queryable().Where( c => c.ApiKey.ToString() == context.ClientId ).FirstOrDefault();

                if ( client != null && client.Active )
                {
                    if ( client.CallbackUrl.Equals( context.RedirectUri, StringComparison.OrdinalIgnoreCase ) )
                    {
                        context.Validated();
                    }
                    else
                    {

                        context.Rejected();
                        context.SetError( "Authentication Error", "Incorrect CallbackUrl provided." );
                    }
                }
                else
                {

                    context.Rejected();
                    context.SetError( "Authentication Error", "Invalid Client" );
                }
            }
            catch ( System.Security.Authentication.AuthenticationException authEx )
            {
                context.Rejected();
                context.SetError( "Authentication Error", authEx.Message );
            }


            return System.Threading.Tasks.Task.FromResult( 0 );

        }


        #endregion

        private bool AllowInsecureHttp()
        {
            bool allowInsecure = false;

            var settings = GlobalAttributesCache.Value( "OAuthSettings" ).AsDictionary();
            if ( settings["OAuthRequireSsl"] != null )
            {
                allowInsecure = !settings["OAuthRequireSsl"].AsBoolean();
            }

            return allowInsecure;
        }

    }


}