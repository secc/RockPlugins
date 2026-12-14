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
using System;
using System.Collections.Generic;
using System.Data.Entity;
using System.Linq;
using System.Linq.Expressions;
using System.Net;
using System.Web.Http;
using Rock;
using Rock.Data;
using Rock.Model;
using Rock.Rest;
using Rock.Web.Cache;

namespace org.secc.Rest.Controllers
{
    public partial class GroupAppAttendanceController : ApiControllerBase
    {
        private readonly RockContext _context;

        public GroupAppAttendanceController() : this( new RockContext() )
        {
        }

        // The tests pass a context that never connects.
        protected GroupAppAttendanceController( RockContext context )
        {
            _context = context;
        }

        /// <summary>
        /// Get all the attendance records for a group based on the occurrence date
        /// </summary>
        /// <param name="groupId"></param>        
        /// <param name="occurrenceDate"></param>
        /// <param name="includeCheckedIn">
        /// ROCK-9556: also return members checked in at a Next Gen kiosk whom no leader has confirmed yet,
        /// with Status "CheckedIn". Without it the list holds only members in group (Status "Present"),
        /// which is what apps that read any returned row as "attended" expect.
        /// </param>
        /// <returns></returns>
        [HttpGet]
        [System.Web.Http.Route( "api/GroupApp/Attendance/{groupId}/{occurrenceDate}" )]
        public IHttpActionResult GetGroupAttendance( int groupId, DateTime occurrenceDate, bool includeCheckedIn = false )
        {
            var currentUser = GetCurrentUserLogin();
            if ( currentUser == null )
                return StatusCode( HttpStatusCode.Unauthorized );

            var group = FindGroup( groupId );
            if ( group == null )
                return NotFound();

            var isGroupLeader = IsActiveGroupLeader( groupId, currentUser.Person.Id );

            // Active leaders, and people with Edit and Manage Members permission on the group (not through a group role).
            if ( !isGroupLeader && !HasSecurityGrant( group, currentUser.Person ) )
                return StatusCode( HttpStatusCode.Forbidden );

            return GroupAttendanceResult( group, occurrenceDate, includeCheckedIn );
        }

        // Runs once GetGroupAttendance allows the caller.
        protected virtual IHttpActionResult GroupAttendanceResult( Group group, DateTime occurrenceDate, bool includeCheckedIn )
        {
            var isPresenceEnabled = IsPresenceEnabled( group );
            var attendees = new AttendanceService( _context )
                .Queryable()
                .Where(
                    a => a.Occurrence.GroupId == group.Id &&
                    a.Occurrence.OccurrenceDate == occurrenceDate &&
                    a.DidAttend == true
                )
                .Select( a => new
                {
                    a.PersonAlias.PersonId,
                    a.OccurrenceId,
                    a.Id,
                    a.AttendanceCheckInSessionId,
                    a.PresentDateTime
                } )
                .ToList()
                .Select( a => new
                {
                    a.PersonId,
                    a.OccurrenceId,
                    a.Id,
                    Status = GroupAppAttendanceRules.StatusOf( a.AttendanceCheckInSessionId, a.PresentDateTime, isPresenceEnabled )
                } )
                .Where( a => GroupAppAttendanceRules.IsListed( a.Status, includeCheckedIn ) )
                // ROCK-9556: one row per person. A student checked in for two services has two records,
                // and the app keys rows by member, so a confirmed record must win over a checked-in one.
                .GroupBy( a => a.PersonId )
                .Select( g => g
                    .OrderBy( a => GroupAppAttendanceRules.ListOrder( a.Status ) )
                    .ThenBy( a => a.Id )
                    .First() )
                .ToList();

            var attendeePersonIds = attendees.Select( a => a.PersonId ).ToList();

            var groupMembers = new GroupMemberService( _context )
                .Queryable()
                .Where( gm => gm.GroupId == group.Id && attendeePersonIds.Contains( gm.Person.Id ) )
                .Select( gm => new
                {
                    gm.PersonId,
                    gm.Id
                } )
                .ToList();

            var occurrences = new AttendanceOccurrenceService( _context )
            .Queryable()
            .Where( o => o.GroupId == group.Id && o.OccurrenceDate == occurrenceDate )
            .ToList();

            // ROCK-9556: "did not meet" is one answer for the date. Kiosk check-ins sit on the kiosk's own
            // room and service time, so a per-row flag from their occurrence would read "met" and untick the
            // app's box. Read the occurrence PostDidNotMeet writes (group location, group schedule), and fall
            // back to any flagged occurrence when that one does not exist.
            var didNotMeetForDate = GroupAppAttendanceRules.DidNotMeetForDate( occurrences, GetGroupLocationId( group ), group.ScheduleId );

            var finalResult = from attendee in attendees
                              join groupMember in groupMembers on attendee.PersonId equals groupMember.PersonId
                              join occurrence in occurrences on attendee.OccurrenceId equals occurrence.Id
                              select new
                              {
                                  AttendanceId = attendee.Id,
                                  GroupMemberId = groupMember.Id,
                                  attendee.OccurrenceId,
                                  DidNotMeet = ( bool? ) didNotMeetForDate,
                                  attendee.Status
                              };

            if ( !finalResult.Any() )
            {
                return Ok( new { DidNotMeet = didNotMeetForDate } );
            }

            return Ok( finalResult );
        }

