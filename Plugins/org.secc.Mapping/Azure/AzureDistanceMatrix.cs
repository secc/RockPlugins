// <copyright>
// Copyright Southeast Christian Church
//
// Licensed under the Southeast Christian Church License (the "License");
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
using System.Collections.Generic;
using System.Data.Entity;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using org.secc.Mapping.Model;
using org.secc.Mapping.Utilities;
using Rock;
using Rock.Data;
using Rock.Model;
using Rock.Web.Cache;

namespace org.secc.Mapping
{
    public static class AzureDistanceMatrix
    {
        private static readonly HttpClient client = CreateHttpClient();

        // Azure Maps shared-key auth. The key goes in a "subscription-key" header; Azure Maps
        // rejects the API Management style "Ocp-Apim-Subscription-Key" header with a 401.
        private const string SubscriptionKeyHeader = "subscription-key";

        // A bare zip code is sent as a structured postalCode with countryRegion=US, so it can't land on
        // a foreign postal code with the same digits (40223 is also in Germany). Anything else is sent
        // as free text. countryRegion is only sent with postalCode: Azure Maps returns 400 when it is
        // combined with query (the docs say not to combine them; confirmed on 2026-12-02).
        private const string GeocodeBaseUrl = "https://atlas.microsoft.com/geocode?api-version=2023-06-01&top=1";
        private const string GeocodeZipParameters = "&countryRegion=US&postalCode=";
        private const string GeocodeQueryParameter = "&query=";
        private static readonly System.Text.RegularExpressions.Regex _usZipPattern = new System.Text.RegularExpressions.Regex( @"^\d{5}(-\d{4})?$" );
        private const string RouteMatrixUrl = "https://atlas.microsoft.com/route/matrix?api-version=2025-01-01";

        // One origin per call, so cells = destinations. Kept well under the synchronous matrix
        // limit so a large group list is split into several small requests.
        private const int MaxDestinationsPerMatrixRequest = 100;

        private const string GeocodeCacheRegion = "org.secc.Mapping.Geocode";

        // Found addresses are remembered for a day. Addresses Azure can't find are remembered for
        // six hours so a bad address isn't geocoded (and billed) again on every request.
        private static readonly TimeSpan _geocodeFoundCacheDuration = TimeSpan.FromHours( 24 );
        private static readonly TimeSpan _geocodeNotFoundCacheDuration = TimeSpan.FromHours( 6 );

        // Stored in the geocode cache for an address Azure couldn't find.
        private static readonly double[] _notFoundPoint = new double[0];

        // A missing key is logged at most once per interval, not on every request.
        private static readonly TimeSpan _missingKeyLogInterval = TimeSpan.FromMinutes( 10 );
        private static DateTime _lastMissingKeyLog = DateTime.MinValue;
        private static readonly object _missingKeyLogLock = new object();

        private enum GeocodeStatus
        {
            Found,
            NotFound,
            Failed
        }

        private class GeocodeResult
        {
            public GeocodeStatus Status { get; set; }
            public double[] Point { get; set; }
        }

        private static HttpClient CreateHttpClient()
        {
            var handler = new HttpClientHandler();
            var client = new HttpClient( handler )
            {
                Timeout = TimeSpan.FromSeconds( 30 )
            };
            return client;
        }

