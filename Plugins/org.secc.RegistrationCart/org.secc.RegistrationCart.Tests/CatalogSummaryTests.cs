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
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using org.secc.RegistrationCart.Domain;
using org.secc.RegistrationCart.Model;
using org.secc.RegistrationCart.Services;
using Rock.Model;
using Xunit;

namespace org.secc.RegistrationCart.Tests;

/// <summary>
/// The camps page reads the catalog without its fees
/// (<see cref="CatalogService.GetCatalogSummary"/>). These put one season through what the
/// catalog does with the records it read and through what the lighter read does with its rows,
/// and hold the two to everything the page shows: the same templates and instances in the same
/// order, with the same price, dates, campus, image and seats. The rules both share (price,
/// event dates, image) are checked on their own. The lighter read's rows are made here by its
/// own choice of columns (<see cref="CatalogService.ToSummaryRow"/>), run in memory over the
/// records. The SQL itself is not run here: not which instances are open, nor the order the
/// database gives them. Every template and instance has a settings row (the defaults for a
/// missing one come from Rock's settings).
/// </summary>
public class CatalogSummaryTests
{
    private static readonly DateTime Now = new DateTime( 2026, 3, 1, 9, 0, 0 );

    private sealed record Tpl( int Id, string Name, int Order, bool Visible, bool WaitList, decimal Cost, bool? CostOnInstance,
        string? Description = null, int? CategoryId = null, string? Category = null, string? SettingImage = null, string? SettingDescription = null );

    private sealed record Inst( int TemplateId, int Id, string Name, GradeBand Bands, int Order = 0, bool Visible = true, decimal? Cost = null,
        int? Max = null, int Registered = 0, string? SettingStart = null, string? SettingEnd = null,
        int? LinkedCampusId = null, string? LinkedStart = null, string? LinkedEnd = null, int? PhotoId = null, string? Closes = null )
    {
        public bool IsLinked => LinkedCampusId.HasValue || LinkedStart != null || LinkedEnd != null || PhotoId.HasValue;
    }

    private static readonly Tpl[] Templates =
    {
        new Tpl( 1, "2026 | 3RD-5TH | CAMPER | BB", 2, true, true, 305m, false, "Template text", 3, "Camps", SettingDescription: "Catalog text" ),
        new Tpl( 2, "2026 | 3RD-5TH | CAMPER | LA", 2, true, false, 0m, true, "La Grange text", 3, "Camps", SettingImage: "/Content/la.png" ),
        new Tpl( 3, "2026 | HIGH SCHOOL CAMP | STUDENT UNDER 18 | ALL", 1, true, false, 450m, null ),
        new Tpl( 4, "2026 | MIDDLE SCHOOL CAMP | STUDENT | BB", 0, false, true, 380m, false, "Hidden template", 3, "Camps" ),
        new Tpl( 5, "Marriage Retreat", 0, true, true, 120m, false, "Retreat text", 4, "Retreats" ),
        new Tpl( 6, "2026 | MIDDLE SCHOOL CAMP | STUDENT | LA", 0, true, true, 380m, false, "Middle school text", 3, "Camps" )
    };

