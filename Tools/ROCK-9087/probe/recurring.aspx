<%@ Page Language="C#" %>
<!-- #include file="common.inc" -->
<script runat="server">
    // Helps the recurring communication check. ?do=setup adds two phone numbers, show prints what the block saved, clear deletes it all.
    // Unlike the other probes this one keeps what it adds until clear.

    protected void Page_Load( object sender, EventArgs e )
    {
        RequireLocalTestSite();
        const string Name = "Upgrade check";
        using ( var db = new RockContext() )
        {
            var communications = new org.secc.RecurringCommunications.Model.RecurringCommunicationService( db );
            var phones = new SystemPhoneNumberService( db );
            if ( Request.QueryString["do"] == "show" )
            {
                foreach ( var c in communications.Queryable().Where( c => c.Name == Name ).ToList() )
                {
                    Response.Write( "id " + c.Id + "\n" );
                    Out( "saved", string.Join( " | ", c.CommunicationType, c.SMSBody, c.SmsFromSystemPhoneNumber == null ? "(no number)" : c.SmsFromSystemPhoneNumber.Name + " " + c.SmsFromSystemPhoneNumber.Number, c.DataView == null ? "(no data view)" : "has a data view" ) );
                }

                return;
            }

            communications.DeleteRange( communications.Queryable().Where( c => c.Name == Name ).ToList() );
            db.SaveChanges();
            phones.DeleteRange( phones.Queryable().Where( p => p.Name.StartsWith( Name ) ).ToList() );
            db.SaveChanges();
            if ( Request.QueryString["do"] == "setup" )
            {
                phones.Add( new SystemPhoneNumber { Name = Name + " A", Number = "+15025550151", IsActive = true, IsSmsEnabled = true } );
                phones.Add( new SystemPhoneNumber { Name = Name + " B", Number = "+15025550152", IsActive = true, IsSmsEnabled = true } );
                db.SaveChanges();
                var personTypeId = EntityTypeCache.Get( typeof( Person ) ).Id;
                Response.Write( "data view " + new DataViewService( db ).Queryable().Where( v => v.EntityTypeId == personTypeId ).OrderBy( v => v.Id ).Select( v => v.Id ).First() );
            }

            SystemPhoneNumberCache.Clear();
        }
    }
</script>
