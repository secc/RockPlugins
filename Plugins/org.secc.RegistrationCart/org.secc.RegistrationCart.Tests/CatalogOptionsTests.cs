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
using System.Collections.Generic;
using System.Linq;
using org.secc.RegistrationCart.Domain;
using org.secc.RegistrationCart.Model;
using org.secc.RegistrationCart.Services;
using Rock.Model;
using Xunit;

namespace org.secc.RegistrationCart.Tests;

/// <summary>
/// The cart's family panel reads the catalog's options without its fees
/// (<see cref="CatalogService.GetOptions"/>). These put one season through what the catalog
/// does with the records it read and through what the lighter read does with its rows, and
/// hold the two to the same options in the same order, and to the same camps offered to a
/// family member. The database reads themselves are not run here, and every template and
/// instance has a settings row (the defaults for a missing one come from Rock's settings).
/// </summary>
public class CatalogOptionsTests
{
    private static readonly CampusName[] Campuses =
    {
        new CampusName( 1, "Blankenbaker", "BB" ),
        new CampusName( 6, "La Grange", "LA" )
    };

    private sealed record Camp( int TemplateId, string TemplateName, int TemplateOrder, bool TemplateVisible, bool WaitList,
        int Id, string Name, GradeBand Bands, int Order = 0, bool Visible = true, int? LinkedCampusId = null, int? Max = null, int Registered = 0 );

    /// <summary>A season in the order the database gives it: by template name, then instance name.</summary>
    private static readonly Camp[] Season =
    {
        new Camp( 1, "2026 | 3RD-5TH | CAMPER | BB", 2, true, true, 10, "2026 | 3RD-5TH | CAMPER | BLANKENBAKER", GradeBand.Elementary, Max: 3, Registered: 3 ),
        new Camp( 1, "2026 | 3RD-5TH | CAMPER | BB", 2, true, true, 11, "2026 | 3RD-5TH | CAMPER | BLANKENBAKER WEEK 2", GradeBand.Elementary, Order: -1, Max: 10, Registered: 6 ),
        new Camp( 1, "2026 | 3RD-5TH | CAMPER | BB", 2, true, true, 12, "2026 | 3RD-5TH | CAMPER | HIDDEN", GradeBand.Elementary, Visible: false ),
        new Camp( 2, "2026 | 3RD-5TH | CAMPER | LA", 2, true, false, 20, "2026 | 3RD-5TH | CAMPER | LA GRANGE", GradeBand.Elementary, Max: 2, Registered: 2 ),
        new Camp( 3, "2026 | 3RD-5TH | LEADER | BB", 2, true, false, 30, "2026 | 3RD-5TH | LEADER | BLANKENBAKER", GradeBand.Adults ),
        new Camp( 4, "2026 | HIGH SCHOOL CAMP | STUDENT UNDER 18 | ALL", 1, true, false, 40, "2026 | HIGH SCHOOL CAMP | STUDENT UNDER 18 | BLANKENBAKER", GradeBand.HighSchool, LinkedCampusId: 6 ),
        new Camp( 4, "2026 | HIGH SCHOOL CAMP | STUDENT UNDER 18 | ALL", 1, true, false, 41, "2026 | HIGH SCHOOL CAMP | STUDENT UNDER 18 | LA GRANGE", GradeBand.HighSchool ),
        new Camp( 5, "2026 | MIDDLE SCHOOL CAMP | STUDENT | BB", 0, false, true, 50, "2026 | MIDDLE SCHOOL CAMP | STUDENT | BLANKENBAKER", GradeBand.MiddleSchool ),
        new Camp( 6, "2026 | MIDDLE SCHOOL CAMP | STUDENT | LA", 0, true, true, 60, "2026 | MIDDLE SCHOOL CAMP | STUDENT | LA GRANGE", GradeBand.MiddleSchool, Max: 5, Registered: 4 )
    };

    /// <summary>The viewer has one child in the cart for week 2.</summary>
    private static Cart ViewerCart() => new Cart { LineItems = new List<CartLineItem> { new CartLineItem { RegistrationInstanceId = 11 } } };

    private static InstanceSetting SettingOf( Camp c ) =>
        new InstanceSetting { RegistrationInstanceId = c.Id, IsVisible = c.Visible, EligibleGradeBands = c.Bands, Order = c.Order };

    private static TemplateSetting TemplateSettingOf( Camp c ) =>
        new TemplateSetting { RegistrationTemplateId = c.TemplateId, IsVisible = c.TemplateVisible, Order = c.TemplateOrder };

