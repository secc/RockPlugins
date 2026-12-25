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
using System.Linq;
using org.secc.RegistrationCart.Domain;
using Xunit;

namespace org.secc.RegistrationCart.Tests;

/// <summary>
/// Which camp the cart offers each remaining family member (<see cref="FamilyCamps"/>), and the
/// list of people a family chose together (<see cref="RegistrationQueue"/>).
/// </summary>
public class FamilyCampsTests
{
    private const string Kids = "2026|3RD-5TH|camper";
    private const string HighSchool = "2026|HIGH SCHOOL CAMP|camper";

    private static CampChoice Option( string camp, int instanceId, GradeBand bands, int[]? campusIds = null, int? minAge = null, int? maxAge = null, bool canRegister = true ) =>
        new CampChoice( camp, instanceId, bands, minAge, maxAge, campusIds ?? Array.Empty<int>(), canRegister );

    private static readonly CampChoice[] Options =
    {
        Option( Kids, 10, GradeBand.Elementary, new[] { 1 } ),
        Option( Kids, 11, GradeBand.Elementary, new[] { 2 } ),
        Option( HighSchool, 20, GradeBand.HighSchool, new[] { 1 }, maxAge: 17 ),
        Option( HighSchool, 21, GradeBand.HighSchool, new[] { 1 }, minAge: 18 ),
        Option( HighSchool, 22, GradeBand.HighSchool, new[] { 2 }, maxAge: 17 )
    };

    [Fact]
    public void Sibling_GetsTheirOwnCamp_AtTheFamilysCampus()
    {
        var suggestion = Assert.Single( FamilyCamps.Suggest( Options, GradeBand.Elementary, 9, new[] { 1 } ) );
        Assert.Equal( Kids, suggestion.CampKey );
        Assert.Equal( 10, suggestion.Option!.InstanceId );
    }

    [Fact]
    public void AgeRange_PicksTheOptionForTheirAge()
    {
        Assert.Equal( 20, Assert.Single( FamilyCamps.Suggest( Options, GradeBand.HighSchool, 16, new[] { 1 } ) ).Option!.InstanceId );
        Assert.Equal( 21, Assert.Single( FamilyCamps.Suggest( Options, GradeBand.HighSchool, 18, new[] { 1 } ) ).Option!.InstanceId );
    }

    [Fact]
    public void NoAgeOnFile_LeavesTheChoiceToTheFamily_AtTheirCampus()
    {
        // Both age options fit someone whose age isn't known, as on the catalog page.
        var suggestion = Assert.Single( FamilyCamps.Suggest( Options, GradeBand.HighSchool, null, new[] { 1 } ) );
        Assert.Null( suggestion.Option );
        Assert.Equal( 1, suggestion.CampusId );
    }

    [Fact]
    public void NoGradeOnFile_GetsNothing()
    {
        Assert.Empty( FamilyCamps.Suggest( Options, GradeBand.None, 9, new[] { 1 } ) );
    }

    [Fact]
    public void Adult_GetsNothing_FromStudentCamps()
    {
        Assert.Empty( FamilyCamps.Suggest( Options, GradeBand.Adults, 40, new[] { 1 } ) );
    }

    [Fact]
    public void CampNotAtTheFamilysCampus_LinksToTheCampPage_WithNoCampus()
    {
        var suggestion = Assert.Single( FamilyCamps.Suggest( Options, GradeBand.Elementary, 9, new[] { 3 } ) );
        Assert.Null( suggestion.Option );
        Assert.Null( suggestion.CampusId );
    }

    [Fact]
    public void NoCampusKnown_SeveralCampuses_LeavesTheChoiceToTheFamily()
    {
        var suggestion = Assert.Single( FamilyCamps.Suggest( Options, GradeBand.Elementary, 9, Array.Empty<int>() ) );
        Assert.Null( suggestion.Option );
        Assert.Null( suggestion.CampusId );
    }

    [Fact]
    public void NoCampusKnown_OneOption_LinksStraightToIt()
    {
        var options = new[] { Option( Kids, 10, GradeBand.Elementary, new[] { 2 } ) };
        Assert.Equal( 10, Assert.Single( FamilyCamps.Suggest( options, GradeBand.Elementary, 9, Array.Empty<int>() ) ).Option!.InstanceId );
    }

