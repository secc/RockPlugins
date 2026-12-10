using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data.Entity;
using System.Linq;
using System.Web.UI.WebControls;
using org.secc.FamilyCheckin.Cache;
using org.secc.GroupManager;
using org.secc.GroupManager.Model;
using org.secc.Microframe;
using Rock;
using Rock.Attribute;
using Rock.Data;
using Rock.Model;
using Rock.Web.Cache;
using Rock.Web.UI.Controls;

namespace RockWeb.Plugins.org_secc.GroupManager
{

    [DisplayName( "Group Member Tracker" )]
    [Category( "SECC > Groups" )]
    [Description( "Allows a group leader confirm that a member attended after checking in." )]

    [IntegerField("Refresh Interval", "How often to refresh the results in milliseconds. Default is 15000 (15 sec)", false, 15000)]

    public partial class GroupMemberTracker : GroupManagerBlock
    {

        GroupOccurrence currentOccurrence = null;

        protected override void OnInit( EventArgs e )
        {
            base.OnInit( e );
            rGroupMember.ItemCommand += rGroupMember_ItemCommand;
        }



        protected override void OnLoad( EventArgs e )
        {
            base.OnLoad( e );
            pnlMain.Visible = false;


            if ( CurrentGroup == null || CurrentPerson == null )
            {
                NavigateToHomePage();
                return;
            }

            var refreshInterval = GetAttributeValue( "RefreshInterval" ).AsInteger();
            tmrRefresh.Enabled = refreshInterval > 0;
            if ( refreshInterval > 0 )
            {
                tmrRefresh.Interval = refreshInterval;
            }

            bool canTakeAttendance = CurrentGroup.IsAuthorized( Rock.Security.Authorization.MANAGE_MEMBERS, CurrentPerson ) ||
                CurrentGroup.IsAuthorized( Rock.Security.Authorization.EDIT, CurrentPerson );

            if ( !canTakeAttendance )
            {
                DisplayNotAuthorizedMessage();
                return;
            }


            if ( !IsPostBack )
            {
                ddlFilter.SelectedValue = "1";
                LoadCheckinData();
            }
        }

        private void CheckinGroupMember( int? attendanceId )
        {
             using ( var rockContext = new RockContext() )
            {
                var attendanceService = new AttendanceService( rockContext );
                var attendance = attendanceService.Get( attendanceId.Value );

                if ( attendance != null )
                {
                    // ROCK-9556: Has Arrived is the leader's confirm, so a Next Gen kiosk check-in is marked present.
                    AttendancePresenceRules.Confirm( attendance, CurrentPersonAliasId, AttendancePresenceRules.IsPresenceEnabled( CurrentGroup ) );
                    rockContext.SaveChanges();
                    AttendanceCache.AddOrUpdate( attendance );
                }
            }
            LoadCheckinData();
        }

        private void DisplayNotAuthorizedMessage()
        {
            nbMain.Text = "<strong><<i class='far fa-exclamation-triangle'></i> Not Authorized</strong> You are not authorized to view this group.";
            nbMain.NotificationBoxType = NotificationBoxType.Warning;
            nbMain.Visible = true;

        }

        private void DisplayNoOccurrenceMessage()
        {
            nbMain.Text = "<strong><i class='far fa-exclamation-triangle'></i> No Check-ins</strong> No Check-ins found.";
            nbMain.NotificationBoxType = NotificationBoxType.Info;
            nbMain.Visible = true;
        }

        private void LoadCheckinData(int? refreshInterval = null)
        {
            nbMain.Visible = false;
            LoadCurrentOccurrence();

            if ( currentOccurrence == default( GroupOccurrence ) )
            {
                DisplayNoOccurrenceMessage();
                pnlMain.Visible = false;
            }
            else
            {
                pnlMain.Visible = true;

                if ( !string.IsNullOrWhiteSpace( currentOccurrence.Notes ) )
                {
                    tbGroupNote.Text = currentOccurrence.Notes.Trim();
                }
                else
                {
                    tbGroupNote.Text = string.Empty;
                }
                LoadGroupMembers();

            }

            if(refreshInterval == null)
            {
                refreshInterval = GetAttributeValue( "RefreshInterval" ).AsInteger();
                tmrRefresh.Enabled = true;
            }
            else if(refreshInterval == 0)
            {
                tmrRefresh.Enabled = false;
            }
            else
            {
                tmrRefresh.Enabled = true;
            }

            tmrRefresh.Interval = refreshInterval.Value;
        }

