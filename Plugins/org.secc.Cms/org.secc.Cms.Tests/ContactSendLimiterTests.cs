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
using org.secc.Cms.Utility;
using Xunit;

namespace org.secc.Cms.Tests
{
    /// <summary>
    /// ContactSendLimiter with a fake clock.
    /// </summary>
    public class ContactSendLimiterTests
    {
        private DateTime _now = new DateTime( 2026, 1, 1, 12, 0, 0, DateTimeKind.Utc );
        private readonly ContactSendLimiter _limiter;

        public ContactSendLimiterTests()
        {
            _limiter = new ContactSendLimiter( () => _now );
        }

        private ContactSendResult Send( string backstop, string visitor, params string[] targets )
        {
            return _limiter.TryRegister( backstop, visitor, targets );
        }

        [Fact]
        public void Limits_AreTheApprovedValues()
        {
            Assert.Equal( 5, ContactSendLimiter.VisitorLimit );
            Assert.Equal( 15, ContactSendLimiter.VisitorWindowMinutes );
            Assert.Equal( 20, ContactSendLimiter.TargetLimit );
            Assert.Equal( 60, ContactSendLimiter.TargetWindowMinutes );
            Assert.Equal( 200, ContactSendLimiter.BackstopLimit );
            Assert.Equal( 15, ContactSendLimiter.BackstopWindowMinutes );
        }

        [Fact]
        public void Visitor_FiveAllowedThenRefusedUntilWindowEnds()
        {
            for ( var i = 0; i < 5; i++ )
            {
                Assert.Equal( ContactSendResult.Allowed, Send( "edge", "v1", "g:" + i ) );
            }

            Assert.Equal( ContactSendResult.AddressLimit, Send( "edge", "v1", "g:9" ) );
            Assert.Equal( ContactSendResult.Allowed, Send( "edge", "v2", "g:9" ) );

            _now = _now.AddMinutes( 14 );
            Assert.Equal( ContactSendResult.AddressLimit, Send( "edge", "v1", "g:9" ) );
            _now = _now.AddMinutes( 1 );
            Assert.Equal( ContactSendResult.Allowed, Send( "edge", "v1", "g:9" ) );
        }

        [Fact]
        public void ExpiredWindow_GivesTheWholeBudgetAgain()
        {
            for ( var i = 0; i < 5; i++ )
            {
                Send( "edge", "v1", "g:" + i );
            }

            // A send just before expiry runs the once-a-minute prune, so v1's expired window is still held at 15 minutes.
            _now = _now.AddMinutes( 14.5 );
            Send( "other", "v2" );
            _now = _now.AddMinutes( 0.5 );
            for ( var i = 0; i < 5; i++ )
            {
                Assert.Equal( ContactSendResult.Allowed, Send( "edge", "v1", "g:" + i ) );
            }

            Assert.Equal( ContactSendResult.AddressLimit, Send( "edge", "v1", "g:9" ) );
        }

        [Fact]
        public void AddressCeiling_DoesNotCountTargetKeys()
        {
            for ( var i = 0; i < 100; i++ )
            {
                Send( "b" + i, null, "g:" + i );
            }

            for ( var i = 100; i < ContactSendLimiter.MaxAddressKeys; i++ )
            {
                Send( "b" + i, null );
            }

            Assert.Equal( ContactSendLimiter.MaxAddressKeys, _limiter.AddressKeyCount );
        }

        [Fact]
        public void Target_TwentyAllowedThenRefusedUntilHourEnds()
        {
            for ( var i = 0; i < 20; i++ )
            {
                Assert.Equal( ContactSendResult.Allowed, Send( "b" + i, "v" + i, "g:1" ) );
            }

            Assert.Equal( ContactSendResult.TargetLimit, Send( "b-new", "v-new", "g:1" ) );
            Assert.Equal( ContactSendResult.TargetLimit, Send( "b-new", "v-new", "pg:2", "g:1" ) );
            Assert.Equal( ContactSendResult.Allowed, Send( "b-new", "v-new", "pg:2" ) );

            _now = _now.AddMinutes( 59 );
            Assert.Equal( ContactSendResult.TargetLimit, Send( "b-new2", "v-new2", "g:1" ) );
            _now = _now.AddMinutes( 1 );
            Assert.Equal( ContactSendResult.Allowed, Send( "b-new2", "v-new2", "g:1" ) );
        }

