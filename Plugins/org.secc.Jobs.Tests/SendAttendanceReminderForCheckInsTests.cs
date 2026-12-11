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

using org.secc.Jobs;

using Rock.Model;

using Xunit;

namespace org.secc.Jobs.Tests
{
    /// <summary>
    /// ROCK-9556: which occurrences count as "attendance entered" for the 9 PM leader reminder.
    /// </summary>
    public class SendAttendanceReminderForCheckInsTests
    {
        private static readonly Func<AttendanceOccurrence, bool> HasAttendanceEntered =
            SendAttendanceReminderForCheckIns.HasAttendanceEntered.Compile();

        private static readonly DateTime Tapped = new DateTime( 2026, 12, 6, 18, 2, 0 );

        private static AttendanceOccurrence Occurrence( bool? didNotOccur, params Attendance[] attendees )
        {
            return new AttendanceOccurrence
            {
                DidNotOccur = didNotOccur,
                Attendees = new List<Attendance>( attendees )
            };
        }

        /// <summary>A Next Gen kiosk tap with Enable Presence: a session and no present time.</summary>
        private static Attendance UnconfirmedKioskCheckIn() =>
            new Attendance { DidAttend = true, DeviceId = 1, AttendanceCheckInSessionId = 10, PresentDateTime = null };

        /// <summary>The same tap after a leader confirmed it, or with presence off.</summary>
        private static Attendance ConfirmedKioskCheckIn() =>
            new Attendance { DidAttend = true, DeviceId = 1, AttendanceCheckInSessionId = 10, PresentDateTime = Tapped };

        /// <summary>A leader's save in Group Manager, the Group Tracker or the Group App.</summary>
        private static Attendance LeaderEntry( bool didAttend ) =>
            new Attendance { DidAttend = didAttend, AttendanceCheckInSessionId = null, PresentDateTime = null };

        /// <summary>A legacy SECC kiosk record: attended = no until a leader confirms, no session.</summary>
        private static Attendance LegacyKioskCheckIn() =>
            new Attendance { DidAttend = false, DeviceId = 1, AttendanceCheckInSessionId = null, PresentDateTime = null };

        [Fact]
        public void OnlyUnconfirmedKioskCheckIns_StillReminds()
        {
            Assert.False( HasAttendanceEntered( Occurrence( null, UnconfirmedKioskCheckIn(), UnconfirmedKioskCheckIn() ) ) );
        }

        [Fact]
        public void NoAttendees_StillReminds()
        {
            Assert.False( HasAttendanceEntered( Occurrence( false ) ) );
        }

        [Fact]
        public void ConfirmedKioskCheckIn_CountsAsEntered()
        {
            Assert.True( HasAttendanceEntered( Occurrence( null, UnconfirmedKioskCheckIn(), ConfirmedKioskCheckIn() ) ) );
        }

        [Theory]
        [InlineData( true )]
        [InlineData( false )]
        public void LeaderEntry_CountsAsEntered_PresentOrAbsent( bool didAttend )
        {
            Assert.True( HasAttendanceEntered( Occurrence( null, UnconfirmedKioskCheckIn(), LeaderEntry( didAttend ) ) ) );
        }

        [Fact]
        public void LegacyKioskCheckIn_CountsAsEntered_AsBefore()
        {
            Assert.True( HasAttendanceEntered( Occurrence( null, LegacyKioskCheckIn() ) ) );
        }

        [Fact]
        public void DidNotMeet_CountsAsEntered_EvenWithUnconfirmedCheckIns()
        {
            Assert.True( HasAttendanceEntered( Occurrence( true, UnconfirmedKioskCheckIn() ) ) );
            Assert.True( HasAttendanceEntered( Occurrence( true ) ) );
        }

        [Fact]
        public void DiffersFromRockOnlyForUnconfirmedKioskCheckIns()
        {
            // Rock's rule: Attendees.Any() || DidNotOccur == true.
            Func<AttendanceOccurrence, bool> rock = o => o.Attendees.Any() || ( o.DidNotOccur.HasValue && o.DidNotOccur.Value );

            var cases = new[]
            {
                Occurrence( null ),
                Occurrence( true ),
                Occurrence( null, LeaderEntry( true ) ),
                Occurrence( null, LeaderEntry( false ) ),
                Occurrence( null, LegacyKioskCheckIn() ),
                Occurrence( null, ConfirmedKioskCheckIn() ),
                Occurrence( true, UnconfirmedKioskCheckIn() ),
                Occurrence( null, UnconfirmedKioskCheckIn(), LeaderEntry( false ) ),
            };

            foreach ( var occurrence in cases )
            {
                Assert.Equal( rock( occurrence ), HasAttendanceEntered( occurrence ) );
            }

            Assert.True( rock( Occurrence( null, UnconfirmedKioskCheckIn() ) ) );
            Assert.False( HasAttendanceEntered( Occurrence( null, UnconfirmedKioskCheckIn() ) ) );
        }
    }
}