        private void LoadCurrentOccurrence()
        {
            var today = RockDateTime.Now.Date;
            // ROCK-9556: the in-group rule only applies in a check-in configuration with Enable Presence.
            var isPresenceEnabled = AttendancePresenceRules.IsPresenceEnabled( CurrentGroup );
            using ( var rockContext = new RockContext() )
            {
                currentOccurrence = new AttendanceOccurrenceService( rockContext )
                    .Queryable().AsNoTracking()
                    .Where( o => o.OccurrenceDate == today )
                    .Where( o => o.GroupId == CurrentGroup.Id )
                    .Select( o => new GroupOccurrence
                    {
                        Id = o.Id,
                        GroupId = o.GroupId,
                        ScheduleId = o.ScheduleId,
                        LocationId = o.LocationId,
                        OccurrenceDate = o.OccurrenceDate,
                        Notes = o.Notes,
                        OccurrenceAttendees = o.Attendees.Select( a => new OccurrenceAttendeeItem
                        {
                            Id = a.Id,
                            PersonAliasId = a.PersonAliasId,
                            PersonId = a.PersonAlias != null ? a.PersonAlias.PersonId : ( int? ) null,
                            DidAttend = !a.DidAttend.HasValue ? false : a.DidAttend.Value,
                            AttendanceCheckInSessionId = a.AttendanceCheckInSessionId,
                            PresentDateTime = a.PresentDateTime,
                            DeviceId = a.DeviceId,
                            IsPresenceEnabled = isPresenceEnabled,
                            StartDateTime = a.StartDateTime,
                            EndDateTime = a.EndDateTime
                        } )
                    } ).FirstOrDefault();


            }
        }


        private void LoadGroupMembers()
        {
            var rockContext = new RockContext();
            var mobilePhoneDV = DefinedValueCache.Get( Rock.SystemGuid.DefinedValue.PERSON_PHONE_TYPE_MOBILE.AsGuid() );

            var mobilePhoneQry = new PhoneNumberService( rockContext ).Queryable().AsNoTracking()
                .Where( m => m.NumberTypeValueId == mobilePhoneDV.Id && !m.IsUnlisted );

            var includeLeaders = GetAttributeValue( "DisplayGroupLeaders" ).AsBoolean();


            // ROCK-9556: a leader's "not here" mark (attended = no, no kiosk) is not a check-in, so it is not listed.
            var trackedAttendees = currentOccurrence.OccurrenceAttendees.Where( a => a.IsCheckIn );

            var groupMembersQry = CurrentGroupMembers
                .GroupJoin( trackedAttendees, gm => gm.PersonId, a => a.PersonId,
                    ( gm, o ) => new
                    {
                        Id = gm.Id,
                        PersonId = gm.PersonId,
                        Person = gm.Person,
                        GroupRole = gm.GroupRole,
                        AttendanceId = o.FirstOrDefault() == null ? ( int? ) null : o.OrderByDescending( o1 => o1.Id ).FirstOrDefault().Id,
                        AttendanceState = o.FirstOrDefault() == null ? AttendanceState.CheckedOut : o.OrderByDescending( o1 => o1.Id ).FirstOrDefault().AttendanceState
                    } )
                .GroupJoin( mobilePhoneQry, gm => gm.PersonId, mp => mp.PersonId,
                    ( gm, mp ) => new { GroupMember = gm, MobilePhone = mp.Select( p => p.NumberFormatted ).FirstOrDefault() } );

            if ( !includeLeaders )
            {
                groupMembersQry = groupMembersQry.Where( gm => !gm.GroupMember.GroupRole.IsLeader );
            }

            switch ( ddlFilter.SelectedValueAsInt() )
            {
                case 1:
                    groupMembersQry = groupMembersQry.Where( m => m.GroupMember.AttendanceState == AttendanceState.EnRoute );
                    break;
                case 2:
                    groupMembersQry = groupMembersQry.Where( m => m.GroupMember.AttendanceState == AttendanceState.InRoom );
                    break;
                default:
                    groupMembersQry = groupMembersQry.Where( m => m.GroupMember.AttendanceId.HasValue );
                    break;
            }

            var groupMembers = groupMembersQry
                .Select( gm => new GroupMemberInfo
                {
                    PersonId = gm.GroupMember.PersonId,
                    GroupMemberId = gm.GroupMember.Id,
                    FirstName = gm.GroupMember.Person.FirstName,
                    LastName = gm.GroupMember.Person.LastName,
                    MobilePhone = gm.MobilePhone,
                    PhotoUrl = gm.GroupMember.Person.PhotoUrl,
                    State = gm.GroupMember.AttendanceState,
                    AttendanceId = gm.GroupMember.AttendanceId
                } )
                .OrderBy( gm => gm.NameReversed )
                .ToList();

            rGroupMember.DataSource = groupMembers;
            rGroupMember.DataBind();
        

            if ( groupMembers.Count() == 0 )
            {
                var noResultsTemplate = "<h3 style='text-align:center;'><i class='far fa-exclamation-triangle'></i> No group members {0}.</h3>";
                var noResultsPart2 = String.Empty;

                switch ( ddlFilter.SelectedValue.AsInteger() )
                {
                    case 1:
                        noResultsPart2 = "are checked in and waiting to arrive";
                        break;
                    case 2:
                        noResultsPart2 = "have arrived";
                        break;
                    default:
                        noResultsPart2 = "have checked-in";
                        break;
                }

                nbNoResults.Visible = true;
                nbNoResults.Text = String.Format( noResultsTemplate, noResultsPart2 );
            }
            else
            {
                nbNoResults.Visible = false;
            }
        }

