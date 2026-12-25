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
using org.secc.Rest.Controllers;
using Rock.Model;
using Xunit;

namespace org.secc.Rest.Tests
{
    /// <summary>
    /// ROCK-9556: when a GroupApp attendance record counts as in group, and what the leader's
    /// confirm and uncheck do to a Rock Next Gen kiosk check-in versus every other record.
    /// </summary>
    public class GroupAppAttendanceRulesTests
    {
        private const int SessionId = 555;
        private const int LeaderAliasId = 9001;
        private const int EarlierConfirmerAliasId = 8001;

        private static readonly DateTime CheckIn = new DateTime( 2026, 12, 3, 18, 55, 0 );
        private static readonly DateTime Confirmed = new DateTime( 2026, 12, 3, 19, 10, 0 );
        private static readonly DateTime Now = new DateTime( 2026, 12, 3, 19, 30, 0 );

        /// <summary>A Next Gen kiosk check-in with Enable Presence, nobody has marked it present.</summary>
        private static Attendance NextGenCheckIn() => new Attendance
        {
            DidAttend = true,
            StartDateTime = CheckIn,
            AttendanceCheckInSessionId = SessionId
        };

        /// <summary>A record the SECC kiosk or a leader created: no check-in session.</summary>
        private static Attendance NoSessionRecord( bool didAttend ) => new Attendance
        {
            DidAttend = didAttend,
            StartDateTime = CheckIn
        };

        // StatusOf

        [Fact]
        public void StatusOf_NoSession_Present()
        {
            Assert.Equal( GroupAppAttendanceRules.StatusPresent, GroupAppAttendanceRules.StatusOf( null, null ) );
        }

        [Fact]
        public void StatusOf_SessionNotMarkedPresent_CheckedIn()
        {
            Assert.Equal( GroupAppAttendanceRules.StatusCheckedIn, GroupAppAttendanceRules.StatusOf( SessionId, null ) );
        }

        [Fact]
        public void StatusOf_SessionMarkedPresent_Present()
        {
            Assert.Equal( GroupAppAttendanceRules.StatusPresent, GroupAppAttendanceRules.StatusOf( SessionId, Confirmed ) );
        }

        [Fact]
        public void StatusOf_NoSessionWithPresentTime_Present()
        {
            Assert.Equal( GroupAppAttendanceRules.StatusPresent, GroupAppAttendanceRules.StatusOf( null, Confirmed ) );
        }

        // Outside a check-in configuration with Enable Presence the rule does not apply: attended
        // alone means in group, so nothing changes for those groups.
        [Fact]
        public void StatusOf_PresenceNotEnabled_SessionWithoutPresentTimeIsPresent()
        {
            Assert.Equal( GroupAppAttendanceRules.StatusPresent,
                GroupAppAttendanceRules.StatusOf( SessionId, null, isPresenceEnabled: false ) );
        }

        [Fact]
        public void StatusOf_PresenceEnabled_SessionWithoutPresentTimeIsCheckedIn()
        {
            Assert.Equal( GroupAppAttendanceRules.StatusCheckedIn,
                GroupAppAttendanceRules.StatusOf( SessionId, null, isPresenceEnabled: true ) );
        }

        // MarkNotInGroup: self-report "not present" and "did not meet".

        [Fact]
        public void MarkNotInGroup_NextGenInPresenceArea_KeepsCheckInAndClearsPresent()
        {
            var attendance = NextGenCheckIn();
            GroupAppAttendanceRules.Confirm( attendance, LeaderAliasId, Now, isPresenceEnabled: true );

            GroupAppAttendanceRules.MarkNotInGroup( attendance, isPresenceEnabled: true );

            Assert.True( attendance.DidAttend );
            Assert.Null( attendance.PresentDateTime );
            Assert.Null( attendance.PresentByPersonAliasId );
        }

        [Fact]
        public void MarkNotInGroup_NoSessionRecord_SetsNotAttendedAsBefore()
        {
            var attendance = NoSessionRecord( didAttend: true );

            GroupAppAttendanceRules.MarkNotInGroup( attendance, isPresenceEnabled: true );

            Assert.False( attendance.DidAttend );
        }

