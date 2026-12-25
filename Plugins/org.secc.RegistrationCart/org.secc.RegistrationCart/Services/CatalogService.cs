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
using System.Data.Entity;
using System.Linq;
using org.secc.RegistrationCart.Model;
using Rock;
using Rock.Data;
using Rock.Model;
using Rock.Web.Cache;
using org.secc.RegistrationCart.Domain;

namespace org.secc.RegistrationCart.Services
{
    /// <summary>
    /// Builds the cart's catalog from Rock's own registration objects:
    ///   offering  = RegistrationTemplate
    ///   option    = RegistrationInstance (active, inside its registration window)
    ///   add-ons   = the template's fees and fee items
    /// The plugin's overlay tables add only what Rock lacks: visibility, grade bands,
    /// image and ordering. Nothing is duplicated — set the camp up the Rock way and it
    /// appears here.
    /// </summary>
    public class CatalogService
    {
        public class CatalogTemplate
        {
            public RegistrationTemplate Template { get; set; }
            public TemplateSetting Setting { get; set; }
            public string ImageUrl { get; set; }
            public List<CatalogInstance> Instances { get; set; } = new List<CatalogInstance>();
            public List<CatalogFee> Fees { get; set; } = new List<CatalogFee>();
            /// <summary>Opt-in: a template shows once staff turn it on (<see cref="CartSettings.DefaultVisibility"/> until then).</summary>
            public bool IsVisible => Setting?.IsVisible ?? CartSettings.DefaultVisibility;
            public int Order => Setting?.Order ?? 0;
            public string Description => Setting?.CatalogDescription.IsNotNullOrWhiteSpace() == true ? Setting.CatalogDescription : Template.Description;
        }

        public class CatalogInstance
        {
            public RegistrationInstance Instance { get; set; }
            public InstanceSetting Setting { get; set; }
            public decimal Price { get; set; }
            public int? CampusId { get; set; }
            public string CampusName { get; set; }
            public DateTime? EventStart { get; set; }
            public DateTime? EventEnd { get; set; }
            /// <summary>"linked" (calendar event), "setting" (entered by staff) or null.</summary>
            public string EventDateSource { get; set; }
            public DateTime? RegistrationDeadline => Instance.EndDateTime;
            /// <summary>
            /// Seats left for one more camper from the viewer's cart (null = no limit): what
            /// <see cref="SeatCounter"/> counts, less the viewer's own lines for this option.
            /// </summary>
            public int? SpotsRemaining { get; set; }
            public bool IsFull => SpotsRemaining.HasValue && SpotsRemaining.Value <= 0;
            /// <summary>
            /// Fee items with a Maximum Usage, by fee item id: how many are left for one more
            /// camper from the viewer's cart (<see cref="FeeItemUsage"/>, less the cart's own).
            /// </summary>
            public Dictionary<int, int> FeeItemsRemaining { get; set; } = new Dictionary<int, int>();
            /// <summary>Rock's template setting: a full instance takes wait-list registrations.</summary>
            public bool WaitListEnabled => Instance.RegistrationTemplate.WaitListEnabled;
            /// <summary>Registrants Rock counts against Max Attendees (wait list included).</summary>
            public int RegisteredCount { get; set; }
            public bool IsOpen { get; set; }
            /// <summary>The template is the opt-in gate: its instances show unless staff hide one.</summary>
            public bool IsVisible => Setting?.IsVisible ?? true;
            public GradeBand Bands => Setting?.EligibleGradeBands ?? CartSettings.DefaultGradeBands;
            public int Order => Setting?.Order ?? 0;
        }

        public class CatalogFee
        {
            public RegistrationTemplateFee Fee { get; set; }
            public List<CatalogFeeItem> Items { get; set; } = new List<CatalogFeeItem>();
            public bool IsRequired => Fee.IsRequired;
            /// <summary>Rock "Single" fees are one yes/no item; "Multiple" fees are a list, one-or-many per AllowMultiple.</summary>
            public SelectionMode Mode => Fee.FeeType == RegistrationFeeType.Multiple && !Fee.AllowMultiple ? SelectionMode.Single : SelectionMode.Multi;
            /// <summary>A required single-item fee is mandatory: it is always added.</summary>
            public bool IsLocked => Fee.IsRequired && Fee.FeeType == RegistrationFeeType.Single;
        }