        public static async Task<List<Destination>> OrderDestinations( string origin, List<Destination> destinations )
        {
            // Get stored distances from database
            RockContext rockContext = new RockContext();
            LocationDistanceStoreService locationDistanceStoreService = new LocationDistanceStoreService( rockContext );
            locationDistanceStoreService.LoadDurations( origin, destinations );

            // One entry per distinct uncalculated address, keeping the first destination for each
            // so its coordinates (if any) can be used.
            var pending = destinations
                .Where( d => !d.IsCalculated && d.Address.IsNotNullOrWhiteSpace() )
                .GroupBy( d => d.Address )
                .Select( g => g.First() )
                .ToList();

            if ( pending.Any() )
            {
                try
                {
                    // Check the key first, so a missing key doesn't use up the per-minute budget for
                    // calls that are never made.
                    string azureMapsKey = GlobalAttributesCache.Get().GetValue( "AzureMapsKey" );
                    if ( azureMapsKey.IsNullOrWhiteSpace() )
                    {
                        LogMissingKey();
                        return destinations
                            .Where( d => d.IsCalculated == true )
                            .OrderBy( d => d.TravelDuration )
                            .ToList();
                    }

                    // Geocode the origin before spending the destination budget. An uncached origin
                    // is a billed Azure call, so it costs 1 unit of the per-minute budget first; a
                    // stream of unique origins is rate-limited like any other compute. An origin
                    // Azure can't find (a typo, a foreign zip) is ordinary user input, so it isn't
                    // logged; a failed call has already been logged by GetCoordinates. Either way
                    // nothing is routed, so a bad origin never spends the destination budget.
                    // Both charges share one RequestCharge, so the origin unit doesn't cancel the
                    // brake's first-request-of-the-minute exemption for this search's destinations.
                    // The origin's cache entry is read once and reused, so it can't expire between
                    // the budget check and the lookup (which would bill a call with no budget unit).
                    int budgetPerMinute = ComputeBrake.GetBudgetPerMinute();
                    var charge = new ComputeBrake.RequestCharge();
                    bool shouldAlert;
                    var cachedOrigin = GetCachedCoordinates( origin );
                    if ( cachedOrigin == null
                        && !ComputeBrake.TryConsume( 1, budgetPerMinute, charge, out shouldAlert ) )
                    {
                        if ( shouldAlert )
                        {
                            Rock.Model.ExceptionLogService.LogException( new Exception(
                                $"Mapping Azure Maps compute brake tripped: the origin geocode would exceed this node's per-minute budget of {budgetPerMinute}. Skipping the Azure Maps call and returning cached results only for the rest of this minute. Tune via the '{ComputeBrake.BudgetAttributeKey}' Global Attribute." ) );
                        }

                        return destinations
                            .Where( d => d.IsCalculated == true )
                            .OrderBy( d => d.TravelDuration )
                            .ToList();
                    }

                    var originResult = cachedOrigin != null
                        ? ToGeocodeResult( cachedOrigin )
                        : await GetCoordinates( origin, azureMapsKey );
                    if ( originResult.Status != GeocodeStatus.Found )
                    {
                        return destinations
                            .Where( d => d.IsCalculated == true )
                            .OrderBy( d => d.TravelDuration )
                            .ToList();
                    }

                    // SOFT, PER-NODE, in-memory rate brake: how many billed computes this node has
                    // already issued this minute, checked BEFORE calling Azure. TryConsume rolls the
                    // per-minute bucket, and only allows pending.Count through if that keeps this
                    // minute at or under budget. The check never throws and never touches the DB /
                    // network (see ComputeBrake for the soft/per-node caveat). It lives INSIDE this
                    // try/catch so that even an unexpected throw on the brake/degrade path is caught
                    // below and falls through to the normal cached-only return rather than
                    // propagating a 500 -- the "never throws" guarantee is structural, not just by
                    // convention.
                    if ( !ComputeBrake.TryConsume( pending.Count, budgetPerMinute, charge, out shouldAlert ) )
                    {
                        // Budget hit -- degrade gracefully to cached-only (do NOT call Azure, do NOT throw).
                        // Alert at most once per minute bucket to avoid log/DB-write amplification under a flood.
                        if ( shouldAlert )
                        {
                            Rock.Model.ExceptionLogService.LogException( new Exception(
                                $"Mapping Azure Maps compute brake tripped: {pending.Count} uncached destination(s) would exceed this node's per-minute budget of {budgetPerMinute}. Skipping the Azure Maps call and returning cached results only for the rest of this minute. Tune via the '{ComputeBrake.BudgetAttributeKey}' Global Attribute." ) );
                        }

                        return destinations
                            .Where( d => d.IsCalculated == true )
                            .OrderBy( d => d.TravelDuration )
                            .ToList();
                    }

                    await CalculateDistances( origin, originResult.Point, pending, destinations, azureMapsKey, rockContext, locationDistanceStoreService );
                }
                catch ( Exception ex )
                {
                    // Log exception
                    Rock.Model.ExceptionLogService.LogException( ex );
                }
            }

            return destinations
                .Where( d => d.IsCalculated == true )
                .OrderBy( d => d.TravelDuration )
                .ToList();
        }