    /// <summary>The season's instances in the order the database gives them: by template name, then instance name.</summary>
    private static readonly Inst[] Instances =
    {
        new Inst( 1, 10, "2026 | 3RD-5TH | CAMPER | BLANKENBAKER", GradeBand.Elementary, Cost: 999m, Max: 3, Registered: 3, LinkedStart: "2026-07-06", LinkedEnd: "2026-07-09" ),
        new Inst( 1, 11, "2026 | 3RD-5TH | CAMPER | BLANKENBAKER WEEK 2", GradeBand.Elementary, Order: -1, Max: 10, Registered: 6,
            SettingStart: "2026-07-13", SettingEnd: "2026-07-16", LinkedStart: "2026-07-20", LinkedEnd: "2026-07-23", PhotoId: 77 ),
        new Inst( 1, 12, "2026 | 3RD-5TH | CAMPER | HIDDEN", GradeBand.Elementary, Visible: false ),
        new Inst( 2, 20, "2026 | 3RD-5TH | CAMPER | LA GRANGE", GradeBand.Elementary, Cost: 275m, Max: 2, Registered: 2, PhotoId: 88 ),
        new Inst( 2, 21, "2026 | 3RD-5TH | CAMPER | LA GRANGE WEEK 2", GradeBand.Elementary ),
        new Inst( 3, 39, "2026 | HIGH SCHOOL CAMP | STUDENT UNDER 18 | A HIDDEN ONE", GradeBand.HighSchool, Visible: false, PhotoId: 55 ),
        new Inst( 3, 40, "2026 | HIGH SCHOOL CAMP | STUDENT UNDER 18 | BLANKENBAKER", GradeBand.HighSchool, LinkedCampusId: 6, PhotoId: 66 ),
        new Inst( 3, 41, "2026 | HIGH SCHOOL CAMP | STUDENT UNDER 18 | LA GRANGE", GradeBand.HighSchool, SettingStart: "2026-06-22", Closes: "2026-02-01" ),
        new Inst( 4, 50, "2026 | MIDDLE SCHOOL CAMP | STUDENT | BLANKENBAKER", GradeBand.MiddleSchool ),
        new Inst( 6, 60, "2026 | MIDDLE SCHOOL CAMP | STUDENT | LA GRANGE", GradeBand.MiddleSchool, Max: 5, Registered: 4, LinkedCampusId: 1, Closes: "2026-05-01" ),
        new Inst( 5, 70, "Marriage Retreat | Fall", GradeBand.Adults, Visible: false )
    };

    private static DateTime? Day( string? text ) => text == null ? null : DateTime.Parse( text, System.Globalization.CultureInfo.InvariantCulture );

    /// <summary>The viewer has one child in the cart for week 2.</summary>
    private static Cart ViewerCart() => new Cart { LineItems = new List<CartLineItem> { new CartLineItem { RegistrationInstanceId = 11 } } };

    private static TemplateSetting SettingOf( Tpl t ) =>
        new TemplateSetting { RegistrationTemplateId = t.Id, IsVisible = t.Visible, Order = t.Order, ImageUrl = t.SettingImage, CatalogDescription = t.SettingDescription };

    private static RegistrationInstance Record( Inst i, RegistrationTemplate? template ) =>
        new RegistrationInstance { Id = i.Id, Name = i.Name, RegistrationTemplateId = i.TemplateId, RegistrationTemplate = template, Cost = i.Cost, MaxAttendees = i.Max, EndDateTime = Day( i.Closes ) };

    private static CatalogService.Lookups Lookups( Cart? viewerCart ) => new CatalogService.Lookups
    {
        InstanceSettings = Instances.ToDictionary( i => i.Id, i => new InstanceSetting
        {
            RegistrationInstanceId = i.Id,
            IsVisible = i.Visible,
            EligibleGradeBands = i.Bands,
            Order = i.Order,
            EventStartDate = Day( i.SettingStart ),
            EventEndDate = Day( i.SettingEnd )
        } ),
        Linkages = Instances.Where( i => i.IsLinked ).ToDictionary( i => i.Id, i => new CatalogService.LinkedEvent
        {
            InstanceId = i.Id,
            CampusId = i.LinkedCampusId,
            Start = Day( i.LinkedStart ),
            End = Day( i.LinkedEnd ),
            PhotoId = i.PhotoId
        } ),
        SeatCounts = Instances.ToDictionary( i => i.Id, i => new SeatCounts( i.Max, i.Registered, 0, false, 0 ) ),
        ViewerCart = viewerCart!,
        Now = Now,
        CampusName = id => id == 1 ? "Blankenbaker" : id == 6 ? "La Grange" : null!
    };

    private static RegistrationTemplate TemplateRecord( Tpl t ) => new RegistrationTemplate
    {
        Id = t.Id,
        Name = t.Name,
        Description = t.Description,
        CategoryId = t.CategoryId,
        Category = t.Category == null ? null : new Category { Id = t.CategoryId!.Value, Name = t.Category },
        Cost = t.Cost,
        SetCostOnInstance = t.CostOnInstance,
        WaitListEnabled = t.WaitList
    };

    /// <summary>
    /// What the catalog makes of the season before its fees: each template record with its
    /// instances, as its read loads them. Not arranged yet.
    /// </summary>
    private static List<CatalogService.CatalogTemplate> Full( Cart? viewerCart = null )
    {
        var lookups = Lookups( viewerCart );
        return Templates.Select( t =>
        {
            var template = TemplateRecord( t );
            return CatalogService.ShownTemplate( template, Instances.Where( i => i.TemplateId == t.Id ).Select( i => Record( i, template ) ).ToList(), SettingOf( t ), lookups );
        } ).ToList();
    }

