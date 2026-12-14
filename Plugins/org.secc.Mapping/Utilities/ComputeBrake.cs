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
using Rock;
using Rock.Web.Cache;

namespace org.secc.Mapping.Utilities
{
    /// <summary>
    /// SOFT, PER-NODE, IN-MEMORY rate brake on the number of billed Azure Maps computes the plugin
    /// will issue per minute: route-matrix destinations plus an uncached origin geocode (destination
    /// geocodes aren't counted; see the README). Every distance path funnels through
    /// <see cref="AzureDistanceMatrix.OrderDestinations" />, so the brake is checked there and
    /// covers the Mapping, GroupManager and Campus callers in one place.
    ///
    /// The counter is a plain static field guarded by a tiny in-process <c>lock</c> -- there is
    /// NO database, NO SQL, and NO I/O on the check path, so it can never 500 the request or
    /// block on the network. The lock is held only for a read-reset-increment of a couple of
    /// integers (microseconds); it is nothing like a DB lock and carries no deadlock risk.
    ///
    /// HONEST CAVEAT: because the counter lives in process memory, this is a PER-NODE brake.
    /// On the multi-node SECC web farm the effective aggregate ceiling is roughly
    /// (budget x node-count), and the count resets whenever an app pool recycles. It caps the
    /// burn RATE per node, not total spend. A hard / global spend cap belongs at the edge or on
    /// the Azure Maps account itself and is out of scope here.
    ///
    /// C# 6 only (kept deliberately simple: no out-var declarations, tuples, or pattern matching).
    /// </summary>
    public static class ComputeBrake
    {
        /// <summary>
        /// Global Attribute key holding the per-minute, per-node compute budget.
        /// </summary>
        public const string BudgetAttributeKey = "MappingComputeBudgetPerMinute";

        /// <summary>
        /// Safe fallback budget used when the Global Attribute is unset or non-positive.
        /// </summary>
        public const int DefaultBudgetPerMinute = 500;

        // In-memory state, guarded by syncRoot. currentBucket is "now" truncated to the minute;
        // currentCount is the computes billed so far in that bucket; lastAlertedBucket is the most
        // recent minute for which we emitted an ops alert (so we alert at most once per minute).
        private static readonly object syncRoot = new object();
        private static DateTime currentBucket = DateTime.MinValue;
        private static int currentCount = 0;
        private static DateTime lastAlertedBucket = DateTime.MinValue;

        /// <summary>
        /// Resolves the per-minute compute budget from the Global Attribute, falling back to
        /// <see cref="DefaultBudgetPerMinute" /> when unset or non-positive.
        /// </summary>
        public static int GetBudgetPerMinute()
        {
            var configured = GlobalAttributesCache.Get().GetValue( BudgetAttributeKey ).AsIntegerOrNull() ?? DefaultBudgetPerMinute;
            return configured > 0 ? configured : DefaultBudgetPerMinute;
        }

        /// <summary>
        /// Checks whether billing <paramref name="computeCount" /> more computes would keep the
        /// current minute at or under <paramref name="budgetPerMinute" />. Rolls the counter over
        /// to a fresh minute bucket when the clock has advanced, and only increments the running
        /// count when the request is allowed (denied floods do not inflate the counter).
        ///
        /// Never throws and never performs I/O -- the whole read-reset-increment happens under a
        /// short in-memory lock. The caller is responsible for doing any logging OUTSIDE this call.
        /// </summary>
        /// <param name="computeCount">Number of billed computes about to be sent to Azure (uncached destinations, or 1 for an uncached origin geocode).</param>
        /// <param name="budgetPerMinute">Resolved per-minute ceiling (see <see cref="GetBudgetPerMinute" />).</param>
        /// <param name="shouldAlert">
        /// On a denial, set true only the FIRST time the brake trips in the current minute bucket
        /// (so callers alert at most once per minute regardless of flood volume); false otherwise.
        /// </param>
        /// <returns>True if allowed (caller may bill Azure); false if it would exceed budget.</returns>
        public static bool TryConsume( int computeCount, int budgetPerMinute, out bool shouldAlert )
        {
            return TryConsume( computeCount, budgetPerMinute, null, out shouldAlert );
        }

