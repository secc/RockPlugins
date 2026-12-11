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
using org.secc.Cms.Utility;
using Xunit;

namespace org.secc.Cms.Tests
{
    /// <summary>
    /// ContactSenderAddress.ParseSettings, LastHop and Visitor. All ids and addresses are made up.
    /// </summary>
    public class ContactSenderAddressTests
    {
        private const string TestId = "11111111-2222-3333-4444-555555555555";
        private const string Edge = "198.51.100.7";

        private static ContactSenderSettings Settings( string ranges = "\"198.51.100.0/24\", \"2001:db8:ff::/48\"", string frontDoorId = TestId )
        {
            bool malformed;
            var settings = ContactSenderAddress.ParseSettings( "{\"FrontDoorId\":\" " + frontDoorId + " \",\"FrontDoorBackendRanges\":[" + ranges + "]}", out malformed );
            Assert.False( malformed );
            Assert.NotNull( settings );
            return settings;
        }

        private static string Visitor( string forwardedFor, string frontDoorId, ContactSenderSettings settings, out ContactSenderMode mode )
        {
            return ContactSenderAddress.Visitor( forwardedFor, "10.0.0.9", frontDoorId, settings, out mode );
        }

        [Theory]
        [InlineData( null, "10.0.0.9" )]
        [InlineData( "", "10.0.0.9" )]
        [InlineData( "203.0.113.5, not-an-address", "10.0.0.9" )]
        [InlineData( "1.1.1.1, 2.2.2.2, 203.0.113.5", "203.0.113.5" )]
        [InlineData( "203.0.113.5:4431", "203.0.113.5" )]
        [InlineData( "[2001:db8:1:2:aaaa::1]:4431", "2001:db8:1:2::/64" )]
        [InlineData( "::ffff:203.0.113.5", "203.0.113.5" )]
        public void LastHop_UsesLastEntryElseRemoteAddr( string forwardedFor, string expected )
        {
            Assert.Equal( expected, ContactSenderAddress.LastHop( forwardedFor, "10.0.0.9" ) );
        }

        [Fact]
        public void LastHop_NoAddressAtAll()
        {
            Assert.Equal( "unknown", ContactSenderAddress.LastHop( "x", "y" ) );
        }

        [Fact]
        public void LastHop_SameIpv6Network_SameKey()
        {
            Assert.Equal(
                ContactSenderAddress.LastHop( "2001:db8:1:2::10", null ),
                ContactSenderAddress.LastHop( "2001:db8:1:2:ffff:ffff:ffff:ffff", null ) );
            Assert.NotEqual(
                ContactSenderAddress.LastHop( "2001:db8:1:2::10", null ),
                ContactSenderAddress.LastHop( "2001:db8:1:3::10", null ) );
        }

        [Theory]
        [InlineData( TestId )]
        [InlineData( " 11111111-2222-3333-4444-555555555555 " )]
        [InlineData( "11111111-2222-3333-4444-55555555555A" )]
        public void Visitor_FrontDoor_UsesEntryBeforeLast( string frontDoorId )
        {
            ContactSenderMode mode;
            var settings = Settings( "\"198.51.100.0/24\"", frontDoorId.Trim().ToLowerInvariant() );
            Assert.Equal( "203.0.113.5", Visitor( "1.1.1.1, 203.0.113.5, " + Edge, frontDoorId.ToUpperInvariant(), settings, out mode ) );
            Assert.Equal( ContactSenderMode.FrontDoor, mode );
        }

        [Fact]
        public void Visitor_FrontDoor_Ipv6EdgeRangeAndIpv6Visitor()
        {
            ContactSenderMode mode;
            Assert.Equal( "2001:db8:1:2::/64", Visitor( "2001:db8:1:2::77, 2001:db8:ff:1::3", TestId, Settings(), out mode ) );
            Assert.Equal( ContactSenderMode.FrontDoor, mode );
        }

        [Theory]
        [InlineData( null )]
        [InlineData( "" )]
        [InlineData( "99999999-2222-3333-4444-555555555555" )]
        public void Visitor_FrontDoorIdMissingOrDifferent_IsDirect( string frontDoorId )
        {
            ContactSenderMode mode;
            Assert.Equal( Edge, Visitor( "203.0.113.5, " + Edge, frontDoorId, Settings(), out mode ) );
            Assert.Equal( ContactSenderMode.Direct, mode );
        }

        [Fact]
        public void Visitor_DirectRequest_IgnoresEarlierEntries()
        {
            ContactSenderMode mode;
            Assert.Equal( "192.0.2.44", Visitor( "203.0.113.5, 198.51.100.7, 192.0.2.44", null, Settings(), out mode ) );
            Assert.Equal( ContactSenderMode.Direct, mode );
        }

        [Theory]
        [InlineData( "203.0.113.5, 192.0.2.44" )]
        [InlineData( "203.0.113.5, not-an-address" )]
        [InlineData( "" )]
        public void Visitor_FrontDoorIdMatchesButLastEntryOutOfRange_HasNoKey( string forwardedFor )
        {
            ContactSenderMode mode;
            Assert.Null( Visitor( forwardedFor, TestId, Settings(), out mode ) );
            Assert.Equal( ContactSenderMode.OutOfRange, mode );
        }

