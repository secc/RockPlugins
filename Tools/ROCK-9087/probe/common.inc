<%@ Assembly Name="System.Transactions, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089" %>
<%@ Import Namespace="System.Collections.Generic" %>
<%@ Import Namespace="System.Data.Entity" %>
<%@ Import Namespace="System.Linq" %>
<%@ Import Namespace="System.Reflection" %>
<%@ Import Namespace="System.Transactions" %>
<%@ Import Namespace="Rock" %>
<%@ Import Namespace="Rock.Attribute" %>
<%@ Import Namespace="Rock.Data" %>
<%@ Import Namespace="Rock.Model" %>
<%@ Import Namespace="Rock.Web.Cache" %>
<script runat="server">
    // Copyright Southeast Christian Church. See the license header in ../README.md.
    // Shared by actions.aspx and jobs.aspx. Local test sites only.

    /// <summary>Writes one result line. Values must be the same on every run: no ids, random guids or current times.</summary>
    private void Out( string name, object value )
    {
        Response.Write( "  " + name + " = " + Convert.ToString( value ).Replace( "\r", "" ).Replace( "\n", "\\n" ) + "\n" );
    }

    /// <summary>
    /// Refuses to run anywhere but on this computer against LocalDB. Every page calls this first.
    /// </summary>
    private void RequireLocalTestSite()
    {
        var connection = System.Configuration.ConfigurationManager.ConnectionStrings["RockContext"].ConnectionString;
        var server = new System.Data.SqlClient.SqlConnectionStringBuilder( connection ).DataSource;
        if ( !Request.IsLocal || !server.StartsWith( @"(localdb)\", StringComparison.OrdinalIgnoreCase ) )
        {
            Response.StatusCode = 404;
            Response.End();
        }

        Response.ContentType = "text/plain";
        Server.ScriptTimeout = 300;

        // The first use of these adds their settings to the database. That must not happen inside a case, where it would be undone.
        var loaded = Rock.Communication.TransportContainer.Instance.Components.Count + Rock.Communication.MediumContainer.Instance.Components.Count;
    }

    /// <summary>
    /// Some Rock code opens a second connection, which ends the transaction without an error. From then on nothing is undone.
    /// </summary>
    private static void StopIfTransactionEnded()
    {
        using ( var db = new RockContext() )
        {
            if ( db.Database.SqlQuery<int>( "SELECT @@TRANCOUNT" ).First() == 0 )
            {
                throw new Exception( "The transaction ended early. Do not trust this result, and look for rows this case left behind." );
            }
        }
    }

    /// <summary>Set when cases use the same attribute or type as another case. Slow: the next case fills the cache again.</summary>
    private bool _forgetAfterEachCase = false;

    /// <summary>Drops cached copies of rows that were rolled back.</summary>
    private void ForgetRolledBackRows()
    {
        RockCache.ClearAllCachedItems( false );
    }

    /// <summary>
    /// Runs one case in a transaction that is never completed, so nothing it writes is kept.
    /// </summary>
    private void Case( string name, Action body )
    {
        if ( Request.QueryString["case"] != null && !name.Contains( Request.QueryString["case"] ) )
        {
            return;
        }

        Response.Write( "## " + name + "\n" );
        var options = new TransactionOptions { IsolationLevel = System.Transactions.IsolationLevel.ReadCommitted, Timeout = TimeSpan.FromMinutes( 4 ) };
        using ( new TransactionScope( TransactionScopeOption.RequiresNew, options ) )
        {
            try
            {
                body();
                StopIfTransactionEnded();
            }
            catch ( Exception ex )
            {
                var root = ex.GetBaseException();
                Out( "threw", root.GetType().Name + ": " + root.Message );
                if ( Request.QueryString["trace"] != null )
                {
                    Response.Write( ex + "\n" );
                }
            }
        }

        if ( _forgetAfterEachCase )
        {
            ForgetRolledBackRows();
        }
    }

    private static T Save<T>( T entity ) where T : Entity<T>, new()
    {
        using ( var db = new RockContext() )
        {
            db.Set<T>().Add( entity );
            db.SaveChanges();
        }

        return entity;
    }

    private static int ValueId( string definedValueGuid )
    {
        return DefinedValueCache.Get( definedValueGuid.AsGuid() ).Id;
    }

    /// <summary>Adds an adult in a new family.</summary>
    private static Person AddPerson( string firstName, string lastName, string email = null, string mobile = null, bool sms = true )
    {
        using ( var db = new RockContext() )
        {
            var person = new Person
            {
                FirstName = firstName,
                LastName = lastName,
                Email = email,
                IsEmailActive = true,
                Gender = Gender.Female,
                RecordTypeValueId = ValueId( Rock.SystemGuid.DefinedValue.PERSON_RECORD_TYPE_PERSON ),
                RecordStatusValueId = ValueId( Rock.SystemGuid.DefinedValue.PERSON_RECORD_STATUS_ACTIVE )
            };
            if ( mobile != null )
            {
                person.PhoneNumbers.Add( new PhoneNumber
                {
                    Number = mobile,
                    IsMessagingEnabled = sms,
                    NumberTypeValueId = ValueId( Rock.SystemGuid.DefinedValue.PERSON_PHONE_TYPE_MOBILE )
                } );
            }

            PersonService.SaveNewPerson( person, db );
            db.SaveChanges();
        }

        using ( var db = new RockContext() )
        {
            return new PersonService( db ).Queryable( "Aliases,PhoneNumbers" ).AsNoTracking().First( p => p.LastName == lastName && p.FirstName == firstName );
        }
    }

    /// <summary>Adds an attribute, unless one with the same guid is already there.</summary>
    private static AttributeCache AddAttribute( Type entityType, string key, string fieldTypeGuid = Rock.SystemGuid.FieldType.TEXT, string column = "", string value = "", string guid = null, Dictionary<string, string> qualifiers = null )
    {
        var attributeGuid = guid == null ? Guid.NewGuid() : guid.AsGuid();
        var existing = AttributeCache.Get( attributeGuid );
        if ( existing != null )
        {
            return existing;
        }

        var attribute = new Rock.Model.Attribute
        {
            Guid = attributeGuid,
            Key = key,
            Name = key,
            EntityTypeId = EntityTypeCache.Get( entityType ).Id,
            EntityTypeQualifierColumn = column,
            EntityTypeQualifierValue = value,
            FieldTypeId = FieldTypeCache.Get( fieldTypeGuid.AsGuid() ).Id
        };
        foreach ( var qualifier in qualifiers ?? new Dictionary<string, string>() )
        {
            attribute.AttributeQualifiers.Add( new AttributeQualifier { Key = qualifier.Key, Value = qualifier.Value } );
        }

        Save( attribute );

        // By id: Rock 19 remembers which id a guid had, even after the case that added it was undone.
        return AttributeCache.Get( attribute.Id );
    }

    private static void SetValue( AttributeCache attribute, int entityId, string value )
    {
        using ( var db = new RockContext() )
        {
            var service = new AttributeValueService( db );
            var row = service.GetByAttributeIdAndEntityId( attribute.Id, entityId );
            if ( row == null )
            {
                row = new AttributeValue { AttributeId = attribute.Id, EntityId = entityId };
                service.Add( row );
            }

            row.Value = value;
            db.SaveChanges();
        }
    }

    private static string GetValue( AttributeCache attribute, int entityId )
    {
        using ( var db = new RockContext() )
        {
            var row = new AttributeValueService( db ).GetByAttributeIdAndEntityId( attribute.Id, entityId );
            return row == null ? "(none)" : row.Value;
        }
    }

    private static string Money( decimal? value )
    {
        return value.HasValue ? value.Value.ToString( "0.00##" ) : "(null)";
    }

    #region Captured email and SMS

    private readonly List<string> _emails = new List<string>();

    /// <summary>
    /// Runs the code with email going to a listener in this page and SMS going to the SmsCapture transport.
    /// The settings are changed in memory only and put back afterwards.
    /// </summary>
    private void WithCapturedMessages( Action body )
    {
        var smtp = Rock.Communication.TransportContainer.Instance.Components.Values.Select( c => c.Value ).First( c => c.GetType().FullName == "Rock.Communication.Transport.SMTP" );
        var sms = Rock.Communication.TransportContainer.Instance.Components.Values.Select( c => c.Value ).First( c => c.GetType().FullName == "org.secc.SmsCapture.Transport.SmsCapture" );
        var emailMedium = Rock.Communication.MediumContainer.Instance.Components.Values.Select( c => c.Value ).First( c => c.GetType().FullName == "Rock.Communication.Medium.Email" );
        var smsMedium = Rock.Communication.MediumContainer.Instance.Components.Values.Select( c => c.Value ).First( c => c.GetType().FullName == "Rock.Communication.Medium.Sms" );

        var listener = new System.Net.Sockets.TcpListener( System.Net.IPAddress.Loopback, 0 );
        listener.Start();
        var thread = new System.Threading.Thread( () => ReceiveEmail( listener ) ) { IsBackground = true };
        thread.Start();

        var undo = new List<Action>();
        Action<IHasAttributes, string, string> set = ( component, key, value ) =>
        {
            var old = component.GetAttributeValue( key );
            undo.Add( () => component.SetAttributeValue( key, old ) );
            component.SetAttributeValue( key, value );
            if ( component.GetAttributeValue( key ) != value )
            {
                throw new Exception( "Could not redirect messages: " + component.GetType().Name + "." + key );
            }
        };

        try
        {
            set( smtp, "Active", "True" );
            set( smtp, "Server", "127.0.0.1" );
            set( smtp, "Port", ( ( System.Net.IPEndPoint ) listener.LocalEndpoint ).Port.ToString() );
            set( smtp, "UserName", "" );
            set( smtp, "Password", "" );
            set( smtp, "UseSSL", "False" );
            set( emailMedium, "Active", "True" );
            set( emailMedium, "TransportContainer", EntityTypeCache.Get( smtp.GetType() ).Guid.ToString() );
            set( smsMedium, "Active", "True" );
            set( smsMedium, "TransportContainer", EntityTypeCache.Get( sms.GetType() ).Guid.ToString() );

            // SmsCapture reloads its own settings from the database on every send.
            SetValue( sms.Attributes["Active"], 0, "True" );
            sms.LoadAttributes();

            body();
        }
        finally
        {
            undo.Reverse();
            undo.ForEach( a => a() );
            listener.Stop();
        }

        lock ( _emails )
        {
            Out( "emails", _emails.Count );
            _emails.OrderBy( m => m, StringComparer.Ordinal ).ToList().ForEach( m => Out( "email", m ) );
            _emails.Clear();
        }

        using ( var db = new RockContext() )
        {
            var texts = new org.secc.SmsCapture.Model.CapturedSmsService( db ).Queryable().AsNoTracking().ToList().Where( c => c.ToNumber.AsNumeric().Contains( "55501" ) ).ToList();
            Out( "texts", texts.Count );
            texts.Select( c => c.FromNumber + " > " + c.ToNumber + " | " + c.Body ).OrderBy( c => c, StringComparer.Ordinal ).ToList().ForEach( c => Out( "text", c ) );
        }
    }

    /// <summary>The smallest SMTP server System.Net.Mail will talk to.</summary>
    private void ReceiveEmail( System.Net.Sockets.TcpListener listener )
    {
        try
        {
            while ( true )
            {
                using ( var client = listener.AcceptTcpClient() )
                using ( var stream = client.GetStream() )
                using ( var reader = new System.IO.StreamReader( stream ) )
                using ( var writer = new System.IO.StreamWriter( stream ) { AutoFlush = true, NewLine = "\r\n" } )
                {
                    writer.WriteLine( "220 test" );
                    var to = new List<string>();
                    string line;
                    while ( ( line = reader.ReadLine() ) != null )
                    {
                        if ( line.StartsWith( "RCPT", StringComparison.OrdinalIgnoreCase ) )
                        {
                            to.Add( line.Split( '<', '>' )[1] );
                        }

                        if ( line.StartsWith( "DATA", StringComparison.OrdinalIgnoreCase ) )
                        {
                            writer.WriteLine( "354 go" );
                            var data = new StringBuilder();
                            while ( ( line = reader.ReadLine() ) != "." )
                            {
                                // SMTP doubles a dot at the start of a line.
                                data.Append( line.StartsWith( "." ) ? line.Substring( 1 ) : line ).Append( '\n' );
                            }

                            lock ( _emails )
                            {
                                _emails.Add( DescribeEmail( to, data.ToString() ) );
                            }

                            to.Clear();
                        }

                        writer.WriteLine( line != null && line.StartsWith( "QUIT", StringComparison.OrdinalIgnoreCase ) ? "221 bye" : "250 ok" );
                    }
                }
            }
        }
        catch ( System.Net.Sockets.SocketException )
        {
            // The listener was stopped.
        }
        catch ( InvalidOperationException )
        {
            // The listener was stopped before this thread asked for the next message.
        }
        catch ( System.IO.IOException )
        {
            // The client hung up.
        }
    }

    private static string DescribeEmail( List<string> to, string data )
    {
        Func<string, string> header = name => System.Text.RegularExpressions.Regex.Match( data, "(?im)^" + name + ": *(.*)$" ).Groups[1].Value.Trim();
        var parts = System.Text.RegularExpressions.Regex.Matches( data, @"(?s)Content-Transfer-Encoding: (\S+)\n(?:[A-Za-z-]+:[^\n]*\n)*\n(.*?)(?=\n--|\n*$)" );
        var body = parts.Cast<System.Text.RegularExpressions.Match>().Select( p => p.Groups[1].Value == "base64"
            ? Encoding.UTF8.GetString( Convert.FromBase64String( p.Groups[2].Value.Replace( "\n", "" ) ) )
            : System.Text.RegularExpressions.Regex.Replace( p.Groups[2].Value.Replace( "=\n", "" ), "=([0-9A-F]{2})", m => ( ( char ) Convert.ToInt32( m.Groups[1].Value, 16 ) ).ToString() ) );
        return "to " + string.Join( ",", to.OrderBy( t => t ) ) + " | from " + header( "from" ) + " | " + header( "subject" ) + " | " + string.Join( " || ", body ).Trim();
    }

    #endregion
</script>
