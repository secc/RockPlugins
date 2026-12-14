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
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Data.Entity;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading;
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

        // Found addresses are remembered for a day. Addresses Azure can't find (or finds only with
        // low confidence) are remembered for six hours so a bad address isn't geocoded (and billed)
        // again on every request.
        private static readonly TimeSpan _geocodeFoundCacheDuration = TimeSpan.FromHours( 24 );
        private static readonly TimeSpan _geocodeNotFoundCacheDuration = TimeSpan.FromHours( 6 );

        // Stored in the geocode cache for an address Azure couldn't find.
        private static readonly double[] _notFoundPoint = new double[0];

        // Destination geocoding (addresses with no stored coordinates and no cached geocode) runs at
        // most MaxConcurrentGeocodeCalls at a time, makes at most MaxGeocodeCallsPerRequest calls per
        // request, and stops starting calls once _geocodePhaseDeadline has passed (calls still running
        // then are cancelled). Destinations left over are skipped for this request; their geocodes
        // are made on later requests and cached, so a large list fills in over a few searches instead
        // of holding one request for minutes. Most destinations use stored coordinates, so the cap is
        // rarely reached.
        private const int MaxConcurrentGeocodeCalls = 4;
        private const int MaxGeocodeCallsPerRequest = 50;
        private static readonly TimeSpan _geocodePhaseDeadline = TimeSpan.FromSeconds( 20 );

        // Origin and destination pairs Azure Maps answered with a 4xx matrix cell (no route, e.g. a
        // point on an island or off the road network) are remembered for a day and left out of later
        // requests, so they aren't billed on every search. 5xx and 429 cells are treated as transient
        // and not remembered. Memory only: nothing is written to the database for these.
        private const string UnroutableCacheRegion = "org.secc.Mapping.Unroutable";
        private static readonly TimeSpan _unroutableCacheDuration = TimeSpan.FromHours( 24 );
        private const string UnroutableMarker = "unroutable";

        // A missing key is logged at most once per interval, not on every request.
        private static readonly TimeSpan _missingKeyLogInterval = TimeSpan.FromMinutes( 10 );
        private static DateTime _lastMissingKeyLog = DateTime.MinValue;
        private static readonly object _missingKeyLogLock = new object();

        private enum GeocodeStatus
        {
            Found,
            NotFound,
            Failed,

            // Not attempted, or cancelled at the geocoding deadline. Not logged, not cached.
            Skipped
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

            // One entry per distinct uncalculated address (matched case-insensitively and trimmed, the
            // same way stored rows are), keeping the first destination for each so its coordinates (if
            // any) can be used. Pairs Azure recently reported as unroutable are left out.
            var pending = destinations
                .Where( d => !d.IsCalculated && d.Address.IsNotNullOrWhiteSpace() )
                .GroupBy( d => LocationDistanceStoreService.MatchKey( d.Address ) )
                .Select( g => g.First() )
                .Where( d => !IsUnroutable( origin, d.Address ) )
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

                    var originResult = cachedOrigin ?? await GetCoordinates( origin, azureMapsKey );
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
                    // convention. It runs before destination coordinates are resolved, so a denied
                    // search makes no geocode calls either; CalculateDistances then gives back the
                    // units for destinations that turn out to have no coordinates.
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

                    await CalculateDistances( origin, originResult.Point, pending, destinations, azureMapsKey, rockContext, locationDistanceStoreService, charge );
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

        private static bool IsUnroutable( string origin, string address )
        {
            return RockCache.Get( LocationDistanceStoreService.PairKey( origin, address ), UnroutableCacheRegion ) != null;
        }

        private static void MarkUnroutable( string origin, string address )
        {
            RockCache.AddOrUpdate( LocationDistanceStoreService.PairKey( origin, address ), UnroutableCacheRegion, UnroutableMarker, _unroutableCacheDuration );
        }

        /// <summary>
        /// Resolves coordinates for each pending destination, asks the Azure Maps Route Matrix API
        /// for driving distance and time from the already-geocoded origin, and stores the results.
        /// </summary>
        private static async Task CalculateDistances( string origin, double[] originPoint, List<Destination> pending, List<Destination> destinations, string azureMapsKey, RockContext rockContext, LocationDistanceStoreService locationDistanceStoreService, ComputeBrake.RequestCharge charge )
        {
            // The Route Matrix API takes coordinates, not addresses. Keyed by MatchKey(address).
            var points = await GetDestinationCoordinates( pending, azureMapsKey, rockContext );

            var routable = pending.Where( d => points.ContainsKey( LocationDistanceStoreService.MatchKey( d.Address ) ) ).ToList();

            // The brake was charged for every pending destination; give back the ones with no
            // coordinates, which are never sent to Azure.
            ComputeBrake.Release( pending.Count - routable.Count, charge );

            if ( !routable.Any() )
            {
                return;
            }

            // Every uncalculated destination, grouped by address key, built once: each result fills
            // all destinations that share the address without reading Destination.Address (which can
            // query the database) again per cell.
            var destinationsByKey = destinations
                .Where( d => !d.IsCalculated && d.Address.IsNotNullOrWhiteSpace() )
                .GroupBy( d => LocationDistanceStoreService.MatchKey( d.Address ) )
                .ToDictionary( g => g.Key, g => g.ToList() );

            for ( int start = 0; start < routable.Count; start += MaxDestinationsPerMatrixRequest )
            {
                var batch = routable.Skip( start ).Take( MaxDestinationsPerMatrixRequest ).ToList();
                var batchKeys = batch.Select( d => LocationDistanceStoreService.MatchKey( d.Address ) ).ToList();
                var matrix = await GetRouteMatrix( originPoint, batchKeys.Select( k => points[k] ).ToList(), azureMapsKey );
                if ( matrix == null )
                {
                    // The call failed and was logged. Later batches would very likely fail the same
                    // way, so stop here; batches already saved are kept.
                    break;
                }

                var anySaved = false;

                foreach ( var cell in matrix )
                {
                    // Read every field as nullable: a cell with a missing or null field is skipped
                    // instead of throwing, which would lose this batch's save and the later batches.
                    var index = cell.Value<int?>( "destinationIndex" );
                    if ( !index.HasValue || index.Value < 0 || index.Value >= batch.Count )
                    {
                        continue;
                    }

                    var status = cell.Value<int?>( "statusCode" ) ?? 0;
                    if ( status != 200 )
                    {
                        // A 4xx cell means Azure can't route this pair; remember it so it isn't billed
                        // again on every search. Other statuses may be transient and are retried.
                        if ( status >= 400 && status < 500 && status != 429 )
                        {
                            MarkUnroutable( origin, batch[index.Value].Address );
                        }

                        continue;
                    }

                    var distanceInMeters = cell.Value<double?>( "distanceInMeters" );
                    var durationInSeconds = cell.Value<double?>( "durationInSeconds" );
                    if ( !distanceInMeters.HasValue || !durationInSeconds.HasValue )
                    {
                        continue;
                    }

                    double travelDistance = distanceInMeters.Value / 1609.344; // Convert meters to miles
                    double travelDuration = durationInSeconds.Value / 60; // Convert seconds to minutes

                    List<Destination> sameAddress;
                    if ( destinationsByKey.TryGetValue( batchKeys[index.Value], out sameAddress ) )
                    {
                        foreach ( var destination in sameAddress )
                        {
                            destination.TravelDistance = travelDistance;
                            destination.TravelDuration = travelDuration;
                            destination.IsCalculated = true;
                        }
                    }
                    else
                    {
                        batch[index.Value].TravelDistance = travelDistance;
                        batch[index.Value].TravelDuration = travelDuration;
                        batch[index.Value].IsCalculated = true;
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
        /// Returns a [longitude, latitude] pair, keyed by
        /// <see cref="LocationDistanceStoreService.MatchKey"/> of the address, for each pending
        /// destination that can be located: the destination's own coordinates first, then the stored
        /// coordinates of its Rock Location, then a cached geocode, and only then an Azure Maps
        /// geocode (bounded: see <see cref="MaxGeocodeCallsPerRequest"/>).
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

            // Addresses that need an Azure geocode call (no coordinates, no cached geocode), one per key.
            var toGeocode = new List<string>();
            var toGeocodeKeys = new HashSet<string>();

            foreach ( var destination in pending )
            {
                var key = LocationDistanceStoreService.MatchKey( destination.Address );

                if ( destination.Latitude.HasValue && destination.Longitude.HasValue )
                {
                    points[key] = new[] { destination.Longitude.Value, destination.Latitude.Value };
                }
                else if ( destination.LocationId.HasValue && locationPoints.ContainsKey( destination.LocationId.Value ) )
                {
                    points[key] = locationPoints[destination.LocationId.Value];
                }
                else
                {
                    // Cached geocodes are always used, whatever happens to the calls below.
                    var cached = GetCachedCoordinates( destination.Address );
                    if ( cached != null )
                    {
                        if ( cached.Status == GeocodeStatus.Found )
                        {
                            points[key] = cached.Point;
                        }
                    }
                    else if ( toGeocodeKeys.Add( key ) )
                    {
                        toGeocode.Add( destination.Address );
                    }
                }
            }

            if ( toGeocode.Any() )
            {
                var results = await GeocodeAddresses( toGeocode.Take( MaxGeocodeCallsPerRequest ).ToList(), azureMapsKey );
                foreach ( var result in results )
                {
                    if ( result.Value.Status == GeocodeStatus.Found )
                    {
                        points[LocationDistanceStoreService.MatchKey( result.Key )] = result.Value.Point;
                    }
                }
            }

            return points;
        }

        /// <summary>
        /// Geocodes addresses with at most <see cref="MaxConcurrentGeocodeCalls"/> calls in flight,
        /// until <see cref="_geocodePhaseDeadline"/>. After the first failed call (HTTP error,
        /// timeout), no new calls are started: if Azure is rejecting calls (throttling, a rotated
        /// key), the rest would fail too and each would write its own error-log row. Calls already in
        /// flight finish. Addresses not attempted come back as Skipped (or are missing).
        /// </summary>
        private static async Task<IDictionary<string, GeocodeResult>> GeocodeAddresses( List<string> addresses, string azureMapsKey )
        {
            var results = new ConcurrentDictionary<string, GeocodeResult>();
            var failed = new int[1];

            using ( var throttle = new SemaphoreSlim( MaxConcurrentGeocodeCalls ) )
            using ( var deadline = new CancellationTokenSource( _geocodePhaseDeadline ) )
            {
                var tasks = addresses.Select( async address =>
                {
                    try
                    {
                        await throttle.WaitAsync( deadline.Token );
                    }
                    catch ( OperationCanceledException )
                    {
                        results[address] = new GeocodeResult { Status = GeocodeStatus.Skipped };
                        return;
                    }

                    try
                    {
                        if ( Volatile.Read( ref failed[0] ) != 0 || deadline.IsCancellationRequested )
                        {
                            results[address] = new GeocodeResult { Status = GeocodeStatus.Skipped };
                            return;
                        }

                        var result = await GetCoordinates( address, azureMapsKey, deadline.Token );
                        if ( result.Status == GeocodeStatus.Failed )
                        {
                            Interlocked.Exchange( ref failed[0], 1 );
                        }

                        results[address] = result;
                    }
                    finally
                    {
                        throttle.Release();
                    }
                } ).ToList();

                await Task.WhenAll( tasks );
            }

            return results;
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
        /// The cached geocode for an address, or null when there is none.
        /// </summary>
        private static GeocodeResult GetCachedCoordinates( string address )
        {
            if ( address.IsNullOrWhiteSpace() )
            {
                return new GeocodeResult { Status = GeocodeStatus.NotFound };
            }

            var cached = RockCache.Get( address.Trim().ToLower(), GeocodeCacheRegion ) as double[];
            if ( cached == null )
            {
                return null;
            }

            return ToGeocodeResult( cached );
        }

        /// <summary>
        /// Geocodes an address (or zip code) with Azure Maps. A found address comes back with its
        /// [longitude, latitude]. Found and not-found results are both cached, so repeat lookups
        /// aren't billed again. A result Azure is not confident about counts as not found (see
        /// <see cref="IsUnusableMatch"/>). A failed call (HTTP error, timeout, unreadable response)
        /// is logged and not cached. A call cancelled by <paramref name="cancellationToken"/> comes
        /// back as Skipped, not logged. Never throws.
        /// </summary>
        private static async Task<GeocodeResult> GetCoordinates( string address, string azureMapsKey, CancellationToken cancellationToken = default( CancellationToken ) )
        {
            var cached = GetCachedCoordinates( address );
            if ( cached != null )
            {
                return cached;
            }

            var cacheKey = address.Trim().ToLower();

            try
            {
                var trimmed = address.Trim();
                var url = GeocodeBaseUrl + ( _usZipPattern.IsMatch( trimmed ) ? GeocodeZipParameters : GeocodeQueryParameter ) + Uri.EscapeDataString( trimmed );
                using ( var request = new HttpRequestMessage( HttpMethod.Get, url ) )
                {
                    request.Headers.Add( SubscriptionKeyHeader, azureMapsKey );
                    var response = await client.SendAsync( request, cancellationToken );
                    var json = await response.Content.ReadAsStringAsync();

                    if ( !response.IsSuccessStatusCode )
                    {
                        Rock.Model.ExceptionLogService.LogException( new Exception( $"Azure Maps geocode error: {response.StatusCode} - {json}" ) );
                        return new GeocodeResult { Status = GeocodeStatus.Failed };
                    }

                    var feature = JObject.Parse( json ).SelectToken( "features[0]" );
                    var coordinates = feature == null ? null : feature.SelectToken( "geometry.coordinates" );
                    if ( coordinates == null || coordinates.Count() < 2 || IsUnusableMatch( feature ) )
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
                if ( cancellationToken.IsCancellationRequested )
                {
                    // Cut off at the geocoding deadline: not an Azure failure, so not logged or cached.
                    return new GeocodeResult { Status = GeocodeStatus.Skipped };
                }

                Rock.Model.ExceptionLogService.LogException( new Exception( "Azure Maps geocode call failed.", ex ) );
                return new GeocodeResult { Status = GeocodeStatus.Failed };
            }
        }

        /// <summary>
        /// True when a geocode result shouldn't be used for routing (Azure Maps Geocoding
        /// 2023-06-01, <c>features[0].properties</c>):
        /// <list type="bullet">
        /// <item><c>confidence</c> is <c>Low</c>;</item>
        /// <item><c>matchCodes</c> contains <c>Ambiguous</c> ("one of a set of possible matches")
        /// and <c>confidence</c> isn't <c>High</c>;</item>
        /// <item><c>type</c> is <c>CountryRegion</c> or <c>AdminDivision1</c> (a whole country or
        /// state: its centre point gives a meaningless driving distance).</item>
        /// </list>
        /// A result with no confidence field is used, so a response shape change doesn't stop all
        /// geocoding.
        /// </summary>
        private static bool IsUnusableMatch( JToken feature )
        {
            var properties = feature.SelectToken( "properties" );
            if ( properties == null )
            {
                return false;
            }

            var confidence = ( string ) properties.SelectToken( "confidence" );
            if ( string.Equals( confidence, "Low", StringComparison.OrdinalIgnoreCase ) )
            {
                return true;
            }

            var matchCodes = properties.SelectToken( "matchCodes" ) as JArray;
            var ambiguous = matchCodes != null && matchCodes.Any( m => string.Equals( ( string ) m, "Ambiguous", StringComparison.OrdinalIgnoreCase ) );
            if ( ambiguous && confidence != null && !string.Equals( confidence, "High", StringComparison.OrdinalIgnoreCase ) )
            {
                return true;
            }

            var type = ( string ) properties.SelectToken( "type" );
            return string.Equals( type, "CountryRegion", StringComparison.OrdinalIgnoreCase )
                || string.Equals( type, "AdminDivision1", StringComparison.OrdinalIgnoreCase );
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