        private static void LogMissingKey()
        {
            lock ( _missingKeyLogLock )
            {
                if ( RockDateTime.Now - _lastMissingKeyLog < _missingKeyLogInterval )
                {
                    return;
                }

                _lastMissingKeyLog = RockDateTime.Now;
            }

            Rock.Model.ExceptionLogService.LogException( new Exception( "Azure Maps key is not set, so no distances are being calculated. Set the 'AzureMapsKey' Global Attribute." ) );
        }

        /// <summary>
        /// Resolves coordinates for each pending destination, asks the Azure Maps Route Matrix API
        /// for driving distance and time from the already-geocoded origin, and stores the results.
        /// </summary>
        private static async Task CalculateDistances( string origin, double[] originPoint, List<Destination> pending, List<Destination> destinations, string azureMapsKey, RockContext rockContext, LocationDistanceStoreService locationDistanceStoreService )
        {
            // The Route Matrix API takes coordinates, not addresses.
            var points = await GetDestinationCoordinates( pending, azureMapsKey, rockContext );

            var routable = pending.Where( d => points.ContainsKey( d.Address ) ).ToList();

            for ( int start = 0; start < routable.Count; start += MaxDestinationsPerMatrixRequest )
            {
                var batch = routable.Skip( start ).Take( MaxDestinationsPerMatrixRequest ).ToList();
                var matrix = await GetRouteMatrix( originPoint, batch.Select( d => points[d.Address] ).ToList(), azureMapsKey );
                if ( matrix == null )
                {
                    // The call failed and was logged. Later batches would very likely fail the same
                    // way, so stop here; batches already saved are kept.
                    break;
                }

                var anySaved = false;

                foreach ( var cell in matrix )
                {
                    // Read every field as nullable: a 200 cell with a missing or null field is skipped
                    // instead of throwing, which would lose this batch's save and the later batches.
                    var statusCode = cell.Value<int?>( "statusCode" );
                    var index = cell.Value<int?>( "destinationIndex" );
                    var distanceInMeters = cell.Value<double?>( "distanceInMeters" );
                    var durationInSeconds = cell.Value<double?>( "durationInSeconds" );

                    if ( statusCode != 200 || !index.HasValue || !distanceInMeters.HasValue || !durationInSeconds.HasValue )
                    {
                        continue;
                    }

                    if ( index.Value < 0 || index.Value >= batch.Count )
                    {
                        continue;
                    }

                    double travelDistance = distanceInMeters.Value / 1609.344; // Convert meters to miles
                    double travelDuration = durationInSeconds.Value / 60; // Convert seconds to minutes

                    var address = batch[index.Value].Address;
                    foreach ( var destination in destinations.Where( d => d.Address == address ) )
                    {
                        destination.TravelDistance = travelDistance;
                        destination.TravelDuration = travelDuration;
                        destination.IsCalculated = true;
                    }

                    locationDistanceStoreService.AddOrUpdate( origin, batch[index.Value], "Azure" );
                    anySaved = true;
                }

                // Save each batch as it comes back, so a failure in a later batch doesn't throw away
                // distances that have already been billed.
                if ( anySaved )
                {
                    rockContext.SaveChanges();
                }
            }
        }

