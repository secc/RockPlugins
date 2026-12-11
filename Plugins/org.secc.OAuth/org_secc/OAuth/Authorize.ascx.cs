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
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Security.Claims;
using System.Web;
using Microsoft.AspNet.Identity;
using Microsoft.Owin.Security;
using Newtonsoft.Json;
using org.secc.OAuth.Data;
using org.secc.OAuth.Model;
using Rock;
using Rock.Attribute;
using Rock.Data;
using Rock.Model;
using Rock.Web.Cache;

namespace RockWeb.Plugins.org_secc.OAuth
{
    /// <summary>
    /// OAuth login prompts user for login credentials.
    /// </summary>
    [DisplayName( "OAuth Authorize" )]
    [Category( "SECC > Security" )]
    [Description( "Check to make sure the user has authorized this OAuth request (or prompt for permissions)." )]


    [TextField( "OAuth Config Attribute Key",
        Description = "The OAuth Configuration Attribute's Key",
        IsRequired = true,
        Order = 0,
        DefaultValue = "OAuthSettings",
        Key = AttributeKeys.OAuthConfigAttributeKey )]

    [CustomEnhancedListField( "Restricted Security Groups",
        "Security groups that are restricted to using certain authentication methods",
        "SELECT g.[Name] AS [Text],	g.[Guid] AS [Value] FROM [Group] g WHERE GroupTypeId = 1 ORDER BY [Name]",
        IsRequired = false,
        Order = 1,
        Key = AttributeKeys.RestrictedSecurityGroups
        )]

    [ComponentsField( "Rock.Security.AuthenticationContainer",
        Name = "Approved Authentication Providers",
        Description = "Authentication providers that are permitted for those in the rescricted security groups",
        IsRequired = false,
        Order = 2,
        Key = AttributeKeys.ApprovedAuthenticationProviders
        )]

    [LinkedPage( "Rejected Authentication Page",
        Description = "Page to send the user to if they are not permitted to authenticate in the manner attempted.",
        Order = 3,
        Key = AttributeKeys.RejectedAuthenticationPage )]

    [TextField( "Acceptable Domain",
        Description = "Domain (eg auth.example.com ) that the user will be redirected to if not used. Helpful for older systems that use the wrong url.",
        Order = 4,
        IsRequired = false,
        Key = AttributeKeys.AcceptableDomain )]

    public partial class Authorize : Rock.Web.UI.RockBlock
    {
        internal static class AttributeKeys
        {
            internal const string OAuthConfigAttributeKey = "OAuthConfigAttributeKey";
            internal const string RestrictedSecurityGroups = "RestrictedSecurityGroups";
            internal const string ApprovedAuthenticationProviders = "ApprovedAuthenticationProviders";
            internal const string RejectedAuthenticationPage = "RejectedAuthenticationPage";
            internal const string AcceptableDomain = "AcceptableDomain";
        }

        internal static class PageParameterKeys
        {
            internal const string ClientId = "client_id";
            internal const string OAuthLogout = "OAuthLogout";
            internal const string OAuthRestore = "OAuthRestore";
        }

        internal static class CookieKeys
        {
            internal const string OAuthQueryString = "OAuthQueryString";
        }


        Dictionary<string, string> OAuthSettings
        {
            get
            {
                return GlobalAttributesCache.Value( GetAttributeValue( "OAuthConfigAttributeKey" ) ).AsDictionary();
            }
        }
        #region Base Control Methods