    [Fact]
    public void OptionForEveryCampus_CountsAtAnyCampus()
    {
        var options = new[] { Option( Kids, 10, GradeBand.Elementary ) };
        Assert.Equal( 10, Assert.Single( FamilyCamps.Suggest( options, GradeBand.Elementary, 9, new[] { 3 } ) ).Option!.InstanceId );
    }

    [Fact]
    public void SeveralCampusesInTheCart_LeaveTheCampusToTheFamily()
    {
        var suggestion = Assert.Single( FamilyCamps.Suggest( Options, GradeBand.Elementary, 9, new[] { 1, 2 } ) );
        Assert.Null( suggestion.Option );
        Assert.Null( suggestion.CampusId );
    }

    [Fact]
    public void FullOptionWithNoWaitList_IsNotOffered()
    {
        var options = new[]
        {
            Option( Kids, 10, GradeBand.Elementary, new[] { 1 }, canRegister: false ),
            Option( Kids, 11, GradeBand.Elementary, new[] { 2 } )
        };

        // Their campus is full, so the camp's page shows where it is still open.
        var suggestion = Assert.Single( FamilyCamps.Suggest( options, GradeBand.Elementary, 9, new[] { 1 } ) );
        Assert.Null( suggestion.Option );
        Assert.Empty( FamilyCamps.Suggest( options.Take( 1 ), GradeBand.Elementary, 9, new[] { 1 } ) );
    }

    [Fact]
    public void OptionListedOncePerCampus_IsOneOption()
    {
        // "SL/BT": one registration for two campuses.
        var options = new[] { Option( Kids, 10, GradeBand.Elementary, new[] { 1, 2 } ) };
        Assert.Equal( 10, Assert.Single( FamilyCamps.Suggest( options, GradeBand.Elementary, 9, new[] { 1, 2 } ) ).Option!.InstanceId );
    }

    [Fact]
    public void EachCampTheyQualifyFor_IsSuggested_InOrder()
    {
        var options = new[]
        {
            Option( Kids, 10, GradeBand.Elementary, new[] { 1 } ),
            Option( "2026|DAY CAMP|camper", 30, GradeBand.Elementary | GradeBand.MiddleSchool, new[] { 1 } )
        };

        Assert.Equal( new[] { Kids, "2026|DAY CAMP|camper" }, FamilyCamps.Suggest( options, GradeBand.Elementary, 9, new[] { 1 } ).Select( s => s.CampKey ) );
    }

    [Theory]
    // On the catalog now: counts, camp or not.
    [InlineData( true, "2026", true )]
    [InlineData( true, "", true )]
    [InlineData( true, null, true )]
    // A camp of a season on offer whose own window has closed: the child is still going.
    [InlineData( false, "2026", true )]
    [InlineData( false, "2027", true )]
    // Last season's camp, and a closed registration that isn't a camp.
    [InlineData( false, "2025", false )]
    [InlineData( false, "", false )]
    [InlineData( false, null, false )]
    public void EarlierRegistration_CountsWhileItsSeasonIsOnOffer( bool templateIsOpen, string? year, bool expected )
    {
        Assert.Equal( expected, FamilyCamps.IsCurrent( templateIsOpen, year, new[] { "2026", "2027" } ) );
    }

    [Fact]
    public void EarlierRegistration_WithNoSeasonOnOffer_CountsOnlyOnTheCatalog()
    {
        Assert.False( FamilyCamps.IsCurrent( false, "2026", new string[0] ) );
        Assert.True( FamilyCamps.IsCurrent( true, "2026", new string[0] ) );
    }

    [Theory]
    [InlineData( "12.345,13.346", "12.345,13.346" )]
    [InlineData( " 12.345 , 13.346 ", "12.345,13.346" )]
    [InlineData( "12.345,12.345", "12.345" )]
    [InlineData( "12.345,x.1,7,1.2.3,-4.5,0.9,13.0", "12.345" )]
    [InlineData( "", "" )]
    [InlineData( null, "" )]
    [InlineData( "https://example.com/?a=1.2", "" )]
    public void Queue_KeepsOnlyWellFormedEntries( string? text, string expected )
    {
        Assert.Equal( expected, RegistrationQueue.Format( RegistrationQueue.Parse( text ) ) );
    }

    [Fact]
    public void Queue_IsCapped()
    {
        var text = string.Join( ",", Enumerable.Range( 1, 50 ).Select( i => $"{i}.{i}" ) );
        Assert.Equal( RegistrationQueue.MaxEntries, RegistrationQueue.Parse( text ).Count );
    }
}