    /// <summary>The lighter read's own choice of columns, run in memory.</summary>
    private static readonly Func<RegistrationInstance, CatalogService.SummaryRow> ReadRow = CatalogService.ToSummaryRow.Compile();

    /// <summary>
    /// The rows the lighter read gets for the season: each instance with the columns it reads
    /// of its template. A template without a category is given an empty one to read the name
    /// from, as the database gives a null name where memory would stop.
    /// </summary>
    private static List<CatalogService.SummaryRow> Rows() =>
        Instances.Select( i =>
        {
            var template = TemplateRecord( Templates.Single( t => t.Id == i.TemplateId ) );
            template.Category = template.Category ?? new Category();
            return ReadRow( Record( i, template ) );
        } ).ToList();

    /// <summary>What the lighter read makes of the season.</summary>
    private static List<CatalogService.CatalogTemplate> Light( Cart? viewerCart = null ) =>
        CatalogService.Summary( Rows(), Templates.ToDictionary( t => t.Id, SettingOf ), Lookups( viewerCart ) );

    /// <summary>Everything the camps page reads from a catalog, a line for each template and instance.</summary>
    private static List<string> Shown( IEnumerable<CatalogService.CatalogTemplate> catalog )
    {
        var lines = new List<string>();
        foreach ( var t in catalog )
        {
            lines.Add( $"{t.Template.Id}|{t.Template.IdKey}|{t.Template.Name}|{t.Template.Category?.Name}|{t.Description}|{t.ImageUrl}" );
            foreach ( var i in t.Instances )
            {
                lines.Add( $"  {i.Instance.Id}|{i.Instance.Name}|{i.Price}|{i.EventStart:s}|{i.EventEnd:s}|{i.EventDateSource}|{i.CampusId}|{i.CampusName}|{i.Bands}|{i.SpotsRemaining}|{i.IsFull}|{i.WaitListEnabled}|{i.RegisteredCount}|{i.IsOpen}" );
            }
        }

        return lines;
    }

    private static CatalogService.CatalogInstance Option( List<CatalogService.CatalogTemplate> catalog, int instanceId ) =>
        catalog.SelectMany( t => t.Instances ).Single( i => i.Instance.Id == instanceId );

    [Theory]
    [InlineData( false )]
    [InlineData( true )]
    public void LighterRead_ShowsWhatTheCatalogShows_InItsOrder( bool withCart )
    {
        var fromCatalog = Shown( CatalogService.Arrange( Full( withCart ? ViewerCart() : null ), includeHidden: false ) );
        var fromLighterRead = Shown( Light( withCart ? ViewerCart() : null ) );

        Assert.Equal( fromCatalog, fromLighterRead );
        Assert.Equal( 11, fromLighterRead.Count );
    }

    [Fact]
    public void Shoppers_SeeNoHiddenTemplateOrInstance_NorATemplateLeftWithNone()
    {
        var shown = Light();

        Assert.Equal( new[] { 6, 3, 1, 2 }, shown.Select( t => t.Template.Id ) );
        Assert.Equal( new[] { 60, 40, 41, 11, 10, 20, 21 }, shown.SelectMany( t => t.Instances ).Select( i => i.Instance.Id ) );
    }

    [Fact]
    public void Staff_SeeEveryTemplate_AlsoOneWithOnlyHiddenInstances()
    {
        var all = CatalogService.Arrange( Full(), includeHidden: true );

        Assert.Equal( new[] { 4, 6, 5, 3, 1, 2 }, all.Select( t => t.Template.Id ) );
        Assert.Equal( new[] { 70 }, all.Single( t => t.Template.Id == 5 ).Instances.Select( i => i.Instance.Id ) );
    }

    [Fact]
    public void Price_IsTheTemplatesCost_OrTheInstancesWhenTheTemplateSaysSo()
    {
        var shown = Light();

        Assert.Equal( 305m, Option( shown, 10 ).Price ); // the instance's own cost is not used
        Assert.Equal( 275m, Option( shown, 20 ).Price ); // cost is set on the instance
        Assert.Equal( 0m, Option( shown, 21 ).Price );   // set on the instance, and it has none
        Assert.Equal( 450m, Option( shown, 40 ).Price ); // the template doesn't say
    }