    private static SeatCounts Seats( Camp c ) => new SeatCounts( c.Max, c.Registered, 0, false, 0 );

    /// <summary>
    /// What the catalog makes of the season: each instance with its template record, as its read
    /// loads them, before it is arranged.
    /// </summary>
    private static List<CatalogService.CatalogTemplate> FullCatalog( Cart? viewerCart ) =>
        Season.GroupBy( c => c.TemplateId ).Select( g =>
        {
            var template = new RegistrationTemplate { Id = g.Key, Name = g.First().TemplateName, WaitListEnabled = g.First().WaitList };
            return new CatalogService.CatalogTemplate
            {
                Template = template,
                Setting = TemplateSettingOf( g.First() ),
                Instances = g.Select( c => CatalogService.ShownInstance(
                    new RegistrationInstance { Id = c.Id, Name = c.Name, RegistrationTemplateId = g.Key, RegistrationTemplate = template, MaxAttendees = c.Max },
                    SettingOf( c ), c.LinkedCampusId, Seats( c ), viewerCart ) ).ToList()
            };
        } ).ToList();

    /// <summary>
    /// What the lighter read makes of the season: each instance with its template's name and
    /// wait-list setting beside it, and no template record.
    /// </summary>
    private static List<CatalogService.CatalogOption> LightOptions( Cart? viewerCart ) =>
        CatalogService.Options(
            Season.Select( c => new CatalogService.OptionRow
            {
                Instance = new RegistrationInstance { Id = c.Id, Name = c.Name, RegistrationTemplateId = c.TemplateId, MaxAttendees = c.Max },
                TemplateName = c.TemplateName,
                WaitListEnabled = c.WaitList
            } ),
            Season.GroupBy( c => c.TemplateId ).ToDictionary( g => g.Key, g => TemplateSettingOf( g.First() ) ),
            Season.ToDictionary( c => c.Id, SettingOf ),
            Season.Where( c => c.LinkedCampusId.HasValue ).ToDictionary( c => c.Id, c => c.LinkedCampusId ),
            Season.ToDictionary( c => c.Id, Seats ),
            viewerCart! );

    private static (int, string, int, string, int?, GradeBand, int?, bool, bool) Flat( CatalogService.CatalogOption o ) =>
        (o.TemplateId, o.TemplateName, o.InstanceId, o.InstanceName, o.CampusId, o.Bands, o.SpotsRemaining, o.IsFull, o.WaitListEnabled);

    private static (string, int, GradeBand, int?, int?, string, bool) Flat( CampChoice c ) =>
        (c.CampKey, c.InstanceId, c.Bands, c.MinAge, c.MaxAge, string.Join( ",", c.CampusIds ), c.CanRegister);

    [Fact]
    public void Shoppers_SeeTemplatesAndInstancesInTheirOrder_WithoutTheHiddenOnes()
    {
        var shown = CatalogService.Arrange( FullCatalog( null ), includeHidden: false );

        Assert.Equal( new[] { 6, 4, 1, 2, 3 }, shown.Select( t => t.Template.Id ) );
        Assert.Equal( new[] { 60, 40, 41, 11, 10, 20, 30 }, shown.SelectMany( t => t.Instances ).Select( i => i.Instance.Id ) );
    }

    [Fact]
    public void Staff_SeeTheHiddenOnesToo()
    {
        var all = CatalogService.Arrange( FullCatalog( null ), includeHidden: true );

        Assert.Equal( new[] { 5, 6, 4, 1, 2, 3 }, all.Select( t => t.Template.Id ) );
        Assert.Equal( new[] { 11, 10, 12 }, all.Single( t => t.Template.Id == 1 ).Instances.Select( i => i.Instance.Id ) );
    }

    [Theory]
    [InlineData( false )]
    [InlineData( true )]
    public void LighterRead_GivesTheCatalogsOptions_InItsOrder( bool withCart )
    {
        var cart = withCart ? ViewerCart() : null;
        var catalog = CatalogService.Arrange( FullCatalog( cart ), includeHidden: false );

        // What the family panel read from the full catalog before it had a lighter read.
        var fromCatalog = catalog.SelectMany( t => t.Instances.Select( i =>
            (t.Template.Id, t.Template.Name, i.Instance.Id, i.Instance.Name, i.CampusId, i.Bands, i.SpotsRemaining, i.IsFull, i.WaitListEnabled) ) ).ToList();

        Assert.Equal( fromCatalog, LightOptions( cart ).Select( Flat ).ToList() );
        Assert.Equal( fromCatalog, CatalogService.Options( catalog ).Select( Flat ).ToList() );
        Assert.Equal( new[] { 60, 40, 41, 11, 10, 20, 30 }, fromCatalog.Select( o => o.Item3 ) );
    }