        // Where presence is off the kiosk stamped the present time; it is left alone, as before.
        [Fact]
        public void MarkNotInGroup_SessionRecordWithoutEnablePresence_SetsNotAttendedAndKeepsKioskPresentTime()
        {
            var attendance = NextGenCheckIn();
            attendance.PresentDateTime = CheckIn;

            GroupAppAttendanceRules.MarkNotInGroup( attendance, isPresenceEnabled: false );

            Assert.False( attendance.DidAttend );
            Assert.Equal( CheckIn, attendance.PresentDateTime );
        }

        // IsListed: the GET's default must keep the deployed app working, since it shows every
        // returned record as checked.

        [Fact]
        public void IsListed_Default_ReturnsOnlyPresent()
        {
            Assert.True( GroupAppAttendanceRules.IsListed( GroupAppAttendanceRules.StatusPresent, includeCheckedIn: false ) );
            Assert.False( GroupAppAttendanceRules.IsListed( GroupAppAttendanceRules.StatusCheckedIn, includeCheckedIn: false ) );
        }

        [Fact]
        public void IsListed_IncludeCheckedIn_ReturnsBoth()
        {
            Assert.True( GroupAppAttendanceRules.IsListed( GroupAppAttendanceRules.StatusPresent, includeCheckedIn: true ) );
            Assert.True( GroupAppAttendanceRules.IsListed( GroupAppAttendanceRules.StatusCheckedIn, includeCheckedIn: true ) );
        }

        // ListOrder: with two records for one person (checked in for two services), the GET
        // returns the confirmed one, so a confirmed student never shows as only checked in.
        [Fact]
        public void ListOrder_PresentComesBeforeCheckedIn()
        {
            Assert.True( GroupAppAttendanceRules.ListOrder( GroupAppAttendanceRules.StatusPresent )
                < GroupAppAttendanceRules.ListOrder( GroupAppAttendanceRules.StatusCheckedIn ) );
        }

        // Confirm

        [Fact]
        public void Confirm_NextGenCheckIn_MarksPresentByLeader()
        {
            var attendance = NextGenCheckIn();

            GroupAppAttendanceRules.Confirm( attendance, LeaderAliasId, Now, isPresenceEnabled: true );

            Assert.True( attendance.DidAttend );
            Assert.Equal( Now, attendance.PresentDateTime );
            Assert.Equal( LeaderAliasId, attendance.PresentByPersonAliasId );
            Assert.Equal( GroupAppAttendanceRules.StatusPresent,
                GroupAppAttendanceRules.StatusOf( attendance.AttendanceCheckInSessionId, attendance.PresentDateTime ) );
        }

        [Fact]
        public void Confirm_AlreadyPresent_KeepsFirstPresentTimeAndConfirmer()
        {
            var attendance = NextGenCheckIn();
            attendance.PresentDateTime = Confirmed;
            attendance.PresentByPersonAliasId = EarlierConfirmerAliasId;

            GroupAppAttendanceRules.Confirm( attendance, LeaderAliasId, Now, isPresenceEnabled: true );

            Assert.Equal( Confirmed, attendance.PresentDateTime );
            Assert.Equal( EarlierConfirmerAliasId, attendance.PresentByPersonAliasId );
        }

        // Confirming a past day's check-in uses the check-in's own start time, so the present time
        // never lands after that day's checkout.
        [Fact]
        public void Confirm_NextGenCheckInOnPastDay_MarksPresentAtCheckInTime()
        {
            var attendance = NextGenCheckIn();

            GroupAppAttendanceRules.Confirm( attendance, LeaderAliasId, Now.AddDays( 4 ), isPresenceEnabled: true );

            Assert.True( attendance.DidAttend );
            Assert.Equal( CheckIn, attendance.PresentDateTime );
            Assert.Equal( LeaderAliasId, attendance.PresentByPersonAliasId );
        }

        // Confirming a check-in that was already checked out earlier the same day uses the check-in's
        // start time, so the present time never lands after the checkout.
        [Fact]
        public void Confirm_NextGenCheckInCheckedOutEarlierToday_MarksPresentAtCheckInTime()
        {
            var attendance = NextGenCheckIn();
            attendance.EndDateTime = Confirmed;

            GroupAppAttendanceRules.Confirm( attendance, LeaderAliasId, Now, isPresenceEnabled: true );

            Assert.Equal( CheckIn, attendance.PresentDateTime );
            Assert.Equal( LeaderAliasId, attendance.PresentByPersonAliasId );
        }