        /// <summary>
        /// Post an attendance record with a groupId, occurrenceDate, and groupMemberId
        /// </summary>
        /// <returns>IHttpActionResult</returns>
        [HttpPost]
        [System.Web.Http.Route( "api/GroupApp/Attendance/" )]
        public IHttpActionResult PostGroupAttendance( int groupId, DateTime occurrenceDate, int groupMemberId, int? scheduleId = null, int? locationId = null )
        {
            var currentUser = UserLoginService.GetCurrentUser();
            if ( currentUser == null )
                return StatusCode( HttpStatusCode.Unauthorized );

            var group = new GroupService( _context ).Get( groupId );
            if ( group == null )
                return NotFound();

            // Check if the current user is a leader in this group
            var isGroupLeader = new GroupMemberService( _context )
                .Queryable()
                .Any( gm => gm.GroupId == groupId
                       && gm.PersonId == currentUser.Person.Id
                       && gm.GroupRole.IsLeader == true
                       && gm.GroupMemberStatus == GroupMemberStatus.Active );

            if ( !isGroupLeader )
                return StatusCode( HttpStatusCode.Forbidden );

            // Look up the member by id AND group, so a leader can't confirm attendance for a
            // GroupMember outside the group they lead.
            var groupMember = new GroupMemberService( _context ).Queryable()
                .FirstOrDefault( gm => gm.Id == groupMemberId && gm.GroupId == groupId );
            if ( groupMember == null )
                return NotFound();

            var attendanceService = new AttendanceService( _context );

            // Base match: this person's attendance for the group on this date.
            var matchQuery = attendanceService
                .Queryable( "PersonAlias" )
                .Where( a => a.Occurrence.GroupId == groupId
                          && a.Occurrence.OccurrenceDate == occurrenceDate
                          && a.PersonAlias.PersonId == groupMember.PersonId );

            Attendance attendanceItem = null;
            if ( locationId.HasValue )
            {
                // Caller knows the room (e.g. groups whose app sends a locationId) — treat it as authoritative
                // and match within it, honoring schedule too if given. Don't fall back across locations; a
                // supplied location is the caller's intent (preserves the original per-location behavior).
                var locatedQuery = matchQuery.Where( a => a.Occurrence.LocationId == locationId );
                if ( scheduleId.HasValue )
                {
                    locatedQuery = locatedQuery.Where( a => a.Occurrence.ScheduleId == scheduleId );
                }
                attendanceItem = locatedQuery
                    .OrderByDescending( a => a.AttendanceCodeId )
                    .ThenBy( a => a.Id )
                    .FirstOrDefault();
            }
            else
            {
                // No location supplied (the kiosk/student confirm): reconcile by group + person + date, since
                // the kiosk's room/schedule come from check-in config the app can't know. Schedule is a soft
                // preference (the app tends to send the group's own schedule, not the kiosk's). Kiosk row
                // (non-null AttendanceCode) sorts first in each pass.
                if ( scheduleId.HasValue )
                {
                    attendanceItem = matchQuery
                        .Where( a => a.Occurrence.ScheduleId == scheduleId )
                        .OrderByDescending( a => a.AttendanceCodeId )
                        .ThenBy( a => a.Id )
                        .FirstOrDefault();
                }
                if ( attendanceItem == null )
                {
                    attendanceItem = matchQuery
                        .OrderByDescending( a => a.AttendanceCodeId )
                        .ThenBy( a => a.Id )
                        .FirstOrDefault();
                }
            }
            if ( attendanceItem == null )
            {
                // No existing attendance for this person/group/date — create one marked present.
                // Create at the group's location (the same one "did not meet" uses); the match above stays
                // location-agnostic.
                var createLocationId = locationId ?? GetGroupLocationId( group );
                // ROCK-9556: without a scheduleId from the app, use the group's own schedule, as
                // PostDidNotMeet does. An occurrence with no schedule is invisible to the attendance
                // reminder job, so a leader who only added walk-ins would still be reminded.
                var createScheduleId = scheduleId ?? group.ScheduleId;
                var attendancePerson = new PersonService( _context ).Get( groupMember.PersonId );
                if ( attendancePerson != null && attendancePerson.PrimaryAliasId.HasValue )
                {
                    attendanceItem = attendanceService.AddOrUpdate( attendancePerson.PrimaryAliasId.Value, occurrenceDate, groupId, createLocationId, createScheduleId, group.CampusId );
                }
            }

            if ( attendanceItem == null )
            {
                // Couldn't find or create a row (e.g. the person has no primary alias) — don't report success.
                return NotFound();
            }

            // ROCK-9556: the leader's confirm is what makes a Next Gen kiosk check-in count as in group.
            GroupAppAttendanceRules.Confirm( attendanceItem, currentUser.Person.PrimaryAliasId, RockDateTime.Now, IsPresenceEnabled( group ) );
            attendanceItem.Note = GroupAppAttendanceRules.ConfirmNote;
            // Use the scalar PrimaryAliasId (not the PrimaryAlias nav, which can be null and NPE).
            attendanceItem.ModifiedByPersonAliasId = currentUser.Person.PrimaryAliasId;
            if ( attendanceItem.CreatedByPersonAliasId == null )
            {
                attendanceItem.CreatedByPersonAliasId = currentUser.Person.PrimaryAliasId;
            }

            _context.SaveChanges();

            return Ok();
        }