        public class CatalogFeeItem
        {
            public RegistrationTemplateFeeItem Item { get; set; }
            public FeeItemSetting Setting { get; set; }
            public GradeBand Bands => Setting?.EligibleGradeBands ?? CartSettings.DefaultGradeBands;
        }

        /// <summary>
        /// An option of the catalog with only what says who can go to it (<see cref="GetOptions"/>):
        /// no template record, fees, price, dates or image.
        /// </summary>
        public class CatalogOption
        {
            public int TemplateId { get; set; }
            public string TemplateName { get; set; }
            public int InstanceId { get; set; }
            public string InstanceName { get; set; }
            /// <summary>The campus its calendar event gives it (<see cref="CatalogInstance.CampusId"/>).</summary>
            public int? CampusId { get; set; }
            public GradeBand Bands { get; set; }
            /// <summary>As <see cref="CatalogInstance.SpotsRemaining"/>.</summary>
            public int? SpotsRemaining { get; set; }
            public bool IsFull { get; set; }
            public bool WaitListEnabled { get; set; }
        }

        /// <summary>
        /// An open instance as <see cref="GetOptions"/> reads it: its template's name and
        /// wait-list setting come with it, and the template record does not.
        /// </summary>
        internal class OptionRow
        {
            public RegistrationInstance Instance { get; set; }
            public string TemplateName { get; set; }
            public bool WaitListEnabled { get; set; }
        }

        /// <summary>
        /// An open instance as <see cref="GetCatalogSummary"/> reads it, with the columns of its
        /// template that a page listing the catalog shows.
        /// </summary>
        internal class SummaryRow
        {
            public RegistrationInstance Instance { get; set; }
            public string TemplateName { get; set; }
            public string TemplateDescription { get; set; }
            public int? CategoryId { get; set; }
            public string CategoryName { get; set; }
            public decimal Cost { get; set; }
            public bool? SetCostOnInstance { get; set; }
            public bool WaitListEnabled { get; set; }
        }

        /// <summary>What a catalog read looks up about its templates and instances before it shapes them (<see cref="ShownTemplate"/>).</summary>
        internal class Lookups
        {
            public IReadOnlyDictionary<int, InstanceSetting> InstanceSettings { get; set; }
            public IReadOnlyDictionary<int, LinkedEvent> Linkages { get; set; }
            public IReadOnlyDictionary<int, SeatCounts> SeatCounts { get; set; }
            public Model.Cart ViewerCart { get; set; }
            /// <summary>The moment the read asked which registration windows are open.</summary>
            public DateTime Now { get; set; }
            /// <summary>A campus's name by id.</summary>
            public Func<int, string> CampusName { get; set; }
        }

        private readonly RockContext _rockContext;

        public CatalogService( RockContext rockContext )
        {
            _rockContext = rockContext;
        }

        /// <summary>The cart of the person viewing, so spots remaining are what's left for their next camper.</summary>
        public Model.Cart ViewerCart { get; set; }

        /// <summary>
        /// Templates with at least one open, visible instance — what shoppers see — each with
        /// all its fees and fee items. That makes it by far the largest read here, and no page
        /// calls it now: a page that lists the catalog uses <see cref="GetCatalogSummary"/>, and
        /// one that needs a template's fees uses <see cref="GetTemplate"/>.
        /// </summary>
        public List<CatalogTemplate> GetCatalog()
        {
            return Build( includeClosed: false, includeHidden: false, templateId: null );
        }