        protected void rGroupMember_ItemDataBound( object sender, System.Web.UI.WebControls.RepeaterItemEventArgs e )
        {
            var dataItem = e.Item.DataItem as GroupMemberInfo;

            var hlCheckinStatus = e.Item.FindControl( "hlCheckinStatus" ) as HighlightLabel;
            var lPhoneNumber = e.Item.FindControl( "lPhoneNumber" ) as RockLiteral;
            var lIcons = e.Item.FindControl( "lIcons" ) as RockLiteral;
            var btnCheckin = e.Item.FindControl( "btnCheckin" ) as BootstrapButton;

            lPhoneNumber.Label = dataItem.MobilePhone.IsNotNullOrWhiteSpace() ? "Mobile Phone" : String.Empty;
            lPhoneNumber.Text = dataItem.MobilePhone;
            lIcons.Visible = false;

            btnCheckin.Visible = dataItem.State == AttendanceState.EnRoute;
            btnCheckin.CommandArgument = dataItem.AttendanceId.HasValue ? dataItem.AttendanceId.ToString() : null;
            btnCheckin.CommandName = "CheckIn";

            switch ( dataItem.State )
            {
                case AttendanceState.InRoom:
                    hlCheckinStatus.Text = "Arrived";
                    hlCheckinStatus.CssClass = "label-success pull-right";
                    break;
                case AttendanceState.EnRoute:
                    hlCheckinStatus.Text = "Checked in";
                    hlCheckinStatus.CssClass = "label-warning pull-right";
                    break;
                default:
                    hlCheckinStatus.Text = "Checked Out";
                    hlCheckinStatus.CssClass = "label-default pull-right";
                    break;
            }

        }

        private void rGroupMember_ItemCommand( object source, RepeaterCommandEventArgs e )
        {
            tmrRefresh.Enabled = false;
            if ( e.CommandName == "CheckIn" )
            {
                CheckinGroupMember( e.CommandArgument.ToString().AsIntegerOrNull() );
            }
        }

        protected void ddlFilter_SelectionChanged( object sender, EventArgs e )
        {
            tmrRefresh.Enabled = false;
            LoadCheckinData();
        }

