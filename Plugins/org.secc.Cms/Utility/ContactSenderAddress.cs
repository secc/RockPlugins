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
using System.Net;
using System.Net.Sockets;
using Rock;
using Rock.Utility;

namespace org.secc.Cms.Utility
{
    /// <summary>
    /// How the sender's address was found for a Contact Group Leaders request.
    /// </summary>
    public enum ContactSenderMode
    {
        /// <summary>The last X-Forwarded-For entry (or REMOTE_ADDR) is the sender.</summary>
        Direct,

        /// <summary>The request came through the configured Front Door; the entry before the last is the sender.</summary>
        FrontDoor,

        /// <summary>X-Azure-FDID matched but the last entry is not in the configured Front Door ranges.</summary>
        OutOfRange,

        /// <summary>The SeccClientAddressSettings global attribute is missing, blank or unreadable.</summary>
        Unconfigured
    }

    /// <summary>
    /// The Front Door id and backend ranges from the SeccClientAddressSettings global attribute.
    /// </summary>
    public sealed class ContactSenderSettings
    {
        internal string FrontDoorId;
        internal List<Tuple<byte[], int>> Ranges = new List<Tuple<byte[], int>>();
    }

    /// <summary>
    /// Finds the address keys used by the Contact Group Leaders send limits. An IPv6 address counts as its /64
    /// network and an IPv4-mapped address as its IPv4 address.
    /// </summary>
    public static class ContactSenderAddress
    {
        /// <summary>
        /// Key of the global attribute that holds the settings JSON (FrontDoorId, FrontDoorBackendRanges).
        /// </summary>
        public const string SettingsAttributeKey = "SeccClientAddressSettings";

        private class SettingsJson
        {
            public string FrontDoorId { get; set; }
            public string[] FrontDoorBackendRanges { get; set; }
        }

        private static Tuple<string, ContactSenderSettings, bool> _parsed;

        /// <summary>
        /// Reads the settings JSON. Returns null when the value is blank, has no Front Door id, or can't be read;
        /// <paramref name="malformed"/> is true only when it can't be read. Range entries that aren't an address
        /// and prefix, or are wider than /16 (IPv4) or /32 (IPv6), are left out. Parsed once per value.
        /// </summary>
        public static ContactSenderSettings ParseSettings( string json, out bool malformed )
        {
            json = json ?? string.Empty;
            var parsed = _parsed;
            if ( parsed == null || parsed.Item1 != json )
            {
                bool isMalformed;
                parsed = Tuple.Create( json, ReadSettings( json, out isMalformed ), isMalformed );
                _parsed = parsed;
            }

            malformed = parsed.Item3;
            return parsed.Item2;
        }

        private static ContactSenderSettings ReadSettings( string json, out bool malformed )
        {
            malformed = false;
            SettingsJson value;
            try
            {
                value = json.FromJsonOrThrow<SettingsJson>();
            }
            catch
            {
                malformed = true;
                return null;
            }

            if ( value == null || value.FrontDoorId.IsNullOrWhiteSpace() )
            {
                return null;
            }

            var settings = new ContactSenderSettings { FrontDoorId = value.FrontDoorId.Trim() };
            foreach ( var range in value.FrontDoorBackendRanges ?? new string[0] )
            {
                var parts = ( range ?? string.Empty ).Trim().Split( '/' );
                IPAddress network;
                int prefix;
                if ( parts.Length == 2 && IPAddress.TryParse( parts[0], out network ) && int.TryParse( parts[1], out prefix )
                    && prefix >= ( network.AddressFamily == AddressFamily.InterNetwork ? 16 : 32 )
                    && prefix <= network.GetAddressBytes().Length * 8 )
                {
                    settings.Ranges.Add( Tuple.Create( network.GetAddressBytes(), prefix ) );
                }
            }

            return settings;
        }

        /// <summary>
        /// The last X-Forwarded-For entry when it is an address, else REMOTE_ADDR, else "unknown".
        /// </summary>
        public static string LastHop( string forwardedFor, string remoteAddr )
        {
            var hops = ( forwardedFor ?? string.Empty ).Split( ',' );
            return Key( Parse( hops[hops.Length - 1] ) ?? Parse( remoteAddr ) );
        }

        /// <summary>
        /// The sender's address key, or null when the per-visitor limit can't be keyed reliably
        /// (<see cref="ContactSenderMode.Unconfigured"/> or <see cref="ContactSenderMode.OutOfRange"/>).
        /// </summary>
        public static string Visitor( string forwardedFor, string remoteAddr, string frontDoorIdHeader, ContactSenderSettings settings, out ContactSenderMode mode )
        {
            if ( settings == null )
            {
                mode = ContactSenderMode.Unconfigured;
                return null;
            }

            if ( !string.Equals( ( frontDoorIdHeader ?? string.Empty ).Trim(), settings.FrontDoorId, StringComparison.OrdinalIgnoreCase ) )
            {
                mode = ContactSenderMode.Direct;
                return LastHop( forwardedFor, remoteAddr );
            }

            var hops = ( forwardedFor ?? string.Empty ).Split( ',' );
            var last = Parse( hops[hops.Length - 1] );
            if ( last == null || !settings.Ranges.Any( r => IsInRange( last, r.Item1, r.Item2 ) ) )
            {
                mode = ContactSenderMode.OutOfRange;
                return null;
            }

            // A single entry has no client entry before it, so it is used as is.
            mode = hops.Length < 2 ? ContactSenderMode.Direct : ContactSenderMode.FrontDoor;
            return Key( ( hops.Length < 2 ? null : Parse( hops[hops.Length - 2] ) ) ?? last );
        }

        private static bool IsInRange( IPAddress address, byte[] network, int prefix )
        {
            var addressBytes = address.GetAddressBytes();
            if ( addressBytes.Length != network.Length )
            {
                return false;
            }

            for ( var bit = 0; bit < prefix; bit++ )
            {
                var mask = 0x80 >> ( bit % 8 );
                if ( ( addressBytes[bit / 8] & mask ) != ( network[bit / 8] & mask ) )
                {
                    return false;
                }
            }

            return true;
        }

        private static IPAddress Parse( string hop )
        {
            IPAddress address;
            if ( !IPAddress.TryParse( WebRequestHelper.GetXForwardedForIpAddress( ( hop ?? string.Empty ).Trim() ), out address ) )
            {
                return null;
            }

            return address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
        }

        private static string Key( IPAddress address )
        {
            if ( address == null )
            {
                return "unknown";
            }

            if ( address.AddressFamily != AddressFamily.InterNetworkV6 )
            {
                return address.ToString();
            }

            var bytes = address.GetAddressBytes();
            Array.Clear( bytes, 8, 8 );
            return new IPAddress( bytes ) + "/64";
        }
    }
}