        /// <summary>
        /// Deletes an attendance record if the current user is a group leader for the group.
        /// </summary>
        /// <param name="attendanceId">The attendance record ID.</param>
        /// <returns>IHttpActionResult</returns>
        [HttpDelete]
        [System.Web.Http.Route( "api/GroupApp/Attendances/{attendanceId}" )]
        public IHttpActionResult DeleteAttendance( int attendanceId )
        {
            var currentUser = UserLoginService.GetCurrentUser();
            if ( currentUser == null )
                return StatusCode( HttpStatusCode.Unauthorized );

            var attendanceService = new AttendanceService( _context );
            var attendance = attendanceService.Get( attendanceId );
            if ( attendance == null )
                return NotFound();

            // Get the group for this attendance
            var group = attendance.Occurrence?.Group;
            if ( group == null )
                return NotFound();

            // Check if the current user is a leader in this group
            var isGroupLeader = new GroupMemberService( _context )
                .Queryable()
                .Any( gm => gm.GroupId == group.Id
                        && gm.PersonId == currentUser.Person.Id
                        && gm.GroupRole.IsLeader == true
                        && gm.GroupMemberStatus == GroupMemberStatus.Active );

            if ( !isGroupLeader )
                return StatusCode( HttpStatusCode.Forbidden );

            // ROCK-9556: a Rock kiosk check-in in a check-in configuration with Enable Presence is kept and
            // only loses the leader's present mark, so the check-in itself is not lost and Rock shows it
            // as checked in, not present. Every other record is deleted as before.
            if ( GroupAppAttendanceRules.Uncheck( attendance, IsPresenceEnabled( group ) ) )
            {
                attendanceService.Delete( attendance );
            }
            else
            {
                attendance.ModifiedByPersonAliasId = currentUser.Person.PrimaryAliasId;
            }
            _context.SaveChanges();

            return Ok();
        }


        /// <summary>
        /// Endpoint to check if self has been marked present
        /// </summary>
        /// <returns>IHttpActionResult</returns>
        [HttpGet]
        [System.Web.Http.Route( "api/GroupApp/Attendance/SelfReport" )]
        public IHttpActionResult GetSelfReport( int groupId )
        {
            var currentUser = UserLoginService.GetCurrentUser();
            if ( currentUser == null )
            {
                return StatusCode( HttpStatusCode.Unauthorized );
            }

            var group = new GroupService( _context ).Get( groupId );
            if ( group == null )
            {
                return NotFound();
            }

            // Check if the person is a member of the group
            var groupMemberService = new GroupMemberService( _context );
            var groupMember = groupMemberService
                .Queryable()
                .Where( gm => gm.GroupId == groupId && gm.PersonId == currentUser.Person.Id )
                .FirstOrDefault();

            if ( groupMember == null )
            {
                return StatusCode( HttpStatusCode.Forbidden );
            }

            // Get today's occurrence date
            var occurrenceDate = RockDateTime.Today;

            // Get the group's schedule
            var schedule = group.Schedule;
            if ( schedule == null )
            {
                return BadRequest( "Group does not have a schedule." );
            }

            var occurrences = GetListOfOccurrences( group );

            // boolean that represents if the first or second occurrence in occurrences happens today
            var occurrenceToday = occurrences.Take( 2 ).FirstOrDefault( o => o.OccurrenceDate.Date == occurrenceDate.Date );

            if ( !occurrences.Any() || occurrenceToday == null )
            {
                return BadRequest( "No occurrence scheduled for today." );
            }

            // Check if the current occurrence was set to DidNotMeet and return an error if it was
            if ( occurrenceToday.DidNotMeet == true )
            {
                return BadRequest( "This attendance occurrence was marked as \"Did Not Meet\"." );
            }

            // check if there is attendance record for the currentuser for the occurrence
            var attendanceService = new AttendanceService( _context );
            // ROCK-9556: same in-group rule as the leader's list, so a Rock kiosk check-in nobody has
            // marked present does not read as present here either.
            var isPresenceEnabled = IsPresenceEnabled( group );
            var isPresent = attendanceService
                .Queryable()
                .Where( a => a.Occurrence.GroupId == groupId && a.Occurrence.OccurrenceDate == occurrenceDate && a.PersonAlias.PersonId == currentUser.Person.Id && a.DidAttend == true )
                .Select( a => new { a.AttendanceCheckInSessionId, a.PresentDateTime } )
                .ToList()
                .Any( a => GroupAppAttendanceRules.StatusOf( a.AttendanceCheckInSessionId, a.PresentDateTime, isPresenceEnabled ) == GroupAppAttendanceRules.StatusPresent );

            return Ok( isPresent );
        }

