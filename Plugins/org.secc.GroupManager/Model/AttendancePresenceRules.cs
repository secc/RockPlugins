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
using Rock.Model;
using Rock.Web.Cache;

namespace org.secc.GroupManager.Model
{
    /// <summary>
    /// ROCK-9556: when an attendance record counts as "in group" for Group Tracker and Group Manager.
    /// Rock Next Gen check-in with Enable Presence saves a kiosk check-in with DidAttend = true and no
    /// PresentDateTime, and gives it an AttendanceCheckInSessionId. Records the SECC kiosk or a leader
    /// creates have no check-in session. So a record is in group when it is attended and either has no
    /// check-in session or someone marked it present. Same rule as GroupAppAttendanceRules in org.secc.Rest.
    /// </summary>
    public static class AttendancePresenceRules
    {
        /// <summary>Attended and in group.</summary>
        public static bool IsInGroup( bool? didAttend, int? attendanceCheckInSessionId, DateTime? presentDateTime )
        {
            return didAttend == true && ( attendanceCheckInSessionId == null || presentDateTime != null );
        }

        /// <summary>
        /// Attended and in group, applying the rule only when the group's check-in configuration has Enable
        /// Presence. Otherwise attended alone counts, as before, so nothing changes outside presence areas.
        /// </summary>
        public static bool IsInGroup( bool? didAttend, int? attendanceCheckInSessionId, DateTime? presentDateTime, bool isPresenceEnabled )
        {
            return isPresenceEnabled
                ? IsInGroup( didAttend, attendanceCheckInSessionId, presentDateTime )
                : didAttend == true;
        }

        /// <summary>Checked in at a Rock kiosk and not marked present yet.</summary>
        public static bool IsCheckedInNotPresent( bool? didAttend, int? attendanceCheckInSessionId, DateTime? presentDateTime )
        {
            return didAttend == true && attendanceCheckInSessionId != null && presentDateTime == null;
        }

        /// <summary>Checked in and not marked present, only in a check-in configuration with Enable Presence.</summary>
        public static bool IsCheckedInNotPresent( bool? didAttend, int? attendanceCheckInSessionId, DateTime? presentDateTime, bool isPresenceEnabled )
        {
            return isPresenceEnabled && IsCheckedInNotPresent( didAttend, attendanceCheckInSessionId, presentDateTime );
        }

        /// <summary>
        /// A leader confirms the person is in group: attended, and for a Rock kiosk check-in whose check-in
        /// configuration has Enable Presence also present from now if not already. Everywhere else only
        /// attended is set, as before. Sets only the dates and leaves CheckInStatus alone, so Rock's save
        /// hook works the status out from them; setting CheckInStatus directly would clear EndDateTime and
        /// undo a checkout.
        /// </summary>
        public static void Confirm( Attendance attendance, int? confirmedByPersonAliasId, bool isPresenceEnabled )
        {
            attendance.DidAttend = true;
            if ( isPresenceEnabled && attendance.AttendanceCheckInSessionId != null && attendance.PresentDateTime == null )
            {
                attendance.PresentDateTime = RockDateTime.Now;
                attendance.PresentByPersonAliasId = confirmedByPersonAliasId;
            }
        }

        /// <summary>Removes the present mark and who set it, including one the kiosk set at check-in.</summary>
        public static void ClearPresent( Attendance attendance )
        {
            attendance.PresentDateTime = null;
            attendance.PresentByPersonAliasId = null;
        }

        /// <summary>
        /// A leader marks the person not in group. A Rock kiosk check-in whose check-in configuration has
        /// Enable Presence keeps its check-in and only loses the present mark. Every other record is set
        /// to not attended, as before.
        /// </summary>
        public static void MarkNotInGroup( Attendance attendance, bool isPresenceEnabled )
        {
            if ( attendance.AttendanceCheckInSessionId != null && isPresenceEnabled )
            {
                ClearPresent( attendance );
                return;
            }

            attendance.DidAttend = false;
        }

        /// <summary>
        /// Whether the group's check-in configuration has Enable Presence turned on. Same lookup as Rock's
        /// Check-in Manager roster: walk up from the group's type to its check-in configuration.
        /// </summary>
        public static bool IsPresenceEnabled( Group group )
        {
            if ( group == null )
            {
                return false;
            }

            return GroupTypeCache.Get( group.GroupTypeId )
                ?.GetCheckInConfigurationAttributeValue( Rock.SystemKey.GroupTypeAttributeKey.CHECKIN_GROUPTYPE_ENABLE_PRESENCE )
                .AsBoolean() ?? false;
        }
    }
}