        /// <summary>
        /// Returns a [longitude, latitude] pair for each pending destination address that can be
        /// located: the destination's own coordinates first, then the stored coordinates of its
        /// Rock Location, and only then an Azure Maps geocode of the address.
        /// </summary>
        private static async Task<Dictionary<string, double[]>> GetDestinationCoordinates( List<Destination> pending, string azureMapsKey, RockContext rockContext )
        {
            var points = new Dictionary<string, double[]>();

            var locationIds = pending
                .Where( d => !( d.Latitude.HasValue && d.Longitude.HasValue ) && d.LocationId.HasValue )
                .Select( d => d.LocationId.Value )
                .Distinct()
                .ToList();

            var locationPoints = new Dictionary<int, double[]>();
            if ( locationIds.Any() )
            {
                var locations = new LocationService( rockContext ).Queryable().AsNoTracking()
                    .Where( l => locationIds.Contains( l.Id ) && l.GeoPoint != null )
                    .Select( l => new { l.Id, l.GeoPoint } )
                    .ToList();

                foreach ( var location in locations )
                {
                    if ( location.GeoPoint.Latitude.HasValue && location.GeoPoint.Longitude.HasValue )
                    {
                        locationPoints[location.Id] = new[] { location.GeoPoint.Longitude.Value, location.GeoPoint.Latitude.Value };
                    }
                }
            }

            // After the first failed geocode call, stop calling Azure for this request. If Azure is
            // rejecting calls (throttling, a rotated key), the rest would fail too and each would
            // write its own error-log row. Cached geocodes are still used for every destination.
            var geocodingFailed = false;

            foreach ( var destination in pending )
            {
                double[] point = null;

                if ( destination.Latitude.HasValue && destination.Longitude.HasValue )
                {
                    point = new[] { destination.Longitude.Value, destination.Latitude.Value };
                }
                else if ( destination.LocationId.HasValue && locationPoints.ContainsKey( destination.LocationId.Value ) )
                {
                    point = locationPoints[destination.LocationId.Value];
                }
                else
                {
                    var result = await GetCoordinates( destination.Address, azureMapsKey, cacheOnly: geocodingFailed );
                    if ( result.Status == GeocodeStatus.Failed )
                    {
                        geocodingFailed = true;
                    }

                    point = result.Point;
                }

                if ( point != null )
                {
                    points[destination.Address] = point;
                }
            }

            return points;
        }

        /// <summary>
        /// Reads an address's cached geocode (found [longitude, latitude] or the not-found marker)
        /// without calling Azure. Returns null when the address isn't cached, so a lookup would be
        /// billed. A blank address is never sent to Azure, so it comes back as not found.
        /// </summary>
        private static double[] GetCachedCoordinates( string address )
        {
            if ( address.IsNullOrWhiteSpace() )
            {
                return _notFoundPoint;
            }

            return RockCache.Get( address.Trim().ToLower(), GeocodeCacheRegion ) as double[];
        }

        /// <summary>
        /// Turns a cached geocode (a [longitude, latitude] pair or the not-found marker) into a result.
        /// </summary>
        private static GeocodeResult ToGeocodeResult( double[] cached )
        {
            return cached.Length == 2
                ? new GeocodeResult { Status = GeocodeStatus.Found, Point = cached }
                : new GeocodeResult { Status = GeocodeStatus.NotFound };
        }