        /// <summary>
        /// Endpoint to mark self present or not
        /// </summary>
        /// <returns>IHttpActionresult</returns>
        [HttpPost]
        [System.Web.Http.Route( "api/GroupApp/Attendance/SelfReport" )]
        public IHttpActionResult PostSelfReport( int groupId, int? locationId = null, bool? present = true )
        {
            var currentUser = UserLoginService.GetCurrentUser();
            if ( currentUser == null )
            {
                return StatusCode( HttpStatusCode.Unauthorized );
            }

            if ( currentUser.Person.AgeClassification != AgeClassification.Adult )
            {
                return StatusCode( HttpStatusCode.Forbidden );
            }

            var group = new GroupService( _context ).Get( groupId );
            if ( group == null )
            {
                return NotFound();
            }

            // Check if the person is a member of the group
            var groupMemberService = new GroupMemberService( _context );
            var groupMember = groupMemberService
                .Queryable()
                .Where( gm => gm.GroupId == groupId && gm.PersonId == currentUser.Person.Id )
                .FirstOrDefault();

            if ( groupMember == null )
            {
                return StatusCode( HttpStatusCode.Forbidden );
            }

            // Get today's occurrence date
            var occurrenceDate = RockDateTime.Today;

            // Get the group's schedule
            var schedule = group.Schedule;
            if ( schedule == null )
            {
                return BadRequest( "Group does not have a schedule." );
            }

            var occurrences = GetListOfOccurrences( group );

            // boolean that represents if the first or second occurrence in occurrences happens today
            var occurrenceToday = occurrences.Take( 2 ).FirstOrDefault( o => o.OccurrenceDate.Date == occurrenceDate.Date );

            if ( !occurrences.Any() || occurrenceToday == null )
            {
                return BadRequest( "No occurrence scheduled for today." );
            }

            // Check if current time is within one hour before or after the scheduled start time
            var currentTime = RockDateTime.Now;
            if ( currentTime < occurrences.FirstOrDefault()?.StartDateTime?.AddHours( -1 ) || currentTime > occurrences.FirstOrDefault()?.StartDateTime?.AddHours( 1 ) )
            {
                return BadRequest( "You can only mark attendance within one hour before or after the scheduled start time." );
            }

            // Check if the current occurrence was set to DidNotMeet and return an error if it was
            if ( occurrences.FirstOrDefault()?.DidNotMeet == true )
            {
                return BadRequest( "This attendance occurrence was marked as \"Did Not Meet\"." );
            }

            // Get the group's location
            locationId = locationId ?? GetGroupLocationId( group );

            // Find or create the AttendanceOccurrence
            var attendanceOccurrenceService = new AttendanceOccurrenceService( _context );
            var occurrence = attendanceOccurrenceService.GetOrAdd( occurrenceDate, groupId, locationId, schedule.Id );

            // Mark attendance
            var attendanceService = new AttendanceService( _context );
            var attendance = attendanceService
                .Queryable()
                .Where( a => a.OccurrenceId == occurrence.Id && a.PersonAlias.PersonId == currentUser.Person.Id )
                .FirstOrDefault();

            if ( attendance == null )
            {
                attendance = new Attendance
                {
                    OccurrenceId = occurrence.Id,
                    PersonAliasId = currentUser.Person.PrimaryAliasId.Value,
                    DidAttend = present,
                    Note = "Self check-in via Group App",
                    StartDateTime = currentTime
                };
                attendanceService.Add( attendance );
            }
            else
            {
                var isPresenceEnabled = IsPresenceEnabled( group );

                // ROCK-9556: a Rock kiosk check-in in a presence area keeps its own note and check-in
                // time. Every other record is rewritten, as before.
                if ( !GroupAppAttendanceRules.KeepsKioskDetails( attendance, isPresenceEnabled ) )
                {
                    attendance.Note = "Self check-in via Group App";
                    attendance.StartDateTime = currentTime;
                }

                // ROCK-9556: on a Rock kiosk check-in in a presence area, the present mark follows the
                // self-report and the check-in itself is kept. Every other record is set as before.
                if ( present == true )
                {
                    GroupAppAttendanceRules.Confirm( attendance, currentUser.Person.PrimaryAliasId, currentTime, isPresenceEnabled );
                }
                else
                {
                    GroupAppAttendanceRules.MarkNotInGroup( attendance, isPresenceEnabled );
                }
            }

            _context.SaveChanges();

            if ( present == true )
                return Ok( "You have been marked present." );
            else
                return Ok( "You have been marked not present." );
        }