        /// <summary>
        /// Raises the <see cref="E:System.Web.UI.Control.Init" /> event.
        /// </summary>
        /// <param name="e">An <see cref="T:System.EventArgs" /> object that contains the event data.</param>
        protected override void OnInit( EventArgs e )
        {
            base.OnInit( e );

            if ( OAuthSettings["OAuthRequireSsl"].AsBoolean() && Request.Url.Scheme.ToLower() != "https" )
            {
                throw new Exception( "OAuth requires SSL." );
            }

            CheckAcceptableDomain();
            RestoreQueryString();

            // Log the user out
            if ( !String.IsNullOrEmpty( PageParameter( PageParameterKeys.OAuthLogout ) ) )
            {
                var authentication = HttpContext.Current.GetOwinContext().Authentication;
                authentication.SignOut( DefaultAuthenticationTypes.ApplicationCookie );
                authentication.Challenge( DefaultAuthenticationTypes.ApplicationCookie );
                StoreQueryStringCookie();
                Response.Redirect( GetLoginUrl( Request.RawUrl.Replace( "&OAuthLogout=true", "" ) ) + "&logout=true" );
            }
            if ( IsPostBack )
            {
                if ( !string.IsNullOrEmpty( Request.Form.Get( "__EVENTTARGET" ) ) && Request.Form.Get( "__EVENTTARGET" ) == btnGrant.UniqueID )
                {

                    if ( CurrentUser != null )
                    {
                        OAuthContext context = new OAuthContext();
                        ClientService clientService = new ClientService( context );
                        Client OAuthClient = clientService.GetByApiKey( PageParameter( PageParameterKeys.ClientId ).AsGuid() );
                        if ( OAuthClient != null && OAuthClient.Active == true )
                        {
                            ClientScopeService clientScopeService = new ClientScopeService( context );
                            AuthorizationService authorizationService = new AuthorizationService( context );

                            foreach ( var clientScope in clientScopeService.Queryable().Where( cs => cs.ClientId == OAuthClient.Id && cs.Active == true ).Select( cs => cs.Scope ) )
                            {
                                var authorization = authorizationService.Queryable().Where( a => a.Client.Id == OAuthClient.Id && a.UserLoginId == CurrentUser.Id && a.ScopeId == clientScope.Id ).FirstOrDefault();
                                if ( authorization == null )
                                {
                                    authorization = new org.secc.OAuth.Model.Authorization();
                                    authorizationService.Add( authorization );
                                }
                                authorization.Active = true;
                                authorization.ClientId = OAuthClient.Id;
                                authorization.UserLoginId = CurrentUser.Id;
                                authorization.ScopeId = clientScope.Id;
                            }
                            context.SaveChanges();
                            Response.Redirect( Request.RawUrl );
                        }
                    }
                }
            }
        }

        private void CheckAcceptableDomain()
        {
            var acceptableDomain = GetAttributeValue( AttributeKeys.AcceptableDomain );

            if ( acceptableDomain.IsNullOrWhiteSpace() )
            {
                return;
            }

            var currentDomain = Request.Url.Host;
            if ( currentDomain.ToLower() != acceptableDomain.ToLower() )
            {
                var newUrl = "https://" + acceptableDomain + Request.RawUrl;
                Response.Redirect( newUrl, true );
            }
        }

        /// <summary>
        /// Raises the <see cref="E:System.Web.UI.Control.Load" /> event.
        /// </summary>
        /// <param name="e">The <see cref="T:System.EventArgs" /> object that contains the event data.</param>
        protected override void OnLoad( EventArgs e )
        {
            base.OnLoad( e );

            var authentication = HttpContext.Current.GetOwinContext().Authentication;

            if ( IsAuthenticationNotPermitted() )
            {
                Rock.Security.Authorization.SignOut();
                authentication.SignOut( "OAuth" );
                authentication.SignOut( DefaultAuthenticationTypes.ApplicationCookie );
                NavigateToLinkedPage( AttributeKeys.RejectedAuthenticationPage );
                return;
            }

            var ticket = authentication.AuthenticateAsync( DefaultAuthenticationTypes.ApplicationCookie ).Result;
            var identity = ticket != null ? ticket.Identity : null;
            string userName = null;
            string[] authorizedScopes = null;
            var scopes = ( Request.QueryString.Get( "scope" ) ?? "" ).Split( ' ' );
            bool scopesApproved = false;

            //The user is logged in but does not have OAuth identity
            if ( CurrentUser != null && identity == null )
            {
                CreateOAuthIdentity( authentication );
                Response.Redirect( Request.RawUrl, true );
            }
            //The user is not logged in and does not have OAuth identity
            else if ( identity == null )
            {
                authentication.Challenge( DefaultAuthenticationTypes.ApplicationCookie );
                //Send them off to log in
                StoreQueryStringCookie();
                Response.Redirect( GetLoginUrl( Request.RawUrl ), true );
            }
            //The user has an OAuth identity
            else
            {
                OAuthContext context = new OAuthContext();
                ClientService clientService = new ClientService( context );
                Client OAuthClient = clientService.GetByApiKey( PageParameter( PageParameterKeys.ClientId ).AsGuid() );
                if ( OAuthClient != null )
                {
                    ClientScopeService clientScopeService = new ClientScopeService( context );

                    userName = identity.Name;
                    AuthorizationService authorizationService = new AuthorizationService( context );

                    authorizedScopes = authorizationService.Queryable().Where( a => a.Client.Id == OAuthClient.Id && a.UserLogin.UserName == identity.Name && a.Active == true ).Select( a => a.Scope.Identifier ).ToArray<string>();
                    if ( !clientScopeService.Queryable().Where( cs => cs.ClientId == OAuthClient.Id && cs.Active == true ).Any() ||
                        ( authorizedScopes != null && scopes.Where( s => !authorizedScopes.Select( a => a.ToLower() ).Contains( s.ToLower() ) ).Count() == 0 ) )
                    {
                        scopesApproved = true;
                    }

                    if ( scopesApproved )
                    {
                        identity = new ClaimsIdentity( identity.Claims, "Bearer", identity.NameClaimType, identity.RoleClaimType );

                        //only allow claims that have been requested and the client has been authorized for
                        foreach ( var scope in scopes.Where( s => clientScopeService.Queryable().Where( cs => cs.ClientId == OAuthClient.Id && cs.Active == true ).Select( cs => cs.Scope.Identifier.ToLower() ).Contains( s.ToLower() ) ) )
                        {
                            identity.AddClaim( new Claim( "urn:oauth:scope", scope ) );
                        }
                        authentication.SignIn( identity );
                    }
                    else
                    {
                        rptScopes.DataSource = clientScopeService.Queryable().Where( cs => cs.ClientId == OAuthClient.Id && cs.Active == true ).Select( s => s.Scope ).ToList();
                        rptScopes.DataBind();
                    }

                    lClientName.Text = OAuthClient.ClientName;
                    lClientName2.Text = OAuthClient.ClientName;
                    lUsername.Text = CurrentUser.Person.FullName + " (" + userName + ")";
                    hlLogout.NavigateUrl = Request.RawUrl + "&OAuthLogout=true";
                }
                else
                {
                    throw new Exception( "Invalid Client ID for OAuth authentication." );
                }
            }
        }