        [Theory]
        [InlineData( "\"0.0.0.0/0\"" )]
        [InlineData( "\"198.0.0.0/8\"" )]
        [InlineData( "\"198.51.0.0/15\"" )]
        [InlineData( "\"2001::/31\"" )]
        [InlineData( "\"198.51.100.0\"" )]
        [InlineData( "\"198.51.100.0/33\"" )]
        [InlineData( "\"nonsense/24\"" )]
        [InlineData( "\"198.51.100.0/24/9\"" )]
        [InlineData( "null" )]
        public void Visitor_WideOrInvalidRangesAreIgnored( string ranges )
        {
            ContactSenderMode mode;
            Assert.Null( Visitor( "203.0.113.5, " + Edge, TestId, Settings( ranges ), out mode ) );
            Assert.Equal( ContactSenderMode.OutOfRange, mode );
        }

        [Theory]
        [InlineData( "\"2001:db8::/31\"", null, ContactSenderMode.OutOfRange )]
        [InlineData( "\"2001:db8::/32\"", "2001:db8:1:2::/64", ContactSenderMode.FrontDoor )]
        public void Visitor_Ipv6RangesNarrowerThanSlash32Only( string ranges, string expected, ContactSenderMode expectedMode )
        {
            ContactSenderMode mode;
            Assert.Equal( expected, Visitor( "2001:db8:1:2::77, 2001:db8:ff:1::3", TestId, Settings( ranges ), out mode ) );
            Assert.Equal( expectedMode, mode );
        }

        // Each range only matches addresses of its own family, even when the leading bytes are equal.
        [Theory]
        [InlineData( "203.0.113.5, 198.51.100.7", "\"c633:6407::/32\"" )]
        [InlineData( "203.0.113.5, c633:6407::1", "\"198.51.100.0/24\"" )]
        [InlineData( "203.0.113.5, 198.51.100.7", "\"198.51.100.7/33\"" )]
        public void Visitor_RangeOfOtherFamilyOrTooLong_IsOutOfRange( string forwardedFor, string ranges )
        {
            ContactSenderMode mode;
            Assert.Null( Visitor( forwardedFor, TestId, Settings( ranges ), out mode ) );
            Assert.Equal( ContactSenderMode.OutOfRange, mode );
        }

        [Fact]
        public void Visitor_LastEntryDifferingOnlyInFirstBit_IsOutOfRange()
        {
            ContactSenderMode mode;
            Assert.Null( Visitor( "203.0.113.5, 70.51.100.7", TestId, Settings( "\"198.51.100.0/24\"" ), out mode ) );
            Assert.Equal( ContactSenderMode.OutOfRange, mode );
        }

        [Fact]
        public void Visitor_Slash16RangeIsAccepted()
        {
            ContactSenderMode mode;
            Assert.Equal( "203.0.113.5", Visitor( "203.0.113.5, " + Edge, TestId, Settings( "\"198.51.0.0/16\"" ), out mode ) );
            Assert.Equal( ContactSenderMode.FrontDoor, mode );
        }

        [Fact]
        public void Visitor_SingleEntryWithFrontDoorHeaders_UsesThatEntry()
        {
            ContactSenderMode mode;
            Assert.Equal( Edge, Visitor( Edge, TestId, Settings(), out mode ) );
            Assert.Equal( ContactSenderMode.Direct, mode );
        }

        [Fact]
        public void Visitor_FrontDoorWithUnreadableEntryBeforeLast_UsesLast()
        {
            ContactSenderMode mode;
            Assert.Equal( Edge, Visitor( "garbage, " + Edge, TestId, Settings(), out mode ) );
            Assert.Equal( ContactSenderMode.FrontDoor, mode );
        }

        [Fact]
        public void Visitor_LastEntryDifferingOnlyInLastPrefixBit_IsOutOfRange()
        {
            ContactSenderMode mode;
            Assert.Null( Visitor( "203.0.113.5, 198.51.101.7", TestId, Settings( "\"198.51.100.0/24\"" ), out mode ) );
            Assert.Equal( ContactSenderMode.OutOfRange, mode );
        }

        [Theory]
        [InlineData( null, false )]
        [InlineData( "", false )]
        [InlineData( "   ", false )]
        [InlineData( "null", false )]
        [InlineData( "{}", false )]
        [InlineData( "{\"FrontDoorId\":\"  \",\"FrontDoorBackendRanges\":[\"198.51.100.0/24\"]}", false )]
        [InlineData( "{not json", true )]
        [InlineData( "[1,2]", true )]
        [InlineData( "{\"FrontDoorId\":\"" + TestId + "\",\"FrontDoorBackendRanges\":\"198.51.100.0/24\"}", true )]
        public void ParseSettings_BlankOrUnreadable_IsUnconfigured( string json, bool expectMalformed )
        {
            bool malformed;
            var settings = ContactSenderAddress.ParseSettings( json, out malformed );
            Assert.Null( settings );
            Assert.Equal( expectMalformed, malformed );

            ContactSenderMode mode;
            Assert.Null( Visitor( "203.0.113.5, " + Edge, TestId, settings, out mode ) );
            Assert.Equal( ContactSenderMode.Unconfigured, mode );
        }

        [Fact]
        public void ParseSettings_RepeatedValue_GivesSameResult()
        {
            bool malformed;
            var json = "{\"FrontDoorId\":\"" + TestId + "\",\"FrontDoorBackendRanges\":[\"198.51.100.0/24\"]}";
            var first = ContactSenderAddress.ParseSettings( json, out malformed );
            ContactSenderAddress.ParseSettings( "{bad", out malformed );
            Assert.True( malformed );
            var second = ContactSenderAddress.ParseSettings( json, out malformed );
            Assert.False( malformed );
            Assert.Same( second, ContactSenderAddress.ParseSettings( json, out malformed ) );
            Assert.NotNull( first );
        }
    }
}