        /// <summary>
        /// Endpoint to mark "We Did Not Meet"
        /// </summary>
        /// <returns>IHttpActionResult</returns>
        [HttpPost]
        [System.Web.Http.Route( "api/GroupApp/Attendance/DidNotMeet" )]
        public IHttpActionResult PostDidNotMeet( int groupId, DateTime occurrenceDate, int? scheduleId = null, int? locationId = null, bool didNotMeet = true )
        {
            var currentUser = UserLoginService.GetCurrentUser();
            if ( currentUser == null )
                return StatusCode( HttpStatusCode.Unauthorized );

            var group = new GroupService( _context ).Get( groupId );
            if ( group == null )
                return NotFound();

            // Check if the current user is a leader in this group
            var isGroupLeader = new GroupMemberService( _context )
                .Queryable()
                .Any( gm => gm.GroupId == groupId
                       && gm.PersonId == currentUser.Person.Id
                       && gm.GroupRole.IsLeader == true
                       && gm.GroupMemberStatus == GroupMemberStatus.Active );

            if ( !isGroupLeader )
                return StatusCode( HttpStatusCode.Forbidden );

            locationId = locationId ?? GetGroupLocationId( group );

            scheduleId = scheduleId ?? group.ScheduleId ?? null;

            var attendanceOccurrenceService = new AttendanceOccurrenceService( _context );
            var occurrence = attendanceOccurrenceService.GetOrAdd( occurrenceDate, groupId, locationId, scheduleId );
            occurrence.DidNotOccur = didNotMeet;

            if ( ( bool ) !didNotMeet )
            {
                _context.SaveChanges();

                return Ok();
            }

            var attendanceService = new AttendanceService( _context );


            var attendanceData = attendanceService
                .Queryable( "PersonAlias" )
                .Where( a => a.Occurrence.GroupId == groupId && a.Occurrence.LocationId == locationId && a.Occurrence.OccurrenceDate == occurrenceDate );


            if ( scheduleId.HasValue )
            {
                attendanceData = attendanceData.Where( a => a.Occurrence.ScheduleId == scheduleId );
            }

            var attendanceItems = attendanceData.ToList();
            var isPresenceEnabled = IsPresenceEnabled( group );

            foreach ( var attendanceItem in attendanceItems )
            {
                // ROCK-9556: a Rock kiosk check-in in a presence area keeps its check-in and loses only
                // the present mark. Every other record is set to not attended, as before.
                GroupAppAttendanceRules.MarkNotInGroup( attendanceItem, isPresenceEnabled );
                // A kiosk check-in in a presence area stays attended, so it keeps its own note. Writing
                // "Group did not meet" on it would also outlast an undo of did-not-meet.
                if ( !GroupAppAttendanceRules.KeepsKioskDetails( attendanceItem, isPresenceEnabled ) )
                {
                    attendanceItem.Note = "Group did not meet";
                }
                // Scalar PrimaryAliasId, not the PrimaryAlias nav (which can be null and NPE).
                attendanceItem.ModifiedByPersonAliasId = currentUser.Person.PrimaryAliasId;
                if ( attendanceItem.CreatedByPersonAliasId == null )
                {
                    attendanceItem.CreatedByPersonAliasId = currentUser.Person.PrimaryAliasId;
                }
            }

            // ROCK-9556: a kiosk check-in usually sits on the kiosk's own room and service time, so the
            // loop above never reaches it. A leader can still confirm it from the app, and it would stay
            // present on a date the group did not meet. Take the present mark off those too. The check-in
            // itself is kept.
            if ( isPresenceEnabled )
            {
                var handledIds = attendanceItems.Select( a => a.Id ).ToList();
                var otherKioskItems = attendanceService
                    .Queryable()
                    .Where( a => a.Occurrence.GroupId == groupId
                              && a.Occurrence.OccurrenceDate == occurrenceDate
                              && a.AttendanceCheckInSessionId != null
                              && a.PresentDateTime != null
                              && !handledIds.Contains( a.Id ) )
                    .ToList();

                foreach ( var kioskItem in otherKioskItems )
                {
                    GroupAppAttendanceRules.Uncheck( kioskItem, isPresenceEnabled );
                    kioskItem.ModifiedByPersonAliasId = currentUser.Person.PrimaryAliasId;
                }
            }

            _context.SaveChanges();

            return Ok();
        }

        /// <summary>
        /// Returns the possible schedules for the provided group ID
        /// </summary>
        /// <param name="groupId">The group ID</param>
        /// <returns>List<Group></returns> 
        [HttpGet]
        [System.Web.Http.Route( "api/GroupApp/AttendanceSchedules/{groupId}" )]
        public IHttpActionResult GetAttendanceSchedules( int groupId )
        {
            var currentUser = GetCurrentUserLogin();
            if ( currentUser == null )
                return StatusCode( HttpStatusCode.Unauthorized );

            var group = FindGroup( groupId );
            if ( group == null )
                return NotFound();

            var isGroupLeader = IsActiveGroupLeader( groupId, currentUser.Person.Id );

            // Active leaders, and people with Edit and Manage Members permission on the group (not through a group role).
            if ( !isGroupLeader && !HasSecurityGrant( group, currentUser.Person ) )
                return StatusCode( HttpStatusCode.Forbidden );

            return AttendanceSchedulesResult( group );
        }

        // Runs once GetAttendanceSchedules allows the caller.
        protected virtual IHttpActionResult AttendanceSchedulesResult( Group group )
        {
            if ( group.Schedule == null )
                return NotFound();

            // Get all attendance occurrences from the past 12 months for this group
            var startDate = RockDateTime.Today.AddYears( -1 );
            var endDate = RockDateTime.Today.AddDays( 1 );

            var attendanceOccurrenceService = new AttendanceOccurrenceService( _context );
            var existingOccurrences = attendanceOccurrenceService
                .Queryable()
                .Include( o => o.Schedule )
                .AsNoTracking()
                .Where( o => o.GroupId == group.Id )
                .Where( o => o.OccurrenceDate >= startDate && o.OccurrenceDate < endDate )
                .ToList();

            // Get occurrences based on group's schedule if it exists
            var scheduledOccurrences = new List<GroupScheduleOccurence>();
            if ( group.Schedule != null )
            {
                scheduledOccurrences = GetListOfOccurrences( group );
            }

            // Add any attendance occurrences that aren't in the scheduled occurrences
            var existingOccurrenceIds = scheduledOccurrences
                .Where( o => o.OccurrenceId.HasValue )
                .Select( o => o.OccurrenceId.Value )
                .ToList();

            var missingOccurrences = existingOccurrences
                .Where( o => !existingOccurrenceIds.Contains( o.Id ) )
                .ToList();

            foreach ( var occurrence in missingOccurrences )
            {
                var startDateTime = occurrence.Schedule?.GetNextStartDateTime( occurrence.OccurrenceDate )
                    ?? ( ( bool ) ( occurrence.Schedule?.WeeklyTimeOfDay.HasValue )
                        ? occurrence.OccurrenceDate.Add( occurrence.Schedule.WeeklyTimeOfDay.Value )
                        : occurrence.OccurrenceDate );

                scheduledOccurrences.Add( new GroupScheduleOccurence
                {
                    OccurrenceId = occurrence.Id,
                    GroupId = occurrence.GroupId,
                    LocationId = occurrence.LocationId,
                    ScheduleId = occurrence.ScheduleId,
                    OccurrenceDate = occurrence.OccurrenceDate,
                    StartDateTime = startDateTime,
                    DidNotMeet = occurrence.DidNotOccur
                } );
            }

            // Sort by date descending so most recent occurrences appear first
            var sortedOccurrences = scheduledOccurrences
                .OrderByDescending( o => o.OccurrenceDate )
                .ToList();

            return Ok( sortedOccurrences );
        }