        /// <summary>
        /// <see cref="GetCatalog"/> for a page that lists the catalog and shows no fees (the camps
        /// page): the same templates and instances in the same order, with the same price, event
        /// dates, campus, image, grade bands and seats left. It reads the instances with a few
        /// columns of their template and no fees, where the catalog's read returns a row for
        /// every fee item of every instance, each carrying the whole template.
        /// <para>
        /// Each template here is a stand-in for the record. It has only its id, name,
        /// description, category name, cost and wait-list setting, and no fees, so nothing may be
        /// priced, added to a cart or saved from it: use <see cref="GetTemplate"/> for that.
        /// </para>
        /// </summary>
        public List<CatalogTemplate> GetCatalogSummary()
        {
            var now = RockDateTime.Now;
            var rows = InCatalogOrder( OpenInstances( new RegistrationInstanceService( _rockContext ).Queryable().AsNoTracking(), includeClosed: false, includeHidden: false, templateId: null, now: now ) )
                .Select( ToSummaryRow )
                .ToList();
            if ( !rows.Any() )
            {
                return new List<CatalogTemplate>();
            }

            var instances = rows.Select( r => r.Instance ).ToList();
            var instanceIds = instances.Select( i => i.Id ).ToList();
            var templateIds = instances.Select( i => i.RegistrationTemplateId ).Distinct().ToList();

            return Summary( rows, TemplateSettings( templateIds ), new Lookups
            {
                InstanceSettings = InstanceSettings( instanceIds ),
                Linkages = LinkedEvents( instanceIds ),
                SeatCounts = new SeatCounter( _rockContext ).Count( instances, ViewerCart?.Id ),
                ViewerCart = ViewerCart,
                Now = now,
                CampusName = CampusName
            } );
        }

        /// <summary>
        /// What <see cref="GetCatalogSummary"/> reads of an instance: the instance, and the
        /// columns of its template that a page listing the catalog shows. A column left out here
        /// is blank on the template's stand-in (<see cref="Summary"/>). A template with no
        /// category reads a null category name.
        /// </summary>
        internal static readonly System.Linq.Expressions.Expression<Func<RegistrationInstance, SummaryRow>> ToSummaryRow = i => new SummaryRow
        {
            Instance = i,
            TemplateName = i.RegistrationTemplate.Name,
            TemplateDescription = i.RegistrationTemplate.Description,
            CategoryId = i.RegistrationTemplate.CategoryId,
            CategoryName = i.RegistrationTemplate.Category.Name,
            Cost = i.RegistrationTemplate.Cost,
            SetCostOnInstance = i.RegistrationTemplate.SetCostOnInstance,
            WaitListEnabled = i.RegistrationTemplate.WaitListEnabled
        };

        /// <summary>
        /// The catalog those rows make, shaped and arranged as the full catalog is
        /// (<see cref="ShownTemplate"/>, <see cref="Arrange"/>). Each instance is given its
        /// template's stand-in, so nothing that asks an instance for its template reads the record.
        /// </summary>
        internal static List<CatalogTemplate> Summary( IEnumerable<SummaryRow> rows, IReadOnlyDictionary<int, TemplateSetting> templateSettings, Lookups lookups )
        {
            var catalog = rows
                .GroupBy( r => r.Instance.RegistrationTemplateId )
                .Select( g =>
                {
                    var first = g.First();
                    var template = new RegistrationTemplate
                    {
                        Id = g.Key,
                        Name = first.TemplateName,
                        Description = first.TemplateDescription,
                        CategoryId = first.CategoryId,
                        Category = first.CategoryId.HasValue ? new Category { Id = first.CategoryId.Value, Name = first.CategoryName } : null,
                        Cost = first.Cost,
                        SetCostOnInstance = first.SetCostOnInstance,
                        WaitListEnabled = first.WaitListEnabled
                    };
                    foreach ( var row in g )
                    {
                        row.Instance.RegistrationTemplate = template;
                    }

                    templateSettings.TryGetValue( g.Key, out var templateSetting );
                    return ShownTemplate( template, g.Select( r => r.Instance ), templateSetting, lookups );
                } )
                .ToList();

            return Arrange( catalog, includeHidden: false );
        }

        /// <summary>One template with its open, visible instances and fees (null if none).</summary>
        public CatalogTemplate GetTemplate( int templateId )
        {
            return Build( includeClosed: false, includeHidden: false, templateId: templateId ).FirstOrDefault();
        }

