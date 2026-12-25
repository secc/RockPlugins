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
/// (<see cref="CatalogService.GetOptions"/>). These hold that list to the catalog: the same
/// options in the same order, and the same camps offered to a family member from either.
/// </summary>
public class CatalogOptionsTests
{
    private static readonly CampusName[] Campuses =
    {
        new CampusName( 1, "Blankenbaker", "BB" ),
        new CampusName( 6, "La Grange", "LA" )
    };

    private static CatalogService.CatalogInstance Instance( int id, string name, GradeBand bands, int order = 0, bool visible = true, int? campusId = null, int? spots = null ) =>
        new CatalogService.CatalogInstance
        {
            Instance = new RegistrationInstance { Id = id, Name = name },
            Setting = new InstanceSetting { RegistrationInstanceId = id, IsVisible = visible, EligibleGradeBands = bands, Order = order },
            CampusId = campusId,
            SpotsRemaining = spots
        };

    private static CatalogService.CatalogTemplate Template( int id, string name, int order, bool visible, bool waitList, params CatalogService.CatalogInstance[] instances )
    {
        var template = new RegistrationTemplate { Id = id, Name = name, WaitListEnabled = waitList };
        foreach ( var instance in instances )
        {
            instance.Instance.RegistrationTemplateId = id;
            instance.Instance.RegistrationTemplate = template;
        }

        return new CatalogService.CatalogTemplate
        {
            Template = template,
            Setting = new TemplateSetting { RegistrationTemplateId = id, IsVisible = visible, Order = order },
            Instances = instances.ToList()
        };
    }

    /// <summary>A season as the database gives it: by template name then instance name, hidden ones included.</summary>
    private static List<CatalogService.CatalogTemplate> Season() => new List<CatalogService.CatalogTemplate>
    {
        Template( 1, "2026 | 3RD-5TH | CAMPER | BB", order: 2, visible: true, waitList: true,
            Instance( 10, "2026 | 3RD-5TH | CAMPER | BLANKENBAKER", GradeBand.Elementary, spots: 0 ),
            Instance( 11, "2026 | 3RD-5TH | CAMPER | BLANKENBAKER WEEK 2", GradeBand.Elementary, order: -1, spots: 4 ),
            Instance( 12, "2026 | 3RD-5TH | CAMPER | HIDDEN", GradeBand.Elementary, visible: false ) ),
        Template( 2, "2026 | 3RD-5TH | CAMPER | LA", order: 2, visible: true, waitList: false,
            Instance( 20, "2026 | 3RD-5TH | CAMPER | LA GRANGE", GradeBand.Elementary, spots: 0 ) ),
        Template( 3, "2026 | 3RD-5TH | LEADER | BB", order: 2, visible: true, waitList: false,
            Instance( 30, "2026 | 3RD-5TH | LEADER | BLANKENBAKER", GradeBand.Adults ) ),
        Template( 4, "2026 | HIGH SCHOOL CAMP | STUDENT UNDER 18 | ALL", order: 1, visible: true, waitList: false,
            Instance( 41, "2026 | HIGH SCHOOL CAMP | STUDENT UNDER 18 | LA GRANGE", GradeBand.HighSchool ),
            Instance( 40, "2026 | HIGH SCHOOL CAMP | STUDENT UNDER 18 | BLANKENBAKER", GradeBand.HighSchool, campusId: 6 ) ),
        Template( 5, "2026 | MIDDLE SCHOOL CAMP | STUDENT | BB", order: 0, visible: false, waitList: true,
            Instance( 50, "2026 | MIDDLE SCHOOL CAMP | STUDENT | BLANKENBAKER", GradeBand.MiddleSchool ) ),
        Template( 6, "2026 | MIDDLE SCHOOL CAMP | STUDENT | LA", order: 0, visible: true, waitList: true,
            Instance( 60, "2026 | MIDDLE SCHOOL CAMP | STUDENT | LA GRANGE", GradeBand.MiddleSchool, spots: 1 ) )
    };