        [Fact]
        public void Backstop_TwoHundredAllowedThenRefused()
        {
            for ( var i = 0; i < 200; i++ )
            {
                Assert.Equal( ContactSendResult.Allowed, Send( "edge", "v" + i, "g:" + i ) );
            }

            Assert.Equal( ContactSendResult.AddressLimit, Send( "edge", "v-new", "g:new" ) );
            Assert.Equal( ContactSendResult.AddressLimit, Send( "edge", null, "g:new" ) );
            Assert.Equal( ContactSendResult.Allowed, Send( "edge2", "v-new", "g:new" ) );

            _now = _now.AddMinutes( 15 );
            Assert.Equal( ContactSendResult.Allowed, Send( "edge", "v-new2", "g:new2" ) );
        }

        [Fact]
        public void BackstopAndVisitorWithSameAddress_CountSeparately()
        {
            for ( var i = 0; i < 5; i++ )
            {
                Assert.Equal( ContactSendResult.Allowed, Send( "203.0.113.5", "203.0.113.5", "g:" + i ) );
            }

            Assert.Equal( ContactSendResult.AddressLimit, Send( "203.0.113.5", "203.0.113.5", "g:9" ) );
            Assert.Equal( ContactSendResult.Allowed, Send( "203.0.113.5", null, "g:9" ) );
        }

        [Fact]
        public void Refusal_ChangesNoCountAndAddsNoKey()
        {
            for ( var i = 0; i < 20; i++ )
            {
                Send( "b" + i, "v" + i, "g:1" );
            }

            var addresses = _limiter.AddressKeyCount;
            var targets = _limiter.TargetKeyCount;

            // Target refusal: neither new address keys nor the other target are created or counted.
            Assert.Equal( ContactSendResult.TargetLimit, Send( "b-x", "v-x", "pg:7", "g:1" ) );
            Assert.Equal( addresses, _limiter.AddressKeyCount );
            Assert.Equal( targets, _limiter.TargetKeyCount );

            // Visitor refusal: the target is not created or counted.
            for ( var i = 0; i < 5; i++ )
            {
                Send( "b-y", "v-y", "g:" + ( 100 + i ) );
            }

            addresses = _limiter.AddressKeyCount;
            targets = _limiter.TargetKeyCount;
            for ( var i = 0; i < 30; i++ )
            {
                Assert.Equal( ContactSendResult.AddressLimit, Send( "b-y", "v-y", "pg:8" ) );
            }

            Assert.Equal( addresses, _limiter.AddressKeyCount );
            Assert.Equal( targets, _limiter.TargetKeyCount );

            // pg:8 was never charged by the refusals: it still has its whole budget.
            for ( var i = 0; i < 20; i++ )
            {
                Assert.Equal( ContactSendResult.Allowed, Send( "c" + i, "w" + i, "pg:8" ) );
            }
        }

        [Fact]
        public void Refusal_ByVisitorLeavesBackstopUncounted()
        {
            for ( var i = 0; i < 5; i++ )
            {
                Send( "edge", "v" + i, "g:" + i );
            }

            for ( var i = 0; i < 5; i++ )
            {
                Send( "other", "v-spent", "g:x" + i );
            }

            // Refusals for v-spent must not use any of edge's budget: 195 more sends then fill it exactly.
            for ( var i = 0; i < 50; i++ )
            {
                Assert.Equal( ContactSendResult.AddressLimit, Send( "edge", "v-spent", "g:y" ) );
            }

            for ( var i = 0; i < 195; i++ )
            {
                Assert.Equal( ContactSendResult.Allowed, Send( "edge", "u" + i, "g:u" + i ) );
            }

            Assert.Equal( ContactSendResult.AddressLimit, Send( "edge", "u-last", "g:u-last" ) );
        }

        [Fact]
        public void NullVisitor_SkipsOnlyTheVisitorBudget()
        {
            for ( var i = 0; i < 20; i++ )
            {
                Assert.Equal( ContactSendResult.Allowed, Send( "edge", null, "g:1" ) );
            }

            Assert.Equal( ContactSendResult.TargetLimit, Send( "edge", null, "g:1" ) );
            Assert.Equal( 1, _limiter.AddressKeyCount );
        }

        [Fact]
        public void NoTargets_CountsAddressesOnly()
        {
            for ( var i = 0; i < 5; i++ )
            {
                Assert.Equal( ContactSendResult.Allowed, Send( "edge", "v1" ) );
            }

            Assert.Equal( ContactSendResult.AddressLimit, Send( "edge", "v1" ) );
            Assert.Equal( 0, _limiter.TargetKeyCount );
        }