        /// <summary>
        /// The options <see cref="GetCatalog"/> lists (those of <paramref name="ofTemplateIds"/>
        /// when given), in the same order and with the same campus, grade bands and seats left,
        /// for a page that says who can go where and prices nothing. It reads the instances with
        /// their template's name alone, and no fees: the catalog's read returns a row for every
        /// fee item of every instance, each carrying the whole template (its email templates
        /// included), which for a full season is tens of megabytes.
        /// </summary>
        public List<CatalogOption> GetOptions( List<int> ofTemplateIds = null )
        {
            var instanceQuery = new RegistrationInstanceService( _rockContext ).Queryable().AsNoTracking();
            if ( ofTemplateIds != null )
            {
                instanceQuery = instanceQuery.Where( i => ofTemplateIds.Contains( i.RegistrationTemplateId ) );
            }

            var rows = InCatalogOrder( OpenInstances( instanceQuery, includeClosed: false, includeHidden: false, templateId: null, now: RockDateTime.Now ) )
                .Select( i => new OptionRow { Instance = i, TemplateName = i.RegistrationTemplate.Name, WaitListEnabled = i.RegistrationTemplate.WaitListEnabled } )
                .ToList();
            if ( !rows.Any() )
            {
                return new List<CatalogOption>();
            }

            var instances = rows.Select( r => r.Instance ).ToList();
            var instanceIds = instances.Select( i => i.Id ).ToList();
            var templateIds = instances.Select( i => i.RegistrationTemplateId ).Distinct().ToList();
            var templateSettings = TemplateSettings( templateIds );
            var instanceSettings = InstanceSettings( instanceIds );
            var linkedCampusIds = LinkedEvents( instanceIds ).ToDictionary( l => l.Key, l => l.Value.CampusId );
            var seatCounts = new SeatCounter( _rockContext ).Count( instances, ViewerCart?.Id );

            return Options( rows, templateSettings, instanceSettings, linkedCampusIds, seatCounts, ViewerCart );
        }

        /// <summary>
        /// The options those rows make, with the cart's settings, each instance's calendar campus
        /// and its seat counts. It builds them with the catalog's own classes
        /// (<see cref="ShownInstance"/>) and arrangement (<see cref="Arrange"/>), so the list
        /// cannot come to differ from the catalog's. Each template here is a stand-in for the
        /// record with only its id, name and wait-list setting, and never leaves this method.
        /// </summary>
        internal static List<CatalogOption> Options( IEnumerable<OptionRow> rows, IReadOnlyDictionary<int, TemplateSetting> templateSettings, IReadOnlyDictionary<int, InstanceSetting> instanceSettings,
            IReadOnlyDictionary<int, int?> linkedCampusIds, IReadOnlyDictionary<int, SeatCounts> seatCounts, Model.Cart viewerCart )
        {
            var catalog = rows
                .GroupBy( r => r.Instance.RegistrationTemplateId )
                .Select( g =>
                {
                    templateSettings.TryGetValue( g.Key, out var templateSetting );
                    return new CatalogTemplate
                    {
                        Template = new RegistrationTemplate { Id = g.Key, Name = g.First().TemplateName, WaitListEnabled = g.First().WaitListEnabled },
                        Setting = templateSetting,
                        Instances = g.Select( r =>
                        {
                            instanceSettings.TryGetValue( r.Instance.Id, out var instanceSetting );
                            linkedCampusIds.TryGetValue( r.Instance.Id, out var linkedCampusId );
                            return ShownInstance( r.Instance, instanceSetting, linkedCampusId, seatCounts[r.Instance.Id], viewerCart );
                        } ).ToList()
                    };
                } );

            return Options( Arrange( catalog, includeHidden: false ) );
        }

        /// <summary>
        /// An instance of the catalog with what says who can go to it: its settings (visible,
        /// order, grade bands), its calendar event's campus and the seats left for the viewer's
        /// next camper. The catalog and <see cref="GetOptions"/> both start from this.
        /// </summary>
        internal static CatalogInstance ShownInstance( RegistrationInstance instance, InstanceSetting setting, int? linkedCampusId, SeatCounts seatCounts, Model.Cart viewerCart ) =>
            new CatalogInstance
            {
                Instance = instance,
                Setting = setting,
                CampusId = linkedCampusId,
                SpotsRemaining = SpotsRemaining( seatCounts, instance.Id, viewerCart )
            };