        /// <summary>
        /// Gets the login page URL with a ReturnUrl that brings the user back to the authorize request.
        /// </summary>
        /// <remarks>
        /// The login page may have a Redirect Page set for external logins (such as Office 365),
        /// and that setting overrides any ReturnUrl. Without a ReturnUrl here, the only way back was
        /// the OAuthQueryString cookie replayed by the OAuth Session Restorer, which made that
        /// Redirect Page necessary. Passing the ReturnUrl lets the Redirect Page be cleared so that
        /// other flows that send users to the same login page (such as Rock's OpenID Connect
        /// /Auth/Authorize) also get back to where they started. The cookie is still written so the
        /// restorer keeps working while the Redirect Page is set.
        ///
        /// The return URL is encoded twice, the same way Rock encodes it when it sends a user to a
        /// site's login page, because Login (Legacy) and SMS Login decode it twice before redirecting.
        ///
        /// Login (Legacy) sends the user to the home page instead when the decoded return URL
        /// contains one of the characters it screens for (a colon outside of http:// or https://,
        /// such as a port or a custom scheme in redirect_uri, or any of the others). For those
        /// requests the ReturnUrl is this page with only the OAuthRestore parameter, and the page
        /// puts the query string back from the OAuthQueryString cookie when the user returns.
        /// </remarks>
        /// <param name="authorizeUrl">The authorize request to return to, as a site-relative URL.</param>
        /// <returns>The login page URL.</returns>
        private string GetLoginUrl( string authorizeUrl )
        {
            if ( !IsAcceptedByLoginBlock( authorizeUrl ) )
            {
                authorizeUrl = authorizeUrl.Split( '?' )[0] + "?" + PageParameterKeys.OAuthRestore + "=true";
            }

            var returnUrl = Server.UrlEncode( Server.UrlEncode( authorizeUrl ) );
            return OAuthSettings["OAuthLoginPath"] + "?ReturnUrl=" + returnUrl;
        }

        /// <summary>
        /// Checks a return URL the same way Rock's Login (Legacy) block does before it redirects.
        /// </summary>
        /// <param name="url">The return URL.</param>
        /// <returns><c>true</c> if Login (Legacy) will redirect to the URL.</returns>
        private static bool IsAcceptedByLoginBlock( string url )
        {
            var decodedUrl = ( url.GetFullyUrlDecodedValue() ?? string.Empty )
                .Replace( "https://", string.Empty )
                .Replace( "http://", string.Empty );

            return decodedUrl.IndexOfAny( new char[] { '<', '>', ':', '*' } ) < 0;
        }