    [Fact]
    public void Shoppers_SeeTemplatesAndInstancesInTheirOrder_WithoutTheHiddenOnes()
    {
        var shown = CatalogService.Arrange( Season(), includeHidden: false );

        Assert.Equal( new[] { 6, 4, 1, 2, 3 }, shown.Select( t => t.Template.Id ) );
        Assert.Equal( new[] { 60, 40, 41, 11, 10, 20, 30 }, shown.SelectMany( t => t.Instances ).Select( i => i.Instance.Id ) );
    }

    [Fact]
    public void Staff_SeeTheHiddenOnesToo()
    {
        var all = CatalogService.Arrange( Season(), includeHidden: true );

        Assert.Equal( new[] { 5, 6, 4, 1, 2, 3 }, all.Select( t => t.Template.Id ) );
        Assert.Equal( new[] { 11, 10, 12 }, all.Single( t => t.Template.Id == 1 ).Instances.Select( i => i.Instance.Id ) );
    }

    [Fact]
    public void Options_AreTheCatalogsInstances_FieldForField()
    {
        var catalog = CatalogService.Arrange( Season(), includeHidden: false );

        // What the family panel read from the full catalog before it had a lighter read.
        var fromCatalog = catalog.SelectMany( t => t.Instances.Select( i =>
            (t.Template.Id, t.Template.Name, InstanceId: i.Instance.Id, InstanceName: i.Instance.Name, i.CampusId, i.Bands, i.SpotsRemaining, i.IsFull, i.WaitListEnabled) ) ).ToList();
        var fromOptions = CatalogService.Options( catalog ).Select( o =>
            (o.TemplateId, o.TemplateName, o.InstanceId, o.InstanceName, o.CampusId, o.Bands, o.SpotsRemaining, o.IsFull, o.WaitListEnabled) ).ToList();

        Assert.Equal( fromCatalog, fromOptions );
        Assert.Equal( 7, fromOptions.Count );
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
    public void FamilyMember_IsOfferedTheSameCamps_FromTheOptionsAsFromTheCatalog( GradeBand band, int age, int? campusId )
    {
        var catalog = CatalogService.Arrange( Season(), includeHidden: false );
        var campusIds = campusId.HasValue ? new[] { campusId.Value } : new int[0];

        // The panel's choices as it built them from the full catalog.
        var before = new List<CampChoice>();
        foreach ( var template in catalog )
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

        // And as it builds them from the options.
        var after = new List<CampChoice>();
        foreach ( var option in CatalogService.Options( catalog ) )
        {
            var name = CampNames.Parse( option.TemplateName, option.InstanceName, Campuses );
            if ( name != null && !name.IsServing )
            {
                after.Add( FamilyOverview.Choice( option, name ) );
            }
        }

        Assert.Equal( before.Select( Flat ), after.Select( Flat ) );
        Assert.Equal(
            FamilyCamps.Suggest( before, band, age, campusIds ).Select( s => (s.CampKey, s.Option?.InstanceId, s.CampusId) ),
            FamilyCamps.Suggest( after, band, age, campusIds ).Select( s => (s.CampKey, s.Option?.InstanceId, s.CampusId) ) );
    }

    [Fact]
    public void FullOption_CanStillBeChosen_OnlyWithAWaitList()
    {
        var options = CatalogService.Options( CatalogService.Arrange( Season(), includeHidden: false ) );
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
        var options = CatalogService.Options( CatalogService.Arrange( Season(), includeHidden: false ) );
        List<int> CampusIds( int instanceId )
        {
            var option = options.Single( o => o.InstanceId == instanceId );
            return FamilyOverview.Choice( option, CampNames.Parse( option.TemplateName, option.InstanceName, Campuses )! ).CampusIds.ToList();
        }

        Assert.Equal( new[] { 6 }, CampusIds( 40 ) );
        Assert.Equal( new[] { 6 }, CampusIds( 41 ) );
        Assert.Equal( new[] { 1 }, CampusIds( 10 ) );
    }

    private static (string, int, GradeBand, int?, int?, string, bool) Flat( CampChoice c ) =>
        (c.CampKey, c.InstanceId, c.Bands, c.MinAge, c.MaxAge, string.Join( ",", c.CampusIds ), c.CanRegister);
}