        /// <summary>
        /// A template of the catalog with its instances as a page lists them, before any fees:
        /// each instance's price (the template's cost, or its own when the template sets cost on
        /// the instance), event dates (the cart's settings, else its calendar event's), campus
        /// and seats, and the template's image (the cart's setting, else the first calendar
        /// event photo among its instances). The one place those are decided, for the full
        /// catalog and for <see cref="GetCatalogSummary"/>. Hidden instances are still here:
        /// <see cref="Arrange"/> drops them.
        /// </summary>
        internal static CatalogTemplate ShownTemplate( RegistrationTemplate template, IEnumerable<RegistrationInstance> instances, TemplateSetting templateSetting, Lookups lookups )
        {
            var shown = new CatalogTemplate { Template = template, Setting = templateSetting };

            int? photoId = null;
            foreach ( var instance in instances )
            {
                lookups.InstanceSettings.TryGetValue( instance.Id, out var instanceSetting );
                lookups.Linkages.TryGetValue( instance.Id, out var linkage );
                photoId = photoId ?? linkage?.PhotoId;

                var (eventStart, eventEnd) = EventDates( instanceSetting?.EventStartDate, instanceSetting?.EventEndDate, linkage?.Start, linkage?.End );
                var ci = ShownInstance( instance, instanceSetting, linkage?.CampusId, lookups.SeatCounts[instance.Id], lookups.ViewerCart );
                ci.Price = template.SetCostOnInstance == true ? ( instance.Cost ?? 0m ) : template.Cost;
                ci.CampusName = linkage?.CampusId != null ? lookups.CampusName( linkage.CampusId.Value ) : null;
                ci.EventStart = eventStart;
                ci.EventEnd = eventEnd;
                ci.EventDateSource = instanceSetting?.EventStartDate != null ? "setting" : ( linkage?.Start != null ? "linked" : null );
                ci.RegisteredCount = lookups.SeatCounts[instance.Id].Registrants;
                ci.IsOpen = CheckoutRules.IsWindowOpen( instance.StartDateTime, instance.EndDateTime, lookups.Now );
                shown.Instances.Add( ci );
            }

            shown.ImageUrl = templateSetting?.ImageUrl.IsNotNullOrWhiteSpace() == true
                ? templateSetting.ImageUrl
                : ( photoId.HasValue ? $"/GetImage.ashx?id={photoId.Value}&maxwidth=600" : null );

            return shown;
        }

        private static string CampusName( int campusId ) => CampusCache.Get( campusId )?.Name;

        /// <summary>
        /// Puts a catalog as it is shown: templates by their order then name, each with its
        /// instances by their order then name. Unless <paramref name="includeHidden"/>, the hidden
        /// ones are left out, and so is a template left with no instance. The one place that
        /// decides it, for the catalog, <see cref="GetCatalogSummary"/> and
        /// <see cref="GetOptions"/>. It changes the templates it is given: each keeps only the
        /// instances shown.
        /// </summary>
        internal static List<CatalogTemplate> Arrange( IEnumerable<CatalogTemplate> templates, bool includeHidden )
        {
            var shown = templates.Where( t => includeHidden || t.IsVisible ).ToList();
            foreach ( var template in shown )
            {
                template.Instances = template.Instances
                    .Where( i => includeHidden || i.IsVisible )
                    .OrderBy( i => i.Order ).ThenBy( i => i.Instance.Name )
                    .ToList();
            }

            return shown
                .Where( t => includeHidden || t.Instances.Any() )
                .OrderBy( t => t.Order ).ThenBy( t => t.Template.Name )
                .ToList();
        }

        /// <summary>The options of a catalog already arranged (<see cref="Arrange"/>), in its order.</summary>
        internal static List<CatalogOption> Options( IEnumerable<CatalogTemplate> catalog ) =>
            catalog.SelectMany( t => t.Instances.Select( i => new CatalogOption
            {
                TemplateId = t.Template.Id,
                TemplateName = t.Template.Name,
                InstanceId = i.Instance.Id,
                InstanceName = i.Instance.Name,
                CampusId = i.CampusId,
                Bands = i.Bands,
                SpotsRemaining = i.SpotsRemaining,
                IsFull = i.IsFull,
                WaitListEnabled = t.Template.WaitListEnabled
            } ) ).ToList();

        /// <summary>Every active template with every active instance, for the admin screen.</summary>
        public List<CatalogTemplate> GetAdminCatalog()
        {
            return Build( includeClosed: true, includeHidden: true, templateId: null );
        }

