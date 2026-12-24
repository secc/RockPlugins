<%@ Page Language="C#" %>
<!-- #include file="common.inc" -->
<script runat="server">
    // Helps the kiosk check. Prints today's check-ins of a family and the labels they get, and prints nothing on a printer.
    // ?family=<family name>&kiosk=<device name>. Add &do=clear to delete the family's check-ins of today instead.

    protected void Page_Load( object sender, EventArgs e )
    {
        RequireLocalTestSite();
        var familyName = Request.QueryString["family"];
        var kioskName = Request.QueryString["kiosk"];
        using ( var db = new RockContext() )
        {
            var familyTypeId = GroupTypeCache.Get( Rock.SystemGuid.GroupType.GROUPTYPE_FAMILY.AsGuid() ).Id;
            var people = new GroupMemberService( db ).Queryable().Where( m => m.Group.GroupTypeId == familyTypeId && m.Group.Name == familyName ).Select( m => m.Person ).Distinct().OrderBy( p => p.Id ).ToList();
            var ids = people.Select( p => p.Id ).ToList();
            var today = RockDateTime.Today;
            var service = new AttendanceService( db );
            var attendance = service.Queryable().Where( a => a.Occurrence.OccurrenceDate == today && ids.Contains( a.PersonAlias.PersonId ) ).ToList();
            if ( Request.QueryString["do"] == "clear" )
            {
                service.DeleteRange( attendance );
                db.SaveChanges();
                ForgetRolledBackRows();
                org.secc.FamilyCheckin.Cache.AttendanceCache.Clear();
                Response.Write( "deleted " + attendance.Count );
                return;
            }

            foreach ( var a in attendance.OrderBy( a => a.PersonAlias.PersonId ).ThenBy( a => a.Occurrence.Group.Name ) )
            {
                Out( "attendance", string.Join( " | ", a.PersonAlias.Person.FullName, a.Occurrence.Group.Name, a.Occurrence.Location.Name, a.Occurrence.Schedule.Name, "attended " + a.DidAttend, "present " + a.PresentDateTime.HasValue, "code of " + ( a.AttendanceCode == null ? 0 : a.AttendanceCode.Code.Length ) ) );
            }

            var codes = attendance.Where( a => a.AttendanceCode != null ).Select( a => a.AttendanceCode.Code ).Distinct().ToList();
            var checkedIn = people.Where( p => attendance.Any( a => a.PersonAlias.PersonId == p.Id ) ).ToList();
            var kiosk = new DeviceService( db ).Queryable().First( d => d.Name == kioskName );
            var labelTypeId = new BinaryFileTypeService( db ).Get( Rock.SystemGuid.BinaryFiletype.CHECKIN_LABEL.AsGuid() ).Id;
            var lines = new List<string>();
            foreach ( var file in new BinaryFileService( db ).Queryable().Where( f => f.BinaryFileTypeId == labelTypeId ).OrderBy( f => f.FileName ).ThenBy( f => f.Id ).ToList() )
            {
                List<Rock.CheckIn.CheckInLabel> labels;
                try
                {
                    labels = org.secc.FamilyCheckin.Utilities.CheckinLabelGen.GenerateLabels( checkedIn, kiosk, file.Guid );
                }
                catch ( Exception ex )
                {
                    lines.Add( file.FileName + " threw " + ex.GetType().Name );
                    continue;
                }

                foreach ( var label in labels )
                {
                    var fields = label.MergeFields.OrderBy( f => f.Key ).Select( f => f.Key + "=" + ( codes.Contains( f.Value ) ? "(code)" : f.Value ) );
                    lines.Add( label.PrintFrom + " to " + label.PrintTo + ": " + string.Join( "; ", fields ) );
                }
            }

            // Most label files lead to the same set of labels.
            lines.Distinct().ToList().ForEach( l => Out( "label", l ) );
        }
    }
</script>