    [Fact]
    public void SeatsLeft_AreLessTheViewersOwnCampers()
    {
        Assert.Equal( 4, LightOptions( null ).Single( o => o.InstanceId == 11 ).SpotsRemaining );
        Assert.Equal( 3, LightOptions( ViewerCart() ).Single( o => o.InstanceId == 11 ).SpotsRemaining );
        Assert.Equal( 1, LightOptions( ViewerCart() ).Single( o => o.InstanceId == 60 ).SpotsRemaining );
        Assert.Null( LightOptions( ViewerCart() ).Single( o => o.InstanceId == 41 ).SpotsRemaining );
    }

    [Theory]
    [InlineData( GradeBand.Elementary, 9, 1 )]
    [InlineData( GradeBand.Elementary, 9, 6 )]
    [InlineData( GradeBand.Elementary, 9, null )]
    [InlineData( GradeBand.MiddleSchool, 12, 1 )]
    [InlineData( GradeBand.MiddleSchool, 12, 6 )]
    [InlineData( GradeBand.HighSchool, 16, 1 )]
    [InlineData( GradeBand.HighSchool, 16, 6 )]
    [InlineData( GradeBand.HighSchool, 18, 6 )]
    [InlineData( GradeBand.Adults, 40, 1 )]
    [InlineData( GradeBand.None, 7, 1 )]
    public void FamilyMember_IsOfferedTheSameCamps_FromTheLighterReadAsFromTheCatalog( GradeBand band, int age, int? campusId )
    {
        var cart = ViewerCart();
        var campusIds = campusId.HasValue ? new[] { campusId.Value } : new int[0];

        // The panel's choices as it built them from the full catalog.
        var before = new List<CampChoice>();
        foreach ( var template in CatalogService.Arrange( FullCatalog( cart ), includeHidden: false ) )
        {
            foreach ( var i in template.Instances )
            {
                var name = CampNames.Parse( template.Template.Name, i.Instance.Name, Campuses );
                if ( name == null || name.IsServing )
                {
                    continue;
                }

                var campuses = i.CampusId.HasValue ? new List<int> { i.CampusId.Value } : name.CampusIds.ToList();
                before.Add( new CampChoice( name.CampKey, i.Instance.Id, i.Bands, name.MinAge, name.MaxAge, campuses, !i.IsFull || i.WaitListEnabled ) );
            }
        }

        // And as it builds them from the lighter read.
        var after = new List<CampChoice>();
        foreach ( var option in LightOptions( cart ) )
        {
            var name = CampNames.Parse( option.TemplateName, option.InstanceName, Campuses );
            if ( name != null && !name.IsServing )
            {
                after.Add( FamilyOverview.Choice( option, name ) );
            }
        }

        Assert.NotEmpty( before );
        Assert.Equal( before.Select( Flat ), after.Select( Flat ) );
        Assert.Equal(
            FamilyCamps.Suggest( before, band, age, campusIds ).Select( s => (s.CampKey, s.Option?.InstanceId, s.CampusId) ),
            FamilyCamps.Suggest( after, band, age, campusIds ).Select( s => (s.CampKey, s.Option?.InstanceId, s.CampusId) ) );
    }

    [Fact]
    public void FullOption_CanStillBeChosen_OnlyWithAWaitList()
    {
        var options = LightOptions( null );
        bool CanRegister( int instanceId )
        {
            var option = options.Single( o => o.InstanceId == instanceId );
            return FamilyOverview.Choice( option, CampNames.Parse( option.TemplateName, option.InstanceName, Campuses )! ).CanRegister;
        }

        Assert.True( CanRegister( 10 ) );  // full, wait list
        Assert.False( CanRegister( 20 ) ); // full, no wait list
        Assert.True( CanRegister( 11 ) );  // seats left
    }

    [Fact]
    public void Option_TakesItsCalendarEventsCampus_OverItsNames()
    {
        var options = LightOptions( null );
        List<int> CampusIds( int instanceId )
        {
            var option = options.Single( o => o.InstanceId == instanceId );
            return FamilyOverview.Choice( option, CampNames.Parse( option.TemplateName, option.InstanceName, Campuses )! ).CampusIds.ToList();
        }

        Assert.Equal( new[] { 6 }, CampusIds( 40 ) );
        Assert.Equal( new[] { 6 }, CampusIds( 41 ) );
        Assert.Equal( new[] { 1 }, CampusIds( 10 ) );
    }
}