    [Fact]
    public void EventDates_AreTheCartsSettings_ElseTheCalendarEvents()
    {
        var shown = Light();

        Assert.Equal( (Day( "2026-07-13" ), Day( "2026-07-16" ), "setting"), (Option( shown, 11 ).EventStart, Option( shown, 11 ).EventEnd, Option( shown, 11 ).EventDateSource) );
        Assert.Equal( (Day( "2026-07-06" ), Day( "2026-07-09" ), "linked"), (Option( shown, 10 ).EventStart, Option( shown, 10 ).EventEnd, Option( shown, 10 ).EventDateSource) );
        Assert.Equal( (Day( "2026-06-22" ), ( DateTime? ) null, "setting"), (Option( shown, 41 ).EventStart, Option( shown, 41 ).EventEnd, Option( shown, 41 ).EventDateSource) );
        Assert.Equal( (( DateTime? ) null, ( DateTime? ) null, ( string? ) null), (Option( shown, 21 ).EventStart, Option( shown, 21 ).EventEnd, Option( shown, 21 ).EventDateSource) );
    }

    [Fact]
    public void Image_IsTheCartsSetting_ElseTheFirstCalendarPhoto_AlsoAHiddenInstances()
    {
        var shown = Light();

        Assert.Equal( "/Content/la.png", shown.Single( t => t.Template.Id == 2 ).ImageUrl );
        Assert.Equal( "/GetImage.ashx?id=77&maxwidth=600", shown.Single( t => t.Template.Id == 1 ).ImageUrl );
        Assert.Equal( "/GetImage.ashx?id=55&maxwidth=600", shown.Single( t => t.Template.Id == 3 ).ImageUrl );
        Assert.Null( shown.Single( t => t.Template.Id == 6 ).ImageUrl );
    }

    [Fact]
    public void Template_ShowsItsCategoryAndTheCartsDescription_ElseItsOwn()
    {
        var shown = Light();

        Assert.Equal( "Camps", shown.Single( t => t.Template.Id == 1 ).Template.Category.Name );
        Assert.Equal( "Catalog text", shown.Single( t => t.Template.Id == 1 ).Description );
        Assert.Equal( "La Grange text", shown.Single( t => t.Template.Id == 2 ).Description );
        Assert.Null( shown.Single( t => t.Template.Id == 3 ).Template.Category );
        Assert.Null( shown.Single( t => t.Template.Id == 3 ).Description );
    }

    [Fact]
    public void Campus_IsTheCalendarEvents_AndSeatsAreLessTheViewersOwnCampers()
    {
        var shown = Light( ViewerCart() );

        Assert.Equal( (6, "La Grange"), (Option( shown, 40 ).CampusId, Option( shown, 40 ).CampusName) );
        Assert.Equal( (1, "Blankenbaker"), (Option( shown, 60 ).CampusId, Option( shown, 60 ).CampusName) );
        Assert.Null( Option( shown, 41 ).CampusId );
        Assert.Equal( 3, Option( shown, 11 ).SpotsRemaining );
        Assert.Equal( 4, Option( Light(), 11 ).SpotsRemaining );
        Assert.Equal( 0, Option( shown, 10 ).SpotsRemaining );
        Assert.Null( Option( shown, 40 ).SpotsRemaining );
        Assert.Equal( 4, Option( shown, 60 ).RegisteredCount );
    }

    [Fact]
    public void Window_IsJudgedAtTheMomentOfTheRead()
    {
        var shown = Light();

        Assert.True( Option( shown, 60 ).IsOpen );
        Assert.False( Option( shown, 41 ).IsOpen );
    }

    [Fact]
    public void Instance_KnowsItsTemplatesStandIn_SoNothingReadsTheRecord()
    {
        foreach ( var template in Light() )
        {
            foreach ( var instance in template.Instances )
            {
                Assert.Same( template.Template, instance.Instance.RegistrationTemplate );
                Assert.Equal( template.Template.WaitListEnabled, instance.WaitListEnabled );
            }

            Assert.Empty( template.Fees );
        }
    }
}