        protected virtual UserLogin GetCurrentUserLogin() => UserLoginService.GetCurrentUser();

        protected virtual Group FindGroup( int groupId ) => new GroupService( _context ).Get( groupId );

        private bool IsActiveGroupLeader( int groupId, int personId ) => AnyGroupMember( GroupMemberServiceHelper.ActiveLeaderOf( groupId, personId ) );

        protected virtual bool AnyGroupMember( Expression<Func<GroupMember, bool>> predicate ) => new GroupMemberService( _context ).Queryable().Any( predicate );

        protected virtual bool Authorized( Rock.Security.ISecured entity, string action, Person person ) => Rock.Security.Authorization.Authorized( entity, action, person );

        /// <summary>
        /// ROCK-9556: whether the group's check-in configuration has Enable Presence turned on. Uses the
        /// same lookup as Rock's Check-in Manager roster, which walks up from the group's type to its
        /// check-in configuration. False for a group that is not under a check-in configuration.
        /// </summary>
        protected virtual bool IsPresenceEnabled( Group group )
        {
            return GroupTypeCache.Get( group.GroupTypeId )
                ?.GetCheckInConfigurationAttributeValue( Rock.SystemKey.GroupTypeAttributeKey.CHECKIN_GROUPTYPE_ENABLE_PRESENCE )
                .AsBoolean() ?? false;
        }

        private bool HasSecurityGrant( Group group, Person person ) => GroupMemberServiceHelper.HasSecurityGrant( action => Authorized( group, action, person ) );

        /// <summary>
        /// The location the Group App records a group's attendance against, chosen the same way the Group App's
        /// location endpoint (GroupAppGroupLocationController) chooses the address it shows: Meeting Location
        /// first, then Home, then the group's first location; null when the group has none. Every location pick
        /// in this controller uses it, so attendance, "did not meet" and self check-in land on the same occurrence.
        /// </summary>
        /// <remarks>
        /// Never returns 0. The old pick selected the non-nullable LocationId before FirstOrDefault(), so a group
        /// whose only location had no type got 0 and every "did not meet" and self check-in failed with an
        /// AttendanceOccurrence -> Location foreign key error (ROCK-9170).
        /// </remarks>
        internal static int? GetGroupLocationId( Group group )
        {
            var meetingTypeId = Rock.Web.Cache.DefinedValueCache.Get( Rock.SystemGuid.DefinedValue.GROUP_LOCATION_TYPE_MEETING_LOCATION.AsGuid() )?.Id;
            var homeTypeId = Rock.Web.Cache.DefinedValueCache.Get( Rock.SystemGuid.DefinedValue.GROUP_LOCATION_TYPE_HOME.AsGuid() )?.Id;

            return group.GroupLocations
                .OrderByDescending( l => meetingTypeId.HasValue && l.GroupLocationTypeValueId == meetingTypeId )
                .ThenByDescending( l => homeTypeId.HasValue && l.GroupLocationTypeValueId == homeTypeId )
                .ThenBy( l => l.Id )
                .Select( l => ( int? ) l.LocationId )
                .FirstOrDefault();
        }