        /// <summary>
        /// Puts the authorize query string back from the OAuthQueryString cookie when the login
        /// page returns the user with only the OAuthRestore parameter.
        /// </summary>
        private void RestoreQueryString()
        {
            if ( PageParameter( PageParameterKeys.OAuthRestore ).IsNullOrWhiteSpace() )
            {
                return;
            }

            var cookie = Request.Cookies[CookieKeys.OAuthQueryString];
            if ( cookie == null || cookie.Value.IsNullOrWhiteSpace() )
            {
                return;
            }

            Dictionary<string, string> parameters;
            try
            {
                parameters = JsonConvert.DeserializeObject<Dictionary<string, string>>( cookie.Value );
            }
            catch ( JsonException )
            {
                return;
            }

            // Skip the keys that only steer this block. A cookie holding OAuthRestore would
            // otherwise send the user back here forever.
            parameters = parameters?
                .Where( p => !IsBlockOnlyParameter( p.Key ) )
                .ToDictionary( p => p.Key, p => p.Value );

            if ( parameters == null || !parameters.Any() )
            {
                return;
            }

            var query = parameters.Select( p => Server.UrlEncode( p.Key ) + "=" + Server.UrlEncode( p.Value ?? string.Empty ) );
            Response.Redirect( Request.RawUrl.Split( '?' )[0] + "?" + string.Join( "&", query ), true );
        }

        private void StoreQueryStringCookie()
        {
            var queryString = Request.QueryString;
            Dictionary<string, string> queryDict = new Dictionary<string, string>();

            foreach ( var key in queryString.AllKeys )
            {
                // A key with no "=" (like "&foo") comes through as null and isn't part of the
                // authorize request.
                if ( IsBlockOnlyParameter( key ) )
                {
                    continue;
                }

                queryDict[key] = queryString[key];
            }

            var serializedQuery = JsonConvert.SerializeObject( queryDict );

            HttpCookie clientCookie = new HttpCookie( CookieKeys.OAuthQueryString );
            clientCookie.Value = serializedQuery;
            this.Page.Response.Cookies.Set( clientCookie );
        }

        /// <summary>
        /// Returns true for query keys that aren't part of the authorize request: blank keys and
        /// the OAuthLogout and OAuthRestore keys, which only steer this block.
        /// </summary>
        private static bool IsBlockOnlyParameter( string key )
        {
            return key.IsNullOrWhiteSpace()
                || string.Equals( key, PageParameterKeys.OAuthLogout, StringComparison.OrdinalIgnoreCase )
                || string.Equals( key, PageParameterKeys.OAuthRestore, StringComparison.OrdinalIgnoreCase );
        }

        private bool IsAuthenticationNotPermitted()
        {
            if ( CurrentUser == null )
            {
                return false;
            }

            RockContext rockContext = new RockContext();
            GroupService groupService = new GroupService( rockContext );
            var restrictedGroupGuids = GetAttributeValues( AttributeKeys.RestrictedSecurityGroups ).Select( g => g.AsGuid() ).ToList();

            var isMember = groupService.Queryable()
                .Where( g => restrictedGroupGuids.Contains( g.Guid ) )
                .SelectMany( g => g.Members )
                .Where( gm => gm.PersonId == CurrentUser.PersonId )
                .Any();

            if ( isMember )
            {
                var permittedAuthMethods = GetAttributeValues( AttributeKeys.ApprovedAuthenticationProviders ).ToList();
                if ( !permittedAuthMethods.Select( m => m.AsGuid() ).Contains( CurrentUser.EntityType.Guid ) )
                {
                    LogException( new Exception( "User Tried Non Valid Method Of Auth", new Exception( "Permitted: " + string.Join( ",", permittedAuthMethods ) + " | Tried: " + CurrentUser.EntityType.Guid ) ) );
                    return true;
                }

            }
            return false;
        }

        #endregion

        private void CreateOAuthIdentity( IAuthenticationManager authentication )
        {
            List<Claim> claims = new List<Claim>
            {
                new Claim(ClaimsIdentity.DefaultNameClaimType, CurrentUser.UserName),
                new Claim("First_Name", CurrentUser.Person.FirstName),
                new Claim("Nick_Name", CurrentUser.Person.NickName),
                new Claim("Last_Name", CurrentUser.Person.LastName),
            };

            authentication.SignIn(
                new AuthenticationProperties { IsPersistent = true },
                new ClaimsIdentity( claims.ToArray(), DefaultAuthenticationTypes.ApplicationCookie ) );
        }

        protected void btnGrant_Click( object sender, EventArgs e )
        {
        }
    }
}