        // KeepsKioskDetails: did-not-meet and self-report leave a presence-area kiosk check-in's note
        // and start time alone, and rewrite every other record as before.

        [Fact]
        public void KeepsKioskDetails_NextGenInPresenceArea_True()
        {
            Assert.True( GroupAppAttendanceRules.KeepsKioskDetails( NextGenCheckIn(), isPresenceEnabled: true ) );
        }

        [Fact]
        public void KeepsKioskDetails_SessionRecordWithoutEnablePresence_False()
        {
            Assert.False( GroupAppAttendanceRules.KeepsKioskDetails( NextGenCheckIn(), isPresenceEnabled: false ) );
        }

        [Fact]
        public void KeepsKioskDetails_NoSessionRecord_False()
        {
            Assert.False( GroupAppAttendanceRules.KeepsKioskDetails( NoSessionRecord( didAttend: true ), isPresenceEnabled: true ) );
        }

        // A record without a check-in session is saved as before: attended, no present mark. So
        // backfilling a past meeting does not stamp today's time on it.
        [Fact]
        public void Confirm_NoSessionRecordNotAttended_MarksAttendedOnly()
        {
            var attendance = NoSessionRecord( didAttend: false );

            GroupAppAttendanceRules.Confirm( attendance, LeaderAliasId, Now, isPresenceEnabled: true );

            Assert.True( attendance.DidAttend );
            Assert.Null( attendance.PresentDateTime );
            Assert.Null( attendance.PresentByPersonAliasId );
            Assert.Equal( GroupAppAttendanceRules.StatusPresent,
                GroupAppAttendanceRules.StatusOf( attendance.AttendanceCheckInSessionId, attendance.PresentDateTime ) );
        }

        // Only proves Confirm itself never touches EndDateTime or CheckInStatus. Whether the checkout
        // survives the save is up to Rock's Attendance save hook, which derives CheckedOut from the dates.
        [Fact]
        public void Confirm_CheckedOutRecord_DoesNotTouchEndDateTimeOrStatus()
        {
            var attendance = NextGenCheckIn();
            attendance.EndDateTime = Now;
            attendance.CheckInStatus = Rock.Enums.Event.CheckInStatus.CheckedOut;

            GroupAppAttendanceRules.Confirm( attendance, LeaderAliasId, Now, isPresenceEnabled: true );

            Assert.Equal( Now, attendance.EndDateTime );
            Assert.Equal( Rock.Enums.Event.CheckInStatus.CheckedOut, attendance.CheckInStatus );
        }

        // Uncheck

        [Fact]
        public void Uncheck_NextGenConfirmed_KeepsRecordAttendedAndClearsPresent()
        {
            var attendance = NextGenCheckIn();
            GroupAppAttendanceRules.Confirm( attendance, LeaderAliasId, Now, isPresenceEnabled: true );
            attendance.Note = GroupAppAttendanceRules.ConfirmNote;

            var delete = GroupAppAttendanceRules.Uncheck( attendance, isPresenceEnabled: true );

            Assert.False( delete );
            Assert.Null( attendance.Note );
            Assert.True( attendance.DidAttend );
            Assert.Equal( SessionId, attendance.AttendanceCheckInSessionId );
            Assert.Null( attendance.PresentDateTime );
            Assert.Null( attendance.PresentByPersonAliasId );
            Assert.Equal( GroupAppAttendanceRules.StatusCheckedIn,
                GroupAppAttendanceRules.StatusOf( attendance.AttendanceCheckInSessionId, attendance.PresentDateTime ) );
        }

        [Fact]
        public void Uncheck_NoSessionRecord_DeletesAsBefore()
        {
            var attendance = NoSessionRecord( didAttend: true );

            Assert.True( GroupAppAttendanceRules.Uncheck( attendance, isPresenceEnabled: true ) );
        }