        [Fact]
        public void DuplicateTargetKeys_CountOnce()
        {
            for ( var i = 0; i < 20; i++ )
            {
                Assert.Equal( ContactSendResult.Allowed, Send( "b" + i, "v" + i, "g:1", "g:1" ) );
            }

            Assert.Equal( ContactSendResult.TargetLimit, Send( "b-x", "v-x", "g:1" ) );
        }

        [Fact]
        public void AddressEviction_NeverDropsTargetWindows()
        {
            for ( var i = 0; i < 19; i++ )
            {
                Send( "b" + i, "v" + i, "g:kept" );
            }

            var targets = _limiter.TargetKeyCount;
            for ( var i = 0; i < ContactSendLimiter.MaxAddressKeys; i++ )
            {
                Send( "fill" + i, null );
            }

            Assert.True( _limiter.AddressKeyCount <= ContactSendLimiter.MaxAddressKeys );
            Assert.Equal( targets, _limiter.TargetKeyCount );
            Assert.Equal( ContactSendResult.Allowed, Send( "b-x", "v-x", "g:kept" ) );
            Assert.Equal( ContactSendResult.TargetLimit, Send( "b-y", "v-y", "g:kept" ) );
        }

        [Fact]
        public void AddressEviction_DropsOldestTenth()
        {
            // The oldest visitor and the newest visitor have each used their whole budget.
            for ( var i = 0; i < 5; i++ )
            {
                Send( "b-first", "first" );
            }

            for ( var i = 0; i < ContactSendLimiter.MaxAddressKeys - 4; i++ )
            {
                _now = _now.AddTicks( 1 );
                Send( "fill" + i, null );
            }

            _now = _now.AddTicks( 1 );
            for ( var i = 0; i < 5; i++ )
            {
                Send( "b-last", "last" );
            }

            Assert.Equal( ContactSendLimiter.MaxAddressKeys, _limiter.AddressKeyCount );
            Send( "one-more", null );
            Assert.Equal( ContactSendLimiter.MaxAddressKeys - ContactSendLimiter.MaxAddressKeys / 10 + 1, _limiter.AddressKeyCount );

            // The oldest keys were dropped, so "first" starts again; the newest are kept.
            Assert.Equal( ContactSendResult.Allowed, Send( "b-first", "first" ) );
            Assert.Equal( ContactSendResult.AddressLimit, Send( "b-last", "last" ) );
        }

        [Fact]
        public void Prune_RunsAtMostOnceAMinute()
        {
            Send( "a", null );
            _now = _now.AddMinutes( 14.5 );
            Send( "b", null );
            _now = _now.AddMinutes( 0.5 );
            Send( "c", null );

            // "a" expired at 15 minutes but the last prune was 30 seconds ago, so it is still held.
            Assert.Equal( 3, _limiter.AddressKeyCount );
        }

        [Fact]
        public void ClockMovedBack_ResetsTheWindow()
        {
            for ( var i = 0; i < 5; i++ )
            {
                Send( "edge", "v1", "g:" + i );
            }

            Assert.Equal( ContactSendResult.AddressLimit, Send( "edge", "v1", "g:9" ) );
            _now = _now.AddMinutes( -5 );
            Assert.Equal( ContactSendResult.Allowed, Send( "edge", "v1", "g:9" ) );
        }

        [Fact]
        public void ExpiredWindows_ArePruned()
        {
            Send( "edge", "v1", "g:1" );
            _now = _now.AddMinutes( 61 );
            Send( "edge2", null );
            Assert.Equal( 1, _limiter.AddressKeyCount );
            Assert.Equal( 0, _limiter.TargetKeyCount );
        }

        [Fact]
        public void ShouldLog_OncePerKeyPerWindow()
        {
            Assert.True( _limiter.ShouldLog( "refused:edge" ) );
            Assert.False( _limiter.ShouldLog( "refused:edge" ) );
            Assert.True( _limiter.ShouldLog( "refused:other" ) );

            _now = _now.AddMinutes( 14 );
            Assert.False( _limiter.ShouldLog( "refused:edge" ) );
            _now = _now.AddMinutes( 1 );
            Assert.True( _limiter.ShouldLog( "refused:edge" ) );
        }
    }
}