        /// <summary>A single open, visible instance (with its template + fees) or null.</summary>
        public CatalogInstance GetOpenInstance( int registrationInstanceId, out CatalogTemplate template )
        {
            template = null;
            var templateId = new RegistrationInstanceService( _rockContext ).Queryable()
                .Where( i => i.Id == registrationInstanceId )
                .Select( i => ( int? ) i.RegistrationTemplateId )
                .FirstOrDefault();
            if ( templateId == null )
            {
                return null;
            }

            template = GetTemplate( templateId.Value );
            return template?.Instances.FirstOrDefault( i => i.Instance.Id == registrationInstanceId );
        }

        /// <summary>
        /// The group the instance's event linkage places registrants in. Rock's RegistrationEntry
        /// finds it from the calendar link it was opened from; the cart has no such link, so it
        /// uses the instance's first linkage that names a group (each camp has one).
        /// </summary>
        public int? GetLinkedGroupId( int registrationInstanceId )
        {
            return new EventItemOccurrenceGroupMapService( _rockContext ).Queryable()
                .Where( m => m.RegistrationInstanceId == registrationInstanceId && m.GroupId.HasValue )
                .OrderBy( m => m.Id )
                .Select( m => m.GroupId )
                .FirstOrDefault();
        }

        /// <summary>
        /// The role a registrant gets in the linked group, as Rock's RegistrationEntry picks it:
        /// the template's group member role when the group is of the template's group type, else
        /// the group type's default role (or its first).
        /// </summary>
        public static int GroupRoleId( int? templateGroupTypeId, int? templateGroupMemberRoleId, Group group ) =>
            templateGroupTypeId == group.GroupTypeId && templateGroupMemberRoleId.HasValue
                ? templateGroupMemberRoleId.Value
                : group.GroupType.DefaultGroupRoleId ?? group.GroupType.Roles.Select( r => r.Id ).FirstOrDefault();

        /// <summary>Event date text per instance id, for cart and checkout lines (empty when unknown).</summary>
        public Dictionary<int, string> GetEventDateTexts( IEnumerable<int> instanceIds )
        {
            var ids = instanceIds.Distinct().ToList();
            var result = ids.ToDictionary( id => id, id => "" );
            if ( !ids.Any() )
            {
                return result;
            }

            var settings = new InstanceSettingService( _rockContext ).Queryable()
                .Where( s => ids.Contains( s.RegistrationInstanceId ) )
                .Select( s => new { s.RegistrationInstanceId, s.EventStartDate, s.EventEndDate } )
                .ToList()
                .ToDictionary( s => s.RegistrationInstanceId );
            var linked = LinkedEvents( ids );

            foreach ( var id in ids )
            {
                settings.TryGetValue( id, out var setting );
                linked.TryGetValue( id, out var link );
                var (start, end) = EventDates( setting?.EventStartDate, setting?.EventEndDate, link?.Start, link?.End );
                result[id] = DateRangeText( start, end );
            }

            return result;
        }

        /// <summary>
        /// An instance's event dates: the ones staff entered in the cart's settings (a start
        /// date is what makes them count), else its linked calendar occurrence's.
        /// </summary>
        private static (DateTime? Start, DateTime? End) EventDates( DateTime? settingStart, DateTime? settingEnd, DateTime? linkedStart, DateTime? linkedEnd ) =>
            settingStart.HasValue ? (settingStart, settingEnd) : (linkedStart, linkedEnd);

        /// <summary>An instance's first calendar linkage: its campus, occurrence dates and event photo.</summary>
        internal class LinkedEvent
        {
            public int InstanceId { get; set; }
            public int? CampusId { get; set; }
            public DateTime? Start { get; set; }
            public DateTime? End { get; set; }
            public int? PhotoId { get; set; }
        }