        /// <summary>
        /// Geocodes an address (or zip code) with Azure Maps. A found address comes back with its
        /// [longitude, latitude]. Found and not-found results are both cached, so repeat lookups
        /// aren't billed again. A failed call (HTTP error, timeout, unreadable response) is logged
        /// and not cached. With <paramref name="cacheOnly"/>, only the cache is read and an uncached
        /// address comes back as Failed without calling Azure. Never throws.
        /// </summary>
        private static async Task<GeocodeResult> GetCoordinates( string address, string azureMapsKey, bool cacheOnly = false )
        {
            if ( address.IsNullOrWhiteSpace() )
            {
                return new GeocodeResult { Status = GeocodeStatus.NotFound };
            }

            var cacheKey = address.Trim().ToLower();
            var cached = RockCache.Get( cacheKey, GeocodeCacheRegion ) as double[];
            if ( cached != null )
            {
                return ToGeocodeResult( cached );
            }

            if ( cacheOnly )
            {
                return new GeocodeResult { Status = GeocodeStatus.Failed };
            }

            try
            {
                var trimmed = address.Trim();
                var url = GeocodeBaseUrl + ( _usZipPattern.IsMatch( trimmed ) ? GeocodeZipParameters : GeocodeQueryParameter ) + Uri.EscapeDataString( trimmed );
                using ( var request = new HttpRequestMessage( HttpMethod.Get, url ) )
                {
                    request.Headers.Add( SubscriptionKeyHeader, azureMapsKey );
                    var response = await client.SendAsync( request );
                    var json = await response.Content.ReadAsStringAsync();

                    if ( !response.IsSuccessStatusCode )
                    {
                        Rock.Model.ExceptionLogService.LogException( new Exception( $"Azure Maps geocode error: {response.StatusCode} - {json}" ) );
                        return new GeocodeResult { Status = GeocodeStatus.Failed };
                    }

                    var coordinates = JObject.Parse( json ).SelectToken( "features[0].geometry.coordinates" );
                    if ( coordinates == null || coordinates.Count() < 2 )
                    {
                        RockCache.AddOrUpdate( cacheKey, GeocodeCacheRegion, _notFoundPoint, _geocodeNotFoundCacheDuration );
                        return new GeocodeResult { Status = GeocodeStatus.NotFound };
                    }

                    var point = new[] { coordinates[0].Value<double>(), coordinates[1].Value<double>() };
                    RockCache.AddOrUpdate( cacheKey, GeocodeCacheRegion, point, _geocodeFoundCacheDuration );
                    return new GeocodeResult { Status = GeocodeStatus.Found, Point = point };
                }
            }
            catch ( Exception ex )
            {
                Rock.Model.ExceptionLogService.LogException( new Exception( "Azure Maps geocode call failed.", ex ) );
                return new GeocodeResult { Status = GeocodeStatus.Failed };
            }
        }

        /// <summary>
        /// Calls the Azure Maps Route Matrix API (synchronous) for one origin and a batch of
        /// destinations, all as [longitude, latitude]. Returns the matrix cells, or null on error.
        /// </summary>
        private static async Task<JArray> GetRouteMatrix( double[] origin, List<double[]> destinations, string azureMapsKey )
        {
            var payload = new
            {
                type = "FeatureCollection",
                features = new object[]
                {
                    new
                    {
                        type = "Feature",
                        geometry = new { type = "MultiPoint", coordinates = new[] { origin } },
                        properties = new { pointType = "origins" }
                    },
                    new
                    {
                        type = "Feature",
                        geometry = new { type = "MultiPoint", coordinates = destinations.ToArray() },
                        properties = new { pointType = "destinations" }
                    }
                },
                travelMode = "driving"
            };

            try
            {
                using ( var request = new HttpRequestMessage( HttpMethod.Post, RouteMatrixUrl ) )
                {
                    request.Content = new StringContent( JsonConvert.SerializeObject( payload ), Encoding.UTF8, "application/json" );
                    request.Headers.Add( SubscriptionKeyHeader, azureMapsKey );
                    var response = await client.SendAsync( request );
                    var json = await response.Content.ReadAsStringAsync();

                    if ( !response.IsSuccessStatusCode )
                    {
                        Rock.Model.ExceptionLogService.LogException( new Exception( $"Azure Maps API error: {response.StatusCode} - {json}" ) );
                        return null;
                    }

                    var matrix = JObject.Parse( json ).SelectToken( "properties.matrix" ) as JArray;
                    if ( matrix == null )
                    {
                        var body = json == null ? string.Empty : ( json.Length > 500 ? json.Substring( 0, 500 ) + "..." : json );
                        Rock.Model.ExceptionLogService.LogException( new Exception( $"Azure Maps API returned {( int ) response.StatusCode} {response.StatusCode} with no properties.matrix array: {body}" ) );
                    }

                    return matrix;
                }
            }
            catch ( Exception ex )
            {
                Rock.Model.ExceptionLogService.LogException( new Exception( "Azure Maps route matrix call failed.", ex ) );
                return null;
            }
        }
    }
}
