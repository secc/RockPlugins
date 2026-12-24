<%@ Page Language="C#" %>
<!-- #include file="common.inc" -->
<script runat="server">
    // Helps the registration check. ?do=setup&registration=<id> adds a registration attribute to that registration's template
    // and prints the instance id. clear deletes it. Unlike the case probes this one keeps what it adds until clear.

    protected void Page_Load( object sender, EventArgs e )
    {
        RequireLocalTestSite();
        const string Key = "UpgradeCheck";
        using ( var db = new RockContext() )
        {
            var attributes = new AttributeService( db );
            foreach ( var old in attributes.Queryable().Where( a => a.Key == Key ).ToList() )
            {
                attributes.Delete( old );
                db.SaveChanges();
                AttributeCache.Remove( old.Id );
            }

            if ( Request.QueryString["do"] == "setup" )
            {
                var instance = new RegistrationService( db ).Get( Request.QueryString["registration"].AsInteger() ).RegistrationInstance;
                AddAttribute( typeof( Registration ), Key, Rock.SystemGuid.FieldType.TEXT, "RegistrationTemplateId", instance.RegistrationTemplateId.ToString() );
                Response.Write( instance.Id );
            }
        }
    }
</script>
