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
using org.secc.Mapping.Data;
using Rock.Web.Cache;

namespace org.secc.Mapping.Model
{
    public class LocationDistanceStoreService : MappingService<LocationDistanceStore>
    {
        private const string DistanceCacheRegion = "org.secc.Mapping.LocationDistance";

        /// <summary>
        /// Initializes a new instance of the <see cref="LocationDistanceStoreService"/> class.
        /// </summary>
        /// <param name="context">The context.</param>
        public LocationDistanceStoreService( Rock.Data.DbContext context ) : base( context ) { }

        /// <summary>
        /// The form of an origin or destination address used to match it against stored rows and
        /// cache entries: trimmed, upper case. The table's columns use a case-insensitive SQL
        /// collation, so a stored row whose address differs from a group's address only in letter
        /// case (or surrounding spaces) is found by SQL; matching in C# with this key as well means
        /// it is also used, instead of being re-requested from Azure on every search.
        /// </summary>
        public static string MatchKey( string address )
        {
            return ( address ?? string.Empty ).Trim().ToUpperInvariant();
        }

        /// <summary>
        /// The key for an origin and destination pair, used by the distance and unroutable caches.
        /// </summary>
        public static string PairKey( string origin, string destinationAddress )
        {
            return MatchKey( origin ) + "|" + MatchKey( destinationAddress );
        }

        /// <summary>
        /// Inserts travel time from an origin to a set of destination objects.
        /// </summary>
        /// <param name="origin">The origin address</param>
        /// <param name="destinations">List of destination objects</param>
        public void LoadDurations( string origin, List<Destination> destinations )
        {
            foreach ( var destination in destinations )
            {
                var destinationCache = RockCache.Get( PairKey( origin, destination.Address ), DistanceCacheRegion ) as Destination;
                if ( destinationCache != null )
                {
                    destination.TravelDistance = destinationCache.TravelDistance;
                    destination.TravelDuration = destinationCache.TravelDuration;
                    destination.IsCalculated = true;
                }
            }

            var uncalculated = destinations
                .Where( d => d.IsCalculated == false && !string.IsNullOrWhiteSpace( d.Address ) )
                .ToList();
            if ( !uncalculated.Any() )
            {
                return;
            }

            var byKey = uncalculated
                .GroupBy( d => MatchKey( d.Address ) )
                .ToDictionary( g => g.Key, g => g.ToList() );

            // SQL compares case-insensitively and ignores trailing spaces, but not leading ones, so
            // both the address as given and its trimmed form are searched.
            var searchList = uncalculated
                .Select( d => d.Address )
                .Concat( uncalculated.Select( d => d.Address.Trim() ) )
                .Distinct()
                .ToList();
            var origins = OriginForms( origin );

            var locationDistances = this.Queryable().AsNoTracking()
                .Where( d => origins.Contains( d.Origin ) && searchList.Contains( d.Destination ) )
                .ToList();

            var originKey = MatchKey( origin );
            foreach ( var locationDistance in locationDistances )
            {
                List<Destination> destinationItems;
                if ( MatchKey( locationDistance.Origin ) != originKey || !byKey.TryGetValue( MatchKey( locationDistance.Destination ), out destinationItems ) )
                {
                    continue;
                }

                foreach ( var destinationItem in destinationItems )
                {
                    if ( destinationItem.IsCalculated )
                    {
                        // A second stored row for the same address (differing only in case): the
                        // first one found is used.
                        continue;
                    }

                    destinationItem.TravelDuration = locationDistance.TravelDuration;
                    destinationItem.TravelDistance = locationDistance.TravelDistance;
                    destinationItem.IsCalculated = true;
                    RockCache.AddOrUpdate( PairKey( origin, destinationItem.Address ), DistanceCacheRegion, destinationItem );
                }
            }
        }

        /// <summary>
        /// Updates the stored rows for this origin and destination (matched the same way as
        /// <see cref="LoadDurations"/>: case-insensitive, trimmed), or adds a row if there is none.
        /// Existing rows keep their stored address text.
        /// </summary>
        public void AddOrUpdate( string origin, Destination destination, string calculatedBy )
        {
            var address = destination.Address ?? string.Empty;
            var addressForms = new List<string> { address, address.Trim() }.Distinct().ToList();
            var origins = OriginForms( origin );
            var originKey = MatchKey( origin );
            var addressKey = MatchKey( address );

            var distances = this.Queryable()
                .Where( d => origins.Contains( d.Origin ) && addressForms.Contains( d.Destination ) )
                .ToList()
                .Where( d => MatchKey( d.Origin ) == originKey && MatchKey( d.Destination ) == addressKey )
                .ToList();

            if ( distances.Any() )
            {
                foreach ( var distance in distances )
                {
                    distance.TravelDuration = destination.TravelDuration;
                    distance.TravelDistance = destination.TravelDistance;
                    distance.CalculatedBy = calculatedBy;
                }
            }
            else
            {
                Add( new LocationDistanceStore
                {
                    Origin = origin,
                    Destination = destination.Address,
                    TravelDistance = destination.TravelDistance,
                    TravelDuration = destination.TravelDuration,
                    CalculatedBy = calculatedBy
                } );
            }
        }

        private static List<string> OriginForms( string origin )
        {
            var value = origin ?? string.Empty;
            return new List<string> { value, value.Trim() }.Distinct().ToList();
        }
    }
}
