<%@ Page Language="C#" %>
<!-- #include file="common.inc" -->
<script runat="server">
    // Makes one page per SECC block, in the memory cache only, and lists them as id|block. ?site=internal or public.
    // Then notes the exceptions those pages throw, handled or not. ?do=exceptions lists them as id|exception, once.

    private static readonly Dictionary<string, List<Exception>> _thrown = new Dictionary<string, List<Exception>>();
    private static bool _watching;
    [ThreadStatic] private static bool _busy;

    private static void Note( object sender, System.Runtime.ExceptionServices.FirstChanceExceptionEventArgs e )
    {
        // Anything thrown in here would come straight back.
        if ( _busy || HttpContext.Current == null || e.Exception is System.Threading.ThreadAbortException )
        {
            return;
        }

        _busy = true;
        try
        {
            var page = System.Text.RegularExpressions.Regex.Match( HttpContext.Current.Request.RawUrl, @"^/page/(9\d{6})" ).Groups[1].Value;
            if ( page != "" )
            {
                lock ( _thrown )
                {
                    if ( !_thrown.ContainsKey( page ) )
                    {
                        _thrown[page] = new List<Exception>();
                    }

                    _thrown[page].Add( e.Exception );
                }
            }
        }
        catch ( Exception )
        {
            // No request yet: the site is starting.
        }
        finally
        {
            _busy = false;
        }
    }

    /// <summary>The last exception that passed through SECC code, with the first SECC method it passed through.</summary>
    private static string Describe( List<Exception> thrown )
    {
        // Compiled blocks show their file, plugin DLLs their namespace.
        var frame = new System.Text.RegularExpressions.Regex( @"at ([\w.<>`]+)\([^\n]*org_secc\\|at (org\.secc\.[\w.<>`]+)" );
        var causes = thrown.Select( x => x.GetBaseException() ).ToList();
        var last = causes.LastOrDefault( x => frame.IsMatch( x.StackTrace ?? "" ) ) ?? causes.Last();
        var place = frame.Match( last.StackTrace ?? "" );
        return last.GetType().Name + ": " + last.Message.Replace( "\r", "" ).Replace( "\n", " " ) + ( place.Success ? " at " + place.Groups[1].Value + place.Groups[2].Value : "" );
    }

    protected void Page_Load( object sender, EventArgs e )
    {
        RequireLocalTestSite();
        if ( Request.QueryString["do"] == "exceptions" )
        {
            Response.Write( _watching ? "watched\n" : "restarted\n" );
            AppDomain.CurrentDomain.FirstChanceException -= Note;
            _watching = false;
            lock ( _thrown )
            {
                foreach ( var page in _thrown )
                {
                    Response.Write( page.Key + "|" + Describe( page.Value ) + "\n" );
                }

                _thrown.Clear();
            }

            return;
        }

        var isPublic = Request.QueryString["site"] == "public";
        var firstId = isPublic ? 9100000 : 9000000;
        using ( var db = new RockContext() )
        {
            // The internal and external home pages.
            var home = PageCache.Get( ( isPublic ? "85F25819-E948-4960-9DDF-00F54D32444E" : "20F97A93-7949-4C2A-8A5E-C756FE8585CA" ).AsGuid() );
            var layoutId = new LayoutService( db ).Queryable().Where( l => l.SiteId == home.SiteId && l.FileName == "FullWidth" ).Select( l => l.Id ).First();
            var blockTypes = BlockTypeCache.All( db ).Where( b => ( b.Path ?? "" ).IndexOf( "/org_secc/", StringComparison.OrdinalIgnoreCase ) >= 0 || ( b.EntityType != null && b.EntityType.Name.StartsWith( "org.secc" ) ) );
            foreach ( var blockType in blockTypes.OrderBy( b => b.Path ).ThenBy( b => b.Name ) )
            {
                var id = firstId + blockType.Id;
                PageCache.Remove( id );
                BlockCache.Remove( id );
                var page = PageCache.Get( new Rock.Model.Page { Id = id, Guid = Guid.NewGuid(), InternalName = "Upgrade check", PageTitle = "Upgrade check", BrowserTitle = "Upgrade check", ParentPageId = home.Id, LayoutId = layoutId, EnableViewState = true } );
                BlockCache.Get( new Rock.Model.Block { Id = id, Guid = Guid.NewGuid(), PageId = id, BlockTypeId = blockType.Id, Zone = "Main", Name = "Upgrade check" } );
                typeof( PageCache ).GetField( "_blockIds", BindingFlags.Instance | BindingFlags.NonPublic ).SetValue( page, new List<int> { id } );
                Response.Write( id + "|" + ( blockType.Path ?? blockType.Name ).Replace( "~/Plugins/org_secc/", "" ) + "\n" );
            }
        }

        if ( Request.QueryString["watch"] == "1" && !_watching )
        {
            AppDomain.CurrentDomain.FirstChanceException += Note;
            _watching = true;
        }
    }
</script>