        /// <summary>
        /// Same as <see cref="TryConsume(int, int, out bool)" />, for a request that charges the
        /// brake more than once (an uncached origin geocode, then its destinations). Pass the same
        /// <paramref name="charge" /> to each call. Units this request already consumed in the
        /// current minute don't count as other activity, so the first-request exemption still
        /// applies when they are the only activity this minute, and charging the origin separately
        /// doesn't stop a cold search from warming the cache. Units consumed in an earlier minute
        /// are ignored (the counter was reset).
        /// </summary>
        /// <param name="computeCount">Number of billed computes about to be sent to Azure.</param>
        /// <param name="budgetPerMinute">Resolved per-minute ceiling (see <see cref="GetBudgetPerMinute" />).</param>
        /// <param name="charge">Tracks what this request has consumed; null behaves like the 3-argument overload.</param>
        /// <param name="shouldAlert">See <see cref="TryConsume(int, int, out bool)" />.</param>
        /// <returns>True if allowed (caller may bill Azure); false if it would exceed budget.</returns>
        public static bool TryConsume( int computeCount, int budgetPerMinute, RequestCharge charge, out bool shouldAlert )
        {
            shouldAlert = false;

            // Nothing to bill -- always allowed, record nothing.
            if ( computeCount <= 0 )
            {
                return true;
            }

            // Minute bucket = "now" truncated to the minute, using Rock's clock (consistent with
            // the rest of the plugin; do NOT mix in DateTime.Now).
            var now = Rock.RockDateTime.Now;
            var minuteBucket = new DateTime( now.Year, now.Month, now.Day, now.Hour, now.Minute, 0 );

            lock ( syncRoot )
            {
                // New minute -> reset the running count.
                if ( minuteBucket != currentBucket )
                {
                    currentBucket = minuteBucket;
                    currentCount = 0;
                }

                // This request's own earlier units in this same minute (e.g. its origin geocode).
                var ownCount = charge != null && charge.Bucket == minuteBucket ? charge.Units : 0;

                // Deny only if this minute already has activity from OTHER requests AND adding this
                // batch would exceed the budget. The first request of a minute always proceeds --
                // even if it alone exceeds the budget -- so a single legitimate oversized request
                // (cold cache) warms the cache instead of stalling forever. Single-request SIZE is
                // already bounded: the group and attribute callers take at most
                // GroupUtilities.MaxMatrixDestinations (1000) destinations (the campus list is small),
                // sent to Azure in route-matrix batches of 100. This brake governs FREQUENCY.
                if ( currentCount - ownCount > 0 && currentCount + computeCount > budgetPerMinute )
                {
                    // Denied. Flag the alert only once per bucket so a flood does not spam the log.
                    if ( lastAlertedBucket != minuteBucket )
                    {
                        lastAlertedBucket = minuteBucket;
                        shouldAlert = true;
                    }

                    return false;
                }

                currentCount += computeCount;

                if ( charge != null )
                {
                    charge.Bucket = minuteBucket;
                    charge.Units = ownCount + computeCount;
                }

                return true;
            }
        }

        /// <summary>
        /// Gives back units this request consumed but won't send to Azure (destinations that turned
        /// out to have no coordinates), so the count matches what is billed. The destinations are
        /// charged before their coordinates are resolved so a denied search skips the geocode calls
        /// too; this corrects the count afterwards. Only units consumed in the current minute are
        /// returned (an earlier minute's were already reset), and never more than this request
        /// consumed. Never throws and never performs I/O.
        /// </summary>
        /// <param name="computeCount">Number of consumed units that won't be sent.</param>
        /// <param name="charge">The same charge passed to <see cref="TryConsume(int, int, RequestCharge, out bool)" />.</param>
        public static void Release( int computeCount, RequestCharge charge )
        {
            if ( computeCount <= 0 || charge == null )
            {
                return;
            }

            lock ( syncRoot )
            {
                if ( charge.Bucket != currentBucket )
                {
                    return;
                }

                var units = Math.Min( computeCount, charge.Units );
                currentCount = Math.Max( 0, currentCount - units );
                charge.Units -= units;
            }
        }

        /// <summary>
        /// What one request has consumed from the brake, so a later charge by the same request can
        /// keep the first-request exemption. Create one per request; not shared between requests.
        /// </summary>
        public class RequestCharge
        {
            internal DateTime Bucket { get; set; }
            internal int Units { get; set; }
        }
    }
}