        protected void lbShowNotes_Click( object sender, EventArgs e )
        {
            LoadCheckinData(300000);  // make refresh interval very long to allow user to enter note and to reload if they forget to close the screen.

            hfOccurrenceId.Value = currentOccurrence.Id.ToString();
            mdlNoteDialog.Show();
        }

        protected void lbRefresh_Click( object sender, EventArgs e )
        {
            tmrRefresh.Enabled = false;
            LoadCheckinData();
        }

        protected void mdlNoteDialog_SaveClick( object sender, EventArgs e )
        {
            var occurrenceId = hfOccurrenceId.ValueAsInt();

            var rockContext = new RockContext();
            var attendanceOccurrenceService = new AttendanceOccurrenceService( rockContext );
            var occurrence = attendanceOccurrenceService.Get( occurrenceId );

            if ( !string.IsNullOrWhiteSpace( tbGroupNote.Text ) )
            {
                occurrence.Notes = tbGroupNote.Text.Trim();
            }
            else
            {
                occurrence.Notes = null;
            }

            rockContext.SaveChanges();
            mdlNoteDialog.Hide();
            LoadCheckinData();
        }

        protected void tmrRefresh_Tick( object sender, EventArgs e )
        {
            Console.WriteLine( Rock.RockDateTime.Now.ToString("T"));
            LoadCheckinData();
        }


        class GroupMemberInfo
        {
            public int PersonId { get; set; }
            public int? GroupMemberId { get; set; }
            public string FirstName { get; set; }
            public string LastName { get; set; }
            public AttendanceState? State { get; set; } = AttendanceState.CheckedOut;
            public string AttendanceStateValue
            {
                get
                {
                    switch ( State )
                    {
                        case AttendanceState.InRoom:
                            return "Arrived";
                        case AttendanceState.EnRoute:
                            return "Checked in";
                        default:
                            return "Checked Out";
                    }
                }
            }
            public string MobilePhone { get; set; }
            public string PhotoUrl { get; set; }
            public int? AttendanceId { get; set; }

            public string Name
            {
                get
                {
                    return $"{FirstName} {LastName}";
                }
            }

            public string NameReversed
            {
                get
                {
                    return $"{LastName}, {FirstName}";
                }
            }
        }

        class GroupOccurrence
        {
            public int Id { get; set; }
            public int? GroupId { get; set; }
            public int? ScheduleId { get; set; }
            public int? LocationId { get; set; }
            public string Notes { get; set; }
            public DateTime OccurrenceDate { get; set; }
            public IEnumerable<OccurrenceAttendeeItem> OccurrenceAttendees { get; set; }

        }

        class OccurrenceAttendeeItem
        {
            public int Id { get; set; }
            public int? PersonAliasId { get; set; }
            public int? PersonId { get; set; }
            public bool DidAttend { get; set; }
            public int? AttendanceCheckInSessionId { get; set; }
            public DateTime? PresentDateTime { get; set; }
            public int? DeviceId { get; set; }
            public bool IsPresenceEnabled { get; set; }

            /// <summary>
            /// A real check-in: attended, or recorded by a kiosk (a legacy SECC kiosk saves attended = no until a
            /// leader confirms). A row a leader saved as not attended in Group Manager has neither.
            /// </summary>
            public bool IsCheckIn => DidAttend || DeviceId.HasValue;

            public int? QualifierValueId { get; set; }
            public DateTime StartDateTime { get; set; }
            public DateTime? EndDateTime { get; set; }
            public AttendanceState AttendanceState
            {
                get
                {
                    if ( EndDateTime.HasValue )
                    {
                        return AttendanceState.CheckedOut;
                    }
                    // ROCK-9556: in a presence area a Next Gen kiosk check-in is not in the room until a leader confirms it.
                    if ( AttendancePresenceRules.IsInGroup( DidAttend, AttendanceCheckInSessionId, PresentDateTime, IsPresenceEnabled ) )
                    {
                        return AttendanceState.InRoom;
                    }
                    return AttendanceState.EnRoute;


                }
            }
        }
    }
}