        internal List<GroupScheduleOccurence> GetListOfOccurrences( Group group )
        {
            RockContext rockContext = _context;
            var startDate = RockDateTime.Today.AddYears( -1 );
            var enddate = RockDateTime.Today.AddDays( 1 );

            var existingOccurrences = new AttendanceOccurrenceService( rockContext )
                .Queryable()
                .Include( o => o.Schedule )
                .AsNoTracking()
                .Where( g => g.GroupId == group.Id )
                .Where( o => o.OccurrenceDate >= startDate && o.OccurrenceDate < enddate )
                .ToList();

            var occurrences = new List<GroupScheduleOccurence>();

            var groupLocationId = GetGroupLocationId( group );

            if ( group.Schedule != null )
            {
                if ( group.Schedule.ScheduleType == ScheduleType.Custom || group.Schedule.ScheduleType == ScheduleType.Named )
                {
                    var previousScheduleDates = group.Schedule.GetScheduledStartTimes( startDate, enddate )
                        .OrderByDescending( o => o )
                        .Take( 50 )
                        .ToList();

                    occurrences.AddRange( previousScheduleDates
                        .Select( p => new GroupScheduleOccurence
                        {
                            OccurrenceDate = p,
                            GroupId = group.Id,
                            ScheduleId = group.ScheduleId,
                            LocationId = groupLocationId,
                            StartDateTime = group.Schedule.GetNextStartDateTime( p ),
                            DidNotMeet = false // Default value
                        } )
                        .ToList() );

                    foreach ( var occurrence in existingOccurrences )
                    {
                        var selectedOccurrence = occurrences
                            .Where( o => o.OccurrenceDate.Date == occurrence.OccurrenceDate.Date )
                            .Where( o => o.ScheduleId == occurrence.ScheduleId )
                            .FirstOrDefault();

                        if ( selectedOccurrence != null )
                        {
                            selectedOccurrence.OccurrenceId = occurrence.Id;
                            if ( !selectedOccurrence.LocationId.HasValue )
                            {
                                selectedOccurrence.LocationId = occurrence.LocationId;
                            }
                            selectedOccurrence.DidNotMeet = occurrence.DidNotOccur; // Update DidNotMeet property
                        }
                    }
                }
                else if ( group.Schedule.ScheduleType == ScheduleType.Weekly )
                {
                    var lastSchedule = RockDateTime.Today;
                    while ( lastSchedule.DayOfWeek != group.Schedule.WeeklyDayOfWeek )
                    {
                        lastSchedule = lastSchedule.AddDays( -1 );
                    }

                    while ( lastSchedule > startDate )
                    {
                        occurrences.Add( new GroupScheduleOccurence
                        {
                            OccurrenceDate = lastSchedule,
                            GroupId = group.Id,
                            ScheduleId = group.ScheduleId,
                            LocationId = groupLocationId,
                            StartDateTime = lastSchedule.Add( group.Schedule.WeeklyTimeOfDay ?? new TimeSpan( 0, 0, 0 ) ),
                            DidNotMeet = false // Default value
                        } );

                        lastSchedule = lastSchedule.AddDays( -7 );
                    }

                    foreach ( var occurrence in existingOccurrences )
                    {
                        var selectedOccurrence = occurrences
                            .Where( o => o.OccurrenceDate == occurrence.OccurrenceDate )
                            .Where( o => o.LocationId == occurrence.LocationId )
                            .Where( o => o.ScheduleId == occurrence.ScheduleId )
                            .FirstOrDefault();
                        if ( selectedOccurrence != null )
                        {
                            selectedOccurrence.OccurrenceId = occurrence.Id;
                            selectedOccurrence.DidNotMeet = occurrence.DidNotOccur; // Update DidNotMeet property
                        }
                    }
                }
            }

            var tmpOccurrence = existingOccurrences
                .Where( o => !occurrences.Select( o1 => o1.OccurrenceId ).Contains( o.Id ) )
                .ToList();

            foreach ( var occ in tmpOccurrence )
            {
                var summary = new GroupScheduleOccurence
                {
                    OccurrenceId = occ.Id,
                    GroupId = occ.GroupId,
                    LocationId = occ.LocationId,
                    ScheduleId = occ.ScheduleId,
                    OccurrenceDate = occ.OccurrenceDate,
                    DidNotMeet = occ.DidNotOccur // Update DidNotMeet property
                };

                if ( occ.Schedule == null )
                {
                    summary.StartDateTime = occ.OccurrenceDate;
                }
                else
                {
                    if ( !occ.Schedule.IsActive )
                    {
                        occ.Schedule.IsActive = true;
                    }
                    var tmpStartDate = occ.Schedule.GetNextStartDateTime( occ.OccurrenceDate );

                    if ( tmpStartDate.HasValue )
                    {
                        summary.StartDateTime = tmpStartDate.Value;
                    }
                    else if ( occ.Schedule.WeeklyTimeOfDay.HasValue )
                    {
                        summary.StartDateTime = occ.OccurrenceDate.Add( occ.Schedule.WeeklyTimeOfDay.Value );
                    }
                    else
                    {
                        summary.StartDateTime = occ.OccurrenceDate;
                    }
                }
                occurrences.Add( summary );
            }

            return occurrences;
        }
    }

    internal class GroupScheduleOccurence
    {
        public int? OccurrenceId { get; set; }
        public int? GroupId { get; set; }
        public int? LocationId { get; set; }
        public int? ScheduleId { get; set; }
        public DateTime OccurrenceDate { get; set; }
        public DateTime? StartDateTime { get; set; }
        public Boolean? DidNotMeet { get; set; }

        public override string ToString()
        {
            return $"OccurrenceId: {OccurrenceId}, GroupId: {GroupId}, LocationId: {LocationId}, ScheduleId: {ScheduleId}, OccurrenceDate: {OccurrenceDate}, StartDateTime: {StartDateTime}, DidNotMeet: {DidNotMeet}";
        }
    }

    /// <summary>
    /// ROCK-9556: when a GroupApp attendance record counts as "in group".
    /// Rock Next Gen check-in with Enable Presence saves a kiosk check-in with DidAttend = true and no
    /// PresentDateTime, and gives it an AttendanceCheckInSessionId. Records the SECC kiosk or a leader
    /// creates have no check-in session. So a record is in group when it has no check-in session, or
    /// when someone marked it present. Check-in areas without Enable Presence set PresentDateTime at
    /// check-in, so their records are always in group.
    /// </summary>
    internal static class GroupAppAttendanceRules
    {
        /// <summary>In group: no check-in session, or marked present.</summary>
        public const string StatusPresent = "Present";

        /// <summary>Checked in at a Next Gen kiosk and not marked present yet.</summary>
        public const string StatusCheckedIn = "CheckedIn";