        // A kiosk check-in in a check-in configuration without Enable Presence: the kiosk set the
        // present time, so the record is deleted as before and not left "not present".
        [Fact]
        public void Uncheck_SessionRecordWithoutEnablePresence_DeletesAndLeavesPresentAlone()
        {
            var attendance = NextGenCheckIn();
            attendance.PresentDateTime = CheckIn;

            Assert.True( GroupAppAttendanceRules.Uncheck( attendance, isPresenceEnabled: false ) );
            Assert.Equal( CheckIn, attendance.PresentDateTime );
        }

        [Fact]
        public void Uncheck_KeepsANoteTheGroupAppDidNotWrite()
        {
            var attendance = NextGenCheckIn();
            attendance.Note = "Allergy pass given";

            GroupAppAttendanceRules.Uncheck( attendance, isPresenceEnabled: true );

            Assert.Equal( "Allergy pass given", attendance.Note );
        }

        // ClearPresent

        [Fact]
        public void ClearPresent_RemovesTimeAndConfirmer()
        {
            var attendance = NextGenCheckIn();
            GroupAppAttendanceRules.Confirm( attendance, LeaderAliasId, Now, isPresenceEnabled: true );

            GroupAppAttendanceRules.ClearPresent( attendance );

            Assert.Null( attendance.PresentDateTime );
            Assert.Null( attendance.PresentByPersonAliasId );
        }

        [Fact]
        public void Uncheck_ThenConfirm_MarksPresentAgain()
        {
            var attendance = NextGenCheckIn();
            GroupAppAttendanceRules.Confirm( attendance, EarlierConfirmerAliasId, Confirmed, isPresenceEnabled: true );
            GroupAppAttendanceRules.Uncheck( attendance, isPresenceEnabled: true );

            GroupAppAttendanceRules.Confirm( attendance, LeaderAliasId, Now, isPresenceEnabled: true );

            Assert.Equal( Now, attendance.PresentDateTime );
            Assert.Equal( LeaderAliasId, attendance.PresentByPersonAliasId );
        }
            [Fact]
        public void Confirm_SessionRecordOutsidePresenceArea_SetsAttendedOnly()
        {
            var attendance = NextGenCheckIn();

            GroupAppAttendanceRules.Confirm( attendance, LeaderAliasId, Now, isPresenceEnabled: false );

            Assert.True( attendance.DidAttend );
            Assert.Null( attendance.PresentDateTime );
            Assert.Null( attendance.PresentByPersonAliasId );
        }

        [Fact]
        public void DidNotMeetForDate_KioskOccurrenceOnAnotherServiceTime_DoesNotOverrideGroupOccurrence()
        {
            var occurrences = new[]
            {
                Occurrence( locationId: 10, scheduleId: 20, didNotOccur: true ),
                Occurrence( locationId: 10, scheduleId: 99, didNotOccur: null ),
            };

            Assert.True( GroupAppAttendanceRules.DidNotMeetForDate( occurrences, 10, 20 ) );
        }

        [Fact]
        public void DidNotMeetForDate_GroupOccurrenceMet_IgnoresOtherFlaggedOccurrence()
        {
            var occurrences = new[]
            {
                Occurrence( locationId: 10, scheduleId: 20, didNotOccur: false ),
                Occurrence( locationId: 11, scheduleId: 20, didNotOccur: true ),
            };

            Assert.False( GroupAppAttendanceRules.DidNotMeetForDate( occurrences, 10, 20 ) );
        }

        [Fact]
        public void DidNotMeetForDate_NoGroupOccurrence_AnyFlaggedOccurrenceCounts()
        {
            var occurrences = new[]
            {
                Occurrence( locationId: 11, scheduleId: 99, didNotOccur: true ),
            };

            Assert.True( GroupAppAttendanceRules.DidNotMeetForDate( occurrences, 10, null ) );
        }

        [Fact]
        public void DidNotMeetForDate_NoOccurrences_IsFalse()
        {
            Assert.False( GroupAppAttendanceRules.DidNotMeetForDate( new AttendanceOccurrence[0], 10, 20 ) );
        }

        private static AttendanceOccurrence Occurrence( int? locationId, int? scheduleId, bool? didNotOccur )
        {
            return new AttendanceOccurrence { LocationId = locationId, ScheduleId = scheduleId, DidNotOccur = didNotOccur };
        }
    }
}