        private Dictionary<int, LinkedEvent> LinkedEvents( List<int> instanceIds ) =>
            new EventItemOccurrenceGroupMapService( _rockContext ).Queryable()
                .Where( m => m.RegistrationInstanceId.HasValue && instanceIds.Contains( m.RegistrationInstanceId.Value ) )
                .OrderBy( m => m.Id )
                .Select( m => new LinkedEvent
                {
                    InstanceId = m.RegistrationInstanceId.Value,
                    CampusId = m.CampusId ?? m.EventItemOccurrence.CampusId,
                    Start = m.EventItemOccurrence.Schedule.EffectiveStartDate ?? m.EventItemOccurrence.NextStartDateTime,
                    End = m.EventItemOccurrence.Schedule.EffectiveEndDate,
                    PhotoId = m.EventItemOccurrence.EventItem.PhotoId
                } )
                .ToList()
                .GroupBy( l => l.InstanceId )
                .ToDictionary( g => g.Key, g => g.First() );

        /// <summary>"Jul 5–9, 2027", "Sep 17 – Oct 2, 2027", "Jul 5, 2027".</summary>
        public static string DateRangeText( DateTime? start, DateTime? end )
        {
            if ( start == null && end == null ) return "";
            if ( start != null && end == null ) return start.Value.ToString( "MMM d, yyyy" );
            if ( start == null ) return "Ends " + end.Value.ToString( "MMM d, yyyy" );
            if ( start.Value.Date == end.Value.Date ) return start.Value.ToString( "MMM d, yyyy" );
            if ( start.Value.Year == end.Value.Year && start.Value.Month == end.Value.Month ) return $"{start.Value:MMM d}–{end.Value:d, yyyy}";
            if ( start.Value.Year == end.Value.Year ) return $"{start.Value:MMM d} – {end.Value:MMM d, yyyy}";
            return $"{start.Value:MMM d, yyyy} – {end.Value:MMM d, yyyy}";
        }

        /// <summary>
        /// Which instances a catalog holds: active ones of active templates, and for shoppers only
        /// those inside their registration window whose template the cart shows.
        /// </summary>
        private IQueryable<RegistrationInstance> OpenInstances( IQueryable<RegistrationInstance> instanceQuery, bool includeClosed, bool includeHidden, int? templateId, DateTime now )
        {
            instanceQuery = instanceQuery.Where( i => i.IsActive && i.RegistrationTemplate.IsActive );

            if ( templateId.HasValue )
            {
                instanceQuery = instanceQuery.Where( i => i.RegistrationTemplateId == templateId.Value );
            }

            if ( !includeClosed )
            {
                instanceQuery = instanceQuery.Where( i =>
                    ( i.StartDateTime == null || i.StartDateTime <= now ) &&
                    ( i.EndDateTime == null || i.EndDateTime >= now ) );
            }

            if ( !includeHidden )
            {
                // The catalog is opt-in, so only a few of Rock's open instances belong to it: ask
                // the database for those templates only, rather than loading every open instance
                // (with its fees, seat counts and event links) and dropping most of them below.
                var settings = new TemplateSettingService( _rockContext ).Queryable();
                instanceQuery = CartSettings.DefaultVisibility
                    ? instanceQuery.Where( i => !settings.Any( s => s.RegistrationTemplateId == i.RegistrationTemplateId && !s.IsVisible ) )
                    : instanceQuery.Where( i => settings.Any( s => s.RegistrationTemplateId == i.RegistrationTemplateId && s.IsVisible ) );
            }

            return instanceQuery;
        }

        /// <summary>
        /// The order the catalog's read gives its instances, for a read that loads no fees: by
        /// template name then instance name, and ids last, which is how the catalog's read orders
        /// instances of the same name.
        /// </summary>
        private static IOrderedQueryable<RegistrationInstance> InCatalogOrder( IQueryable<RegistrationInstance> instances ) =>
            instances.OrderBy( i => i.RegistrationTemplate.Name ).ThenBy( i => i.Name ).ThenBy( i => i.RegistrationTemplateId ).ThenBy( i => i.Id );

        private Dictionary<int, TemplateSetting> TemplateSettings( List<int> templateIds ) =>
            new TemplateSettingService( _rockContext ).Queryable()
                .Where( s => templateIds.Contains( s.RegistrationTemplateId ) ).ToList()
                .ToDictionary( s => s.RegistrationTemplateId );

        private Dictionary<int, InstanceSetting> InstanceSettings( List<int> instanceIds ) =>
            new InstanceSettingService( _rockContext ).Queryable()
                .Where( s => instanceIds.Contains( s.RegistrationInstanceId ) ).ToList()
                .ToDictionary( s => s.RegistrationInstanceId );