        /// <summary>
        /// The status of an attended record. Callers only pass records with DidAttend = true.
        /// </summary>
        internal static string StatusOf( int? attendanceCheckInSessionId, DateTime? presentDateTime )
        {
            return attendanceCheckInSessionId == null || presentDateTime != null ? StatusPresent : StatusCheckedIn;
        }

        /// <summary>
        /// The status of an attended record, applying the rule only when the group's check-in
        /// configuration has Enable Presence. Everywhere else attended alone means in group, as before.
        /// </summary>
        internal static string StatusOf( int? attendanceCheckInSessionId, DateTime? presentDateTime, bool isPresenceEnabled )
        {
            return isPresenceEnabled ? StatusOf( attendanceCheckInSessionId, presentDateTime ) : StatusPresent;
        }

        /// <summary>
        /// Whether the attendance GET returns a record with this status. By default only records in
        /// group, because the deployed app shows every returned record as checked.
        /// </summary>
        internal static bool IsListed( string status, bool includeCheckedIn )
        {
            return includeCheckedIn || status == StatusPresent;
        }

        /// <summary>
        /// The app's "We Did Not Meet" answer for a date. Uses the occurrence PostDidNotMeet writes (the
        /// group's location and schedule), so kiosk occurrences on another room or service time never
        /// override it. Without that occurrence, any flagged occurrence for the date counts.
        /// </summary>
        internal static bool DidNotMeetForDate( IEnumerable<AttendanceOccurrence> occurrences, int? groupLocationId, int? groupScheduleId )
        {
            var list = occurrences.ToList();
            var own = list.FirstOrDefault( o => o.LocationId == groupLocationId && o.ScheduleId == groupScheduleId );
            return own != null
                ? own.DidNotOccur == true
                : list.Any( o => o.DidNotOccur == true );
        }

        /// <summary>
        /// Which of a person's records the GET returns when they have several: in group first.
        /// </summary>
        internal static int ListOrder( string status )
        {
            return status == StatusPresent ? 0 : 1;
        }

        /// <summary>The note PostGroupAttendance leaves on a record a leader confirmed.</summary>
        public const string ConfirmNote = "Checked in via Group App";

        /// <summary>
        /// The person is confirmed in group: attended, and for a Rock kiosk check-in whose check-in
        /// configuration has Enable Presence also present if not already. The present time is now,
        /// or the check-in's own start time when the leader confirms a past day or a check-in that is
        /// already checked out, so it never lands after the checkout. Every other record gets no
        /// present mark, so it is saved exactly as before this rule existed. Sets only the dates and leaves CheckInStatus alone, so Rock's
        /// save hook works the status out from them; setting CheckInStatus directly would clear
        /// EndDateTime and undo a checkout.
        /// </summary>
        internal static void Confirm( Attendance attendance, int? confirmedByPersonAliasId, DateTime now, bool isPresenceEnabled )
        {
            attendance.DidAttend = true;
            if ( isPresenceEnabled && attendance.AttendanceCheckInSessionId != null && attendance.PresentDateTime == null )
            {
                var isPastDay = attendance.StartDateTime.Date < now.Date;
                var isCheckedOut = attendance.EndDateTime.HasValue && attendance.EndDateTime.Value < now;
                attendance.PresentDateTime = isPastDay || isCheckedOut ? attendance.StartDateTime : now;
                attendance.PresentByPersonAliasId = confirmedByPersonAliasId;
            }
        }

        /// <summary>
        /// The person is marked not in group (self-report "not present", or the group did not meet).
        /// A Rock kiosk check-in whose check-in configuration has Enable Presence keeps its check-in
        /// and only loses the present mark. Every other record is set to not attended, as before.
        /// </summary>
        internal static void MarkNotInGroup( Attendance attendance, bool isPresenceEnabled )
        {
            if ( attendance.AttendanceCheckInSessionId != null && isPresenceEnabled )
            {
                ClearPresent( attendance );
                return;
            }

            attendance.DidAttend = false;
        }

        /// <summary>
        /// Whether a GroupApp save leaves the record's note and start time alone. A Rock kiosk check-in
        /// whose check-in configuration has Enable Presence stays attended through did-not-meet and
        /// self-report, so it keeps the kiosk's details. Every other record is rewritten, as before.
        /// </summary>
        internal static bool KeepsKioskDetails( Attendance attendance, bool isPresenceEnabled )
        {
            return attendance.AttendanceCheckInSessionId != null && isPresenceEnabled;
        }

        /// <summary>Removes the present mark and who set it.</summary>
        internal static void ClearPresent( Attendance attendance )
        {
            attendance.PresentDateTime = null;
            attendance.PresentByPersonAliasId = null;
        }

        /// <summary>
        /// The leader takes back a confirm. Returns true when the caller should delete the record, as
        /// before: every record without a check-in session, and a kiosk check-in whose check-in
        /// configuration does not have Enable Presence (there the kiosk set the present time, and
        /// clearing it would leave a state that area never has). A kiosk check-in with Enable Presence
        /// is kept, still attended, and loses its present mark and the confirm note.
        /// </summary>
        internal static bool Uncheck( Attendance attendance, bool isPresenceEnabled )
        {
            if ( attendance.AttendanceCheckInSessionId == null || !isPresenceEnabled )
            {
                return true;
            }

            ClearPresent( attendance );
            if ( attendance.Note == ConfirmNote )
            {
                attendance.Note = null;
            }

            return false;
        }
    }
}
