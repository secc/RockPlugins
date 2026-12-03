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
using System.Collections.Generic;
using System.Linq;

namespace org.secc.Cms.Utility
{
    /// <summary>
    /// The outcome of <see cref="ContactSendLimiter.TryRegister"/>.
    /// </summary>
    public enum ContactSendResult
    {
        /// <summary>The send was counted against every budget.</summary>
        Allowed,

        /// <summary>The backstop or visitor budget is spent; nothing was counted.</summary>
        AddressLimit,

        /// <summary>A target budget is spent; nothing was counted.</summary>
        TargetLimit
    }

    /// <summary>
    /// In-memory send budgets for the Contact Group Leaders block, kept per web server in fixed windows.
    /// </summary>
    public class ContactSendLimiter
    {
        public const int VisitorLimit = 5;
        public const int VisitorWindowMinutes = 15;
        public const int TargetLimit = 20;
        public const int TargetWindowMinutes = 60;
        public const int BackstopLimit = 200;
        public const int BackstopWindowMinutes = 15;

        /// <summary>
        /// Ceiling on visitor and backstop keys. At the ceiling the oldest tenth is dropped; target keys are never dropped.
        /// </summary>
        public const int MaxAddressKeys = 20000;

        private static readonly Lazy<ContactSendLimiter> _shared = new Lazy<ContactSendLimiter>( () => new ContactSendLimiter( () => DateTime.UtcNow ) );

        /// <summary>
        /// The limiter shared by every placement of the block on this web server.
        /// </summary>
        public static ContactSendLimiter Shared => _shared.Value;

        private class Window
        {
            public DateTime StartedAt;
            public int Count;
        }

        private readonly Func<DateTime> _clock;
        private readonly object _lock = new object();
        private readonly Dictionary<string, Window> _addresses = new Dictionary<string, Window>();
        private readonly Dictionary<string, Window> _targets = new Dictionary<string, Window>();
        private readonly Dictionary<string, DateTime> _lastLogged = new Dictionary<string, DateTime>();
        private DateTime _lastPrunedAt = DateTime.MinValue;

        public ContactSendLimiter( Func<DateTime> clock )
        {
            _clock = clock;
        }

        public int AddressKeyCount { get { lock ( _lock ) { return _addresses.Count; } } }

        public int TargetKeyCount { get { lock ( _lock ) { return _targets.Count; } } }

        /// <summary>
        /// Counts one send against the backstop, the visitor (skipped when <paramref name="visitorKey"/> is null)
        /// and each distinct target. Every budget is checked before anything is counted, so a refused send
        /// changes no count and adds no key.
        /// </summary>
        public ContactSendResult TryRegister( string backstopKey, string visitorKey, IEnumerable<string> targetKeys )
        {
            var backstop = "b:" + backstopKey;
            var visitor = visitorKey == null ? null : "v:" + visitorKey;
            var targets = ( targetKeys ?? Enumerable.Empty<string>() ).Distinct().ToList();

            lock ( _lock )
            {
                var now = _clock();
                Prune( now );

                if ( Count( _addresses, backstop, now, BackstopWindowMinutes ) >= BackstopLimit
                    || ( visitor != null && Count( _addresses, visitor, now, VisitorWindowMinutes ) >= VisitorLimit ) )
                {
                    return ContactSendResult.AddressLimit;
                }

                if ( targets.Any( t => Count( _targets, t, now, TargetWindowMinutes ) >= TargetLimit ) )
                {
                    return ContactSendResult.TargetLimit;
                }

                Add( _addresses, backstop, now, BackstopWindowMinutes );
                if ( visitor != null )
                {
                    Add( _addresses, visitor, now, VisitorWindowMinutes );
                }

                foreach ( var target in targets )
                {
                    Add( _targets, target, now, TargetWindowMinutes );
                }

                return ContactSendResult.Allowed;
            }
        }

        /// <summary>
        /// True at most once per key per 15 minutes, to keep log entries for a key to one per window.
        /// </summary>
        public bool ShouldLog( string key )
        {
            lock ( _lock )
            {
                var now = _clock();
                DateTime lastLogged;
                if ( _lastLogged.TryGetValue( key, out lastLogged ) && !IsExpired( lastLogged, now, VisitorWindowMinutes ) )
                {
                    return false;
                }

                _lastLogged[key] = now;
                return true;
            }
        }

        /// <summary>
        /// A window has expired when it is older than its length, or starts in the future because the clock moved back.
        /// </summary>
        private static bool IsExpired( DateTime startedAt, DateTime now, int minutes )
        {
            return startedAt > now || startedAt <= now.AddMinutes( -minutes );
        }

        private static int Count( Dictionary<string, Window> table, string key, DateTime now, int minutes )
        {
            Window window;
            return table.TryGetValue( key, out window ) && !IsExpired( window.StartedAt, now, minutes ) ? window.Count : 0;
        }

        private void Add( Dictionary<string, Window> table, string key, DateTime now, int minutes )
        {
            Window window;
            if ( !table.TryGetValue( key, out window ) )
            {
                if ( table == _addresses && _addresses.Count >= MaxAddressKeys )
                {
                    foreach ( var oldest in _addresses.OrderBy( kv => kv.Value.StartedAt ).Take( MaxAddressKeys / 10 ).Select( kv => kv.Key ).ToList() )
                    {
                        _addresses.Remove( oldest );
                    }
                }

                window = new Window { StartedAt = now };
                table[key] = window;
            }
            else if ( IsExpired( window.StartedAt, now, minutes ) )
            {
                window.StartedAt = now;
                window.Count = 0;
            }

            window.Count++;
        }

        /// <summary>
        /// Drops expired windows and log marks, at most once a minute.
        /// </summary>
        private void Prune( DateTime now )
        {
            if ( _lastPrunedAt <= now && _lastPrunedAt > now.AddMinutes( -1 ) )
            {
                return;
            }

            _lastPrunedAt = now;
            foreach ( var key in _addresses.Where( kv => IsExpired( kv.Value.StartedAt, now, Math.Max( VisitorWindowMinutes, BackstopWindowMinutes ) ) ).Select( kv => kv.Key ).ToList() )
            {
                _addresses.Remove( key );
            }

            foreach ( var key in _targets.Where( kv => IsExpired( kv.Value.StartedAt, now, TargetWindowMinutes ) ).Select( kv => kv.Key ).ToList() )
            {
                _targets.Remove( key );
            }

            foreach ( var key in _lastLogged.Where( kv => IsExpired( kv.Value, now, VisitorWindowMinutes ) ).Select( kv => kv.Key ).ToList() )
            {
                _lastLogged.Remove( key );
            }
        }
    }
}