        /// <summary>
        /// Seats left for one more camper from the viewer's cart (null = no limit): what checkout
        /// counts (open carts hold none), less the viewer's own campers for the option.
        /// </summary>
        private static int? SpotsRemaining( SeatCounts counts, int instanceId, Model.Cart viewerCart )
        {
            var spots = CheckoutRules.SpotsAvailable( counts );
            if ( !spots.HasValue )
            {
                return null;
            }

            var own = viewerCart?.LineItems.Count( l => l.RegistrationInstanceId == instanceId ) ?? 0;
            return Math.Max( 0, spots.Value - own );
        }

        private List<CatalogTemplate> Build( bool includeClosed, bool includeHidden, int? templateId )
        {
            var now = RockDateTime.Now;
            var instanceQuery = OpenInstances( new RegistrationInstanceService( _rockContext ).Queryable()
                .Include( i => i.RegistrationTemplate.Fees.Select( f => f.FeeItems ) ), includeClosed, includeHidden, templateId, now );

            var instances = instanceQuery.OrderBy( i => i.RegistrationTemplate.Name ).ThenBy( i => i.Name ).ToList();
            if ( !instances.Any() )
            {
                return new List<CatalogTemplate>();
            }

            var instanceIds = instances.Select( i => i.Id ).ToList();
            var templateIds = instances.Select( i => i.RegistrationTemplateId ).Distinct().ToList();

            var templateSettings = TemplateSettings( templateIds );
            var instanceSettings = InstanceSettings( instanceIds );
            var feeItemSettings = new FeeItemSettingService( _rockContext ).Queryable()
                .Where( s => templateIds.Contains( s.RegistrationTemplateFeeItem.RegistrationTemplateFee.RegistrationTemplateId ) ).ToList()
                .ToDictionary( s => s.RegistrationTemplateFeeItemId );

            // Campus + event date via the instance's event linkage (if any).
            var linkages = LinkedEvents( instanceIds );

            // Seats, counted as checkout counts them (open carts hold none), less the viewer's
            // own campers for each option.
            var seatCounts = new SeatCounter( _rockContext ).Count( instances, ViewerCart?.Id );
            var feeItemsRemaining = new FeeItemUsage( _rockContext ).Remaining( instances, ViewerCart?.Id );
            var lookups = new Lookups { InstanceSettings = instanceSettings, Linkages = linkages, SeatCounts = seatCounts, ViewerCart = ViewerCart, Now = now, CampusName = CampusName };

            var result = new List<CatalogTemplate>();
            foreach ( var group in instances.GroupBy( i => i.RegistrationTemplateId ) )
            {
                var template = group.First().RegistrationTemplate;
                templateSettings.TryGetValue( template.Id, out var templateSetting );
                var catalogTemplate = ShownTemplate( template, group, templateSetting, lookups );

                foreach ( var ci in catalogTemplate.Instances )
                {
                    foreach ( var item in feeItemsRemaining[ci.Instance.Id] )
                    {
                        var own = ViewerCart?.LineItems.Where( l => l.RegistrationInstanceId == ci.Instance.Id ).Sum( l => l.AddOns.Count( a => a.RegistrationTemplateFeeItemId == item.Key ) ) ?? 0;
                        ci.FeeItemsRemaining[item.Key] = Math.Max( 0, item.Value - own );
                    }
                }

                foreach ( var fee in template.Fees.Where( f => f.IsActive ).OrderBy( f => f.Order ).ThenBy( f => f.Name ) )
                {
                    var cf = new CatalogFee { Fee = fee };
                    foreach ( var item in fee.FeeItems.Where( i => i.IsActive ).OrderBy( i => i.Order ).ThenBy( i => i.Name ) )
                    {
                        feeItemSettings.TryGetValue( item.Id, out var itemSetting );
                        cf.Items.Add( new CatalogFeeItem { Item = item, Setting = itemSetting } );
                    }

                    if ( cf.Items.Any() )
                    {
                        catalogTemplate.Fees.Add( cf );
                    }
                }

                result.Add( catalogTemplate );
            }

            return Arrange( result, includeHidden );
        }
    }
}
