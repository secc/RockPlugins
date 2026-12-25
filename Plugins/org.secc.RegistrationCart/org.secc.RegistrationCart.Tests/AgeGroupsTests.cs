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
using org.secc.RegistrationCart.Domain;
using Xunit;

namespace org.secc.RegistrationCart.Tests;

/// <summary>
/// Tests for <see cref="AgeGroups"/>: the child or adult label beside each family member
/// where the family picks who is going.
/// </summary>
public class AgeGroupsTests
{
    [Theory]
    [InlineData( 0 )]
    [InlineData( 9 )]
    [InlineData( 17 )]
    public void Under_18_is_a_child( int age ) =>
        Assert.Equal( AgeGroup.Child, AgeGroups.Classify( false, age, isRockChild: null, gradeOffset: null ) );

    [Theory]
    [InlineData( 18 )]
    [InlineData( 19 )]
    [InlineData( 64 )]
    public void Eighteen_and_over_is_an_adult( int age ) =>
        Assert.Equal( AgeGroup.Adult, AgeGroups.Classify( false, age, isRockChild: null, gradeOffset: null ) );

    [Fact]
    public void Age_wins_over_Rocks_classification_and_the_grade()
    {
        // Rock calls anyone with an adult role in any family an adult, whatever their age.
        Assert.Equal( AgeGroup.Child, AgeGroups.Classify( false, 16, isRockChild: false, gradeOffset: 2 ) );
        // An 18-year-old senior still has a grade, and Rock's classification can lag a birthday.
        Assert.Equal( AgeGroup.Adult, AgeGroups.Classify( false, 18, isRockChild: true, gradeOffset: 0 ) );
    }

    [Theory]
    [InlineData( 25 )]
    [InlineData( null )]
    public void Locked_as_a_child_in_Rock_is_a_child_whatever_the_age( int? age ) =>
        Assert.Equal( AgeGroup.Child, AgeGroups.Classify( isLockedAsChild: true, age, isRockChild: false, gradeOffset: null ) );

    [Fact]
    public void Without_a_birth_date_Rocks_classification_decides()
    {
        Assert.Equal( AgeGroup.Child, AgeGroups.Classify( false, null, isRockChild: true, gradeOffset: null ) );
        Assert.Equal( AgeGroup.Adult, AgeGroups.Classify( false, null, isRockChild: false, gradeOffset: null ) );
        // ... over the grade too: a parent whose record still carries a grade stays an adult.
        Assert.Equal( AgeGroup.Adult, AgeGroups.Classify( false, null, isRockChild: false, gradeOffset: 5 ) );
    }

    [Theory]
    [InlineData( 0 )]    // 12th grade
    [InlineData( 12 )]   // Kindergarten
    [InlineData( 13 )]   // before kindergarten
    public void With_neither_a_grade_not_yet_graduated_makes_a_child( int gradeOffset ) =>
        Assert.Equal( AgeGroup.Child, AgeGroups.Classify( false, null, isRockChild: null, gradeOffset: gradeOffset ) );

    [Theory]
    [InlineData( null )]
    [InlineData( -1 )]   // graduated
    public void With_nothing_on_file_the_person_is_an_adult( int? gradeOffset ) =>
        Assert.Equal( AgeGroup.Adult, AgeGroups.Classify( false, null, isRockChild: null, gradeOffset: gradeOffset ) );

    [Fact]
    public void The_child_label_is_the_setting_and_falls_back_to_Child()
    {
        Assert.Equal( "Minor", AgeGroups.Label( AgeGroup.Child, " Minor " ) );
        Assert.Equal( "Child", AgeGroups.Label( AgeGroup.Child, null ) );
        Assert.Equal( "Child", AgeGroups.Label( AgeGroup.Child, "  " ) );
    }

    [Fact]
    public void Adults_are_always_Adult() =>
        Assert.Equal( "Adult", AgeGroups.Label( AgeGroup.Adult, "Minor" ) );
}
