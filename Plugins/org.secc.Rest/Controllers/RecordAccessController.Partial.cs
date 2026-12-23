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
using System.Collections.Generic;
using System.Data.Entity;
using System.Linq;
using System.Web.Http;
using Rock;
using Rock.Data;
using Rock.Model;
using Rock.Rest;
using Rock.Rest.Filters;
using Rock.Security;

namespace org.secc.Rest.Controllers
{
    /// <summary>
    /// Answers "which of these records may the caller view?" using Rock's own security rules,
    /// for API clients that show records to people.
    /// </summary>
    [Rock.SystemGuid.RestControllerGuid( "38B7B67F-8668-4BA6-9191-BD3FECBDB720" )]
    public partial class RecordAccessController : ApiControllerBase
    {
        /// <summary>The most ids one request may ask about.</summary>
        public const int MaxIds = 200;

        /// <summary>
        /// Gets the ids, out of the ones asked about, that the caller may view. A record that doesn't
        /// exist is left out the same way as one the caller can't view.
        /// </summary>
        /// <param name="entityType">Group, ConnectionOpportunity, ConnectionRequest or RegistrationInstance (any letter case).</param>
        /// <param name="ids">Comma-separated record ids, at most <see cref="MaxIds"/>.</param>
        /// <returns></returns>
        [HttpGet]
        [Authenticate, Secured]
        [System.Web.Http.Route( "api/org.secc/RecordAccess/{entityType}" )]
        [Rock.SystemGuid.RestActionGuid( "5F4F0605-89AD-441E-A8CF-C03EB604495D" )]
        public IHttpActionResult GetViewableIds( string entityType, [FromUri] string ids = null )
        {
            var person = GetPerson();
            if ( person == null )
            {
                return Unauthorized();
            }

            if ( !TryParseIds( ids, out var recordIds ) )
            {
                return BadRequest( $"ids must be 1 to {MaxIds} comma-separated record ids." );
            }

            using ( var rockContext = CreateRockContext() )
            {
                var records = LoadRecords( rockContext, entityType, recordIds );
                if ( records == null )
                {
                    return BadRequest( "entityType must be Group, ConnectionOpportunity, ConnectionRequest or RegistrationInstance." );
                }

                var viewableIds = records
                    .Where( r => r.IsAuthorized( Authorization.VIEW, person ) )
                    .Select( r => r.Id )
                    .OrderBy( id => id )
                    .ToList();

                return Ok( new RecordAccessResult { ViewableIds = viewableIds } );
            }
        }

        /// <summary>
        /// Reads the ids query value. Fails on a blank list, anything that isn't a positive whole
        /// number, or more than <see cref="MaxIds"/> different ids.
        /// </summary>
        public static bool TryParseIds( string ids, out List<int> recordIds )
        {
            recordIds = new List<int>();
            if ( ids.IsNullOrWhiteSpace() )
            {
                return false;
            }

            var distinctIds = new HashSet<int>();
            foreach ( var part in ids.Split( ',' ) )
            {
                var id = part.AsIntegerOrNull();
                if ( !id.HasValue || id.Value <= 0 )
                {
                    return false;
                }

                distinctIds.Add( id.Value );
                if ( distinctIds.Count > MaxIds )
                {
                    return false;
                }
            }

            recordIds = distinctIds.ToList();
            return true;
        }

        /// <summary>Creates the context used through the last authorization check.</summary>
        protected virtual RockContext CreateRockContext() => new RockContext();

        /// <summary>
        /// Loads the records to check, or null when the entity type isn't supported. The records stay
        /// attached to their context because Rock's checks walk up to parents (parent group,
        /// connection type, registration template) that may load on demand.
        /// </summary>
        protected virtual List<ISecured> LoadRecords( RockContext rockContext, string entityType, List<int> ids )
        {
            switch ( entityType?.ToLowerInvariant() )
            {
                case "group":
                    return new GroupService( rockContext ).Queryable()
                        .Include( g => g.ParentGroup )
                        .Where( g => ids.Contains( g.Id ) )
                        .ToList<ISecured>();

                case "connectionopportunity":
                    return new ConnectionOpportunityService( rockContext ).Queryable()
                        .Include( o => o.ConnectionType )
                        .Where( o => ids.Contains( o.Id ) )
                        .ToList<ISecured>();

                case "connectionrequest":
                    // The connector is included because Rock lets connectors view their own requests
                    // when the connection type has request security turned on.
                    return new ConnectionRequestService( rockContext ).Queryable()
                        .Include( r => r.ConnectionOpportunity.ConnectionType )
                        .Include( r => r.ConnectorPersonAlias )
                        .Where( r => ids.Contains( r.Id ) )
                        .ToList<ISecured>();

                case "registrationinstance":
                    return new RegistrationInstanceService( rockContext ).Queryable()
                        .Include( i => i.RegistrationTemplate )
                        .Where( i => ids.Contains( i.Id ) )
                        .ToList<ISecured>();

                default:
                    return null;
            }
        }
    }

    /// <summary>
    /// The response of <see cref="RecordAccessController.GetViewableIds"/>.
    /// </summary>
    public class RecordAccessResult
    {
        /// <summary>The ids the caller may view, lowest first.</summary>
        public List<int> ViewableIds { get; set; }
    }
}
