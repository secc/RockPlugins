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
using org.secc.RegistrationCart.Domain.Entities;
using org.secc.RegistrationCart.Domain.Pricing;
using Xunit;

namespace org.secc.RegistrationCart.Tests;

public class EligibilityServiceTests
{
    private readonly EligibilityService _svc = new();

    [Theory]
    [InlineData(GradeBand.MiddleSchool, GradeBand.MiddleSchool, true)]
    [InlineData(GradeBand.MiddleSchool | GradeBand.HighSchool, GradeBand.HighSchool, true)]
    [InlineData(GradeBand.Elementary, GradeBand.MiddleSchool, false)]
    [InlineData(GradeBand.All, GradeBand.Elementary, true)]
    public void IsVariantEligible_matches_on_band_overlap(GradeBand variantBands, GradeBand registrant, bool expected)
    {
        var variant = new OfferingVariant { EligibleGradeBands = variantBands };
        Assert.Equal(expected, _svc.IsVariantEligible(variant, registrant));
    }

    [Fact]
    public void Registrant_with_no_band_is_never_eligible()
    {
        var variant = new OfferingVariant { EligibleGradeBands = GradeBand.All };
        Assert.False(_svc.IsVariantEligible(variant, GradeBand.None));
    }

    [Fact]
    public void EligibleVariants_filters_offering_to_matching_bands()
    {
        var offering = new Offering
        {
            Variants =
            {
                new OfferingVariant { Name = "Elem", EligibleGradeBands = GradeBand.Elementary },
                new OfferingVariant { Name = "Mid", EligibleGradeBands = GradeBand.MiddleSchool },
                new OfferingVariant { Name = "High", EligibleGradeBands = GradeBand.HighSchool },
            }
        };

        var result = _svc.EligibleVariants(offering, GradeBand.MiddleSchool).ToList();

        Assert.Single(result);
        Assert.Equal("Mid", result[0].Name);
    }

    // Grades move up on June 1 (Rock's Grade Transition Date at SECC). In the 2026-27 school
    // year the class of 2027 is in 12th grade, 2031 in 8th, 2034 in 5th, 2037 in 2nd.
    private static readonly GradeTransition June1 = new( 6, 1 );
    private static readonly DateTime Registering = new( 2027, 2, 1 );
    private static readonly DateTime Camp = new( 2027, 7, 12 );

    private static CamperFacts Student( int graduationYear, DateTime? birthDate = null, bool isChild = true ) => new( graduationYear, birthDate, isChild );
    private static readonly CamperFacts Parent = new( null, new DateTime( 1985, 4, 2 ), IsChild: false );

    [Theory]
    [InlineData( 2027, 5, 31, 2027 )]
    [InlineData( 2027, 6, 1, 2027 )]   // the transition day still belongs to the year that is ending, as in Rock
    [InlineData( 2027, 6, 2, 2028 )]
    [InlineData( 2027, 12, 31, 2028 )]
    public void GraduationYearOn_turns_over_the_day_after_the_transition( int year, int month, int day, int expected ) =>
        Assert.Equal( expected, June1.GraduationYearOn( new DateTime( year, month, day ) ) );

    [Theory]
    [InlineData( 2027, 5, 31, 2027 )]
    [InlineData( 2027, 6, 1, 2028 )]   // for a dated event the transition day is already the new school year
    [InlineData( 2027, 6, 2, 2028 )]
    public void GraduationYearOn_can_count_the_transition_day_as_moved_up( int year, int month, int day, int expected ) =>
        Assert.Equal( expected, ( June1 with { MovesUpOnTheDay = true } ).GraduationYearOn( new DateTime( year, month, day ) ) );

    [Fact]
    public void GraduationYearOn_survives_a_leap_day_transition() =>
        Assert.Equal( 2028, new GradeTransition( 2, 29 ).GraduationYearOn( new DateTime( 2027, 3, 1 ) ) );

    [Theory]
    [InlineData( 2034, GradeBand.Elementary, GradeBand.MiddleSchool )]   // 5th grader, going into 6th
    [InlineData( 2031, GradeBand.MiddleSchool, GradeBand.HighSchool )]   // 8th grader, going into 9th
    [InlineData( 2037, GradeBand.Elementary, GradeBand.Elementary )]     // 2nd grader, going into 3rd
    [InlineData( 2040, GradeBand.None, GradeBand.Elementary )]           // not in school yet, going into Kindergarten
    public void BandOn_is_the_grade_a_student_will_be_in_that_day( int graduationYear, GradeBand whenRegistering, GradeBand atCamp )
    {
        Assert.Equal( whenRegistering, EligibilityService.BandOn( Student( graduationYear ), Registering, June1 ) );
        Assert.Equal( atCamp, EligibilityService.BandOn( Student( graduationYear ), Camp, June1 ) );
    }

    [Fact]
    public void BandOn_keeps_the_graduating_class_in_high_school_for_the_rest_of_the_year()
    {
        var senior = Student( 2027, isChild: false );
        Assert.Equal( GradeBand.HighSchool, EligibilityService.BandOn( senior, Registering, June1 ) );
        Assert.Equal( GradeBand.HighSchool, EligibilityService.BandOn( senior, Camp, June1 ) );
        Assert.Equal( GradeBand.HighSchool, EligibilityService.BandOn( senior, new DateTime( 2027, 12, 31 ), June1 ) );
        Assert.Equal( GradeBand.Adults, EligibilityService.BandOn( senior, new DateTime( 2028, 1, 1 ), June1 ) );
        // Last year's class is out of school.
        Assert.Equal( GradeBand.Adults, EligibilityService.BandOn( Student( 2026, isChild: false ), Camp, June1 ) );
    }

    [Fact]
    public void BandOn_never_makes_a_student_of_someone_with_no_grade()
    {
        Assert.Equal( GradeBand.Adults, EligibilityService.BandOn( Parent, Camp, June1 ) );
        Assert.Equal( GradeBand.None, EligibilityService.BandOn( new CamperFacts( null, new DateTime( 2015, 1, 1 ), IsChild: true ), Camp, June1 ) );
    }

    [Fact]
    public void BandOn_takes_child_or_adult_from_the_birth_date_when_there_is_one()
    {
        // A 15-year-old Rock classifies as an adult (their own login made them an adult in a
        // family of their own) is still a child: no grade on file, so no band, never Adults.
        var teenWithOwnFamily = new CamperFacts( null, new DateTime( 2012, 3, 9 ), IsChild: false );
        Assert.Equal( GradeBand.None, EligibilityService.BandOn( teenWithOwnFamily, Camp, June1 ) );

        // A child just added to the family: Rock hasn't classified them yet.
        var justAdded = new CamperFacts( null, new DateTime( 2023, 8, 1 ), IsChild: false );
        Assert.Equal( GradeBand.None, EligibilityService.BandOn( justAdded, Camp, June1 ) );

        // 18 by the day, though Rock's classification hasn't caught up.
        var eighteenAtCamp = new CamperFacts( null, new DateTime( 2009, 7, 1 ), IsChild: true );
        Assert.Equal( GradeBand.None, EligibilityService.BandOn( eighteenAtCamp, Registering, June1 ) );
        Assert.Equal( GradeBand.Adults, EligibilityService.BandOn( eighteenAtCamp, Camp, June1 ) );
    }

    [Fact]
    public void BandOn_falls_back_to_Rocks_classification_without_a_birth_date()
    {
        Assert.Equal( GradeBand.None, EligibilityService.BandOn( new CamperFacts( null, null, IsChild: true ), Camp, June1 ) );
        Assert.Equal( GradeBand.Adults, EligibilityService.BandOn( new CamperFacts( null, null, IsChild: false ), Camp, June1 ) );
    }

    [Fact]
    public void BandOn_keeps_someone_staff_locked_as_a_child_a_child()
    {
        var locked = new CamperFacts( null, new DateTime( 1996, 1, 1 ), IsChild: true, IsLockedAsChild: true );
        Assert.Equal( GradeBand.None, EligibilityService.BandOn( locked, Camp, June1 ) );
    }

    [Theory]
    [InlineData( "2009-07-12", 18 )]   // birthday on the day
    [InlineData( "2009-07-13", 17 )]   // the day before the birthday
    [InlineData( "2008-02-29", 19 )]
    public void AgeOn_counts_whole_years_on_the_day( string birthDate, int expected ) =>
        Assert.Equal( expected, EligibilityService.AgeOn( DateTime.Parse( birthDate ), Camp ) );

    [Fact]
    public void AgeOn_is_unknown_without_a_birth_date()
    {
        Assert.Null( EligibilityService.AgeOn( null, Camp ) );
        Assert.Null( EligibilityService.AgeOn( Camp.AddDays( 1 ), Camp ) );
    }

    [Fact]
    public void A_birthday_with_no_year_gives_no_age()
    {
        // Rock's Person.BirthDate for a birthday with month and day only: year 1.
        var april2 = new DateTime( 1, 4, 2 );
        Assert.Null( EligibilityService.AgeOn( april2, Camp ) );

        // A child by Rock's classification stays a child: no grade, so a student option takes
        // them unchecked and an option for adults alone refuses them.
        var child = new CamperFacts( null, april2, IsChild: true );
        Assert.True( EligibilityService.IsChildOn( child, Camp ) );
        Assert.True( _svc.Check( child, new OptionLimits( GradeBand.Elementary, Camp ), June1 ).IsGradeUnknown );
        Assert.Equal( EligibilityProblem.Band, _svc.Check( child, new OptionLimits( GradeBand.Adults, Camp ), June1 ).Problem );

        // And an age limit can't be checked, as with no birth date at all.
        var senior = Student( 2027, april2 );
        var minors = _svc.Check( senior, new OptionLimits( GradeBand.HighSchool, Camp, MaxAge: 17 ), June1 );
        Assert.True( minors.IsEligible );
        Assert.Null( minors.Age );
    }

    [Fact]
    public void JudgedOn_is_the_event_start_date_or_today_once_it_has_started()
    {
        // With an event date, the day registration opens plays no part.
        var opens = new DateTime( 2026, 10, 1 );
        Assert.Equal( new EligibilityDay( Camp, EligibilityBasis.EventStart ), EligibilityService.JudgedOn( Registering, Camp.AddHours( 9 ), opens, June1 ) );
        Assert.Equal( new EligibilityDay( Registering, EligibilityBasis.Today ), EligibilityService.JudgedOn( Registering, new DateTime( 2026, 7, 6 ), opens, June1 ) );
        Assert.Equal( new EligibilityDay( Registering, EligibilityBasis.Today ), EligibilityService.JudgedOn( Registering.AddHours( 9 ), Registering, opens, June1 ) );
    }

    [Theory]
    // Registration opens in the winter for a summer camp: the school year that starts June 2.
    [InlineData( "2027-02-16", "2027-02-20", "2027-06-02", EligibilityBasis.SchoolYear )]
    [InlineData( "2026-11-01", "2026-12-24", "2027-06-02", EligibilityBasis.SchoolYear )]
    // Not open yet: still the school year after the day it opens.
    [InlineData( "2027-02-16", "2026-12-24", "2027-06-02", EligibilityBasis.SchoolYear )]
    // That day has come: today, as for an event that has started.
    [InlineData( "2027-02-16", "2027-06-02", "2027-06-02", EligibilityBasis.Today )]
    [InlineData( "2027-02-16", "2027-06-20", "2027-06-20", EligibilityBasis.Today )]
    // Registration opening around the transition date (June 1). Opening on the day itself still
    // counts as the school year that is ending.
    [InlineData( "2027-05-31", "2027-05-31", "2027-06-02", EligibilityBasis.SchoolYear )]
    [InlineData( "2027-06-01", "2027-06-01", "2027-06-02", EligibilityBasis.SchoolYear )]
    [InlineData( "2027-06-02", "2027-06-02", "2028-06-02", EligibilityBasis.SchoolYear )]
    // A fall or winter retreat with no date: judged a school year late until staff enter its date.
    [InlineData( "2026-10-01", "2026-10-05", "2027-06-02", EligibilityBasis.SchoolYear )]
    public void JudgedOn_without_an_event_date_is_the_start_of_the_school_year_after_registration_opens( string opens, string today, string expected, EligibilityBasis basis )
    {
        var judged = EligibilityService.JudgedOn( DateTime.Parse( today ), null, DateTime.Parse( opens ).AddHours( 8 ), June1 );
        Assert.Equal( new EligibilityDay( DateTime.Parse( expected ), basis ), judged );
    }

    [Fact]
    public void JudgedOn_without_an_event_date_or_an_opening_day_counts_from_today()
    {
        Assert.Equal( new EligibilityDay( new DateTime( 2027, 6, 2 ), EligibilityBasis.SchoolYear ), EligibilityService.JudgedOn( Registering, null, null, June1 ) );
        Assert.Equal( new EligibilityDay( new DateTime( 2028, 6, 2 ), EligibilityBasis.SchoolYear ), EligibilityService.JudgedOn( new DateTime( 2027, 6, 20 ), null, null, June1 ) );
    }

    [Theory]
    [InlineData( "2027-05-31", "2027-06-02" )]
    [InlineData( "2027-06-01", "2027-06-02" )]   // on the transition date: the school year it ends
    [InlineData( "2027-06-02", "2028-06-02" )]
    [InlineData( "2027-12-31", "2028-06-02" )]
    public void NextSchoolYearStart_is_the_day_after_the_first_transition_on_or_after_the_date( string date, string expected ) =>
        Assert.Equal( DateTime.Parse( expected ), June1.NextSchoolYearStart( DateTime.Parse( date ).AddHours( 13 ) ) );

    [Fact]
    public void Check_refuses_an_adult_for_a_students_option()
    {
        var option = new OptionLimits( GradeBand.All, Camp );
        var standing = _svc.Check( Parent, option, June1 );
        Assert.False( standing.IsEligible );
        Assert.Equal( EligibilityProblem.Band, standing.Problem );
        Assert.Equal( GradeBand.Adults, standing.Band );
    }

    [Fact]
    public void Check_lets_adults_into_a_leaders_option()
    {
        var leaders = new OptionLimits( GradeBand.Adults, Camp );
        Assert.True( _svc.Check( Parent, leaders, June1 ).IsEligible );
        Assert.Equal( EligibilityProblem.Band, _svc.Check( Student( 2034 ), leaders, June1 ).Problem );
    }

    [Fact]
    public void Check_goes_by_the_grade_at_camp_not_the_grade_today()
    {
        var middleSchoolCamp = new OptionLimits( GradeBand.MiddleSchool, Camp );
        var fifthGrader = Student( 2034 );
        Assert.True( _svc.Check( fifthGrader, middleSchoolCamp, June1 ).IsEligible );
        Assert.Equal( 6, _svc.Check( fifthGrader, middleSchoolCamp, June1 ).Grade );
        // Judged as of the day they register, the same child is still in elementary school.
        Assert.Equal( EligibilityProblem.Band, _svc.Check( fifthGrader, middleSchoolCamp with { AsOf = Registering }, June1 ).Problem );
        // And an 8th grader has moved on to High School Camp.
        Assert.Equal( EligibilityProblem.Band, _svc.Check( Student( 2031 ), middleSchoolCamp, June1 ).Problem );
    }

    [Theory]
    [InlineData( 2038, false, EligibilityProblem.GradeTooLow )]    // 1st grader, going into 2nd
    [InlineData( 2037, true, EligibilityProblem.None )]            // 2nd grader, going into 3rd
    [InlineData( 2035, true, EligibilityProblem.None )]            // 4th grader, going into 5th
    [InlineData( 2034, false, EligibilityProblem.Band )]           // 5th grader, going into 6th: middle school
    public void Check_holds_campers_to_the_grades_in_the_camp_name( int graduationYear, bool expected, EligibilityProblem problem )
    {
        var thirdToFifth = new OptionLimits( GradeBand.Elementary, Camp, MinGrade: 3, MaxGrade: 5 );
        var standing = _svc.Check( Student( graduationYear ), thirdToFifth, June1 );
        Assert.Equal( expected, standing.IsEligible );
        Assert.Equal( problem, standing.Problem );
    }

    [Fact]
    public void Check_sends_a_rising_third_grader_to_the_older_camp_only()
    {
        var firstToSecond = new OptionLimits( GradeBand.Elementary, Camp, MinGrade: 1, MaxGrade: 2 );
        var thirdToFifth = new OptionLimits( GradeBand.Elementary, Camp, MinGrade: 3, MaxGrade: 5 );
        var secondGrader = Student( 2037 );
        Assert.Equal( EligibilityProblem.GradeTooHigh, _svc.Check( secondGrader, firstToSecond, June1 ).Problem );
        Assert.True( _svc.Check( secondGrader, thirdToFifth, June1 ).IsEligible );
    }

    // Registration for summer camp is open in the winter and spring, while a camper is still in
    // the grade they are leaving. February 16, 2027: a 2nd grader (class of 2037). Grades move
    // up on June 1.
    private static readonly DateTime February16 = new( 2027, 2, 16 );
    private static readonly CamperFacts SecondGrader = Student( 2037 );

    /// <summary>A camp whose registration opened that day, as the cart reads it on <paramref name="today"/> (February 16 unless given).</summary>
    private static OptionLimits KidsCamp( int minGrade, int maxGrade, DateTime? eventStart, DateTime? today = null ) =>
        Dated( new( GradeBand.Elementary, default, MinGrade: minGrade, MaxGrade: maxGrade ), eventStart, today ?? February16 );

    private static OptionLimits Dated( OptionLimits option, DateTime? eventStart, DateTime today )
    {
        var judged = EligibilityService.JudgedOn( today, eventStart, February16, June1 );
        return option with { AsOf = judged.Date, Basis = judged.Basis };
    }

    [Fact]
    public void A_second_grader_registering_in_February_goes_to_the_3rd_5th_camp_that_starts_June_8()
    {
        var june8 = new DateTime( 2027, 6, 8 );

        var thirdToFifth = _svc.Check( SecondGrader, KidsCamp( 3, 5, june8 ), June1 );
        Assert.True( thirdToFifth.IsEligible );
        Assert.Equal( 3, thirdToFifth.Grade );

        Assert.Equal( EligibilityProblem.GradeTooHigh, _svc.Check( SecondGrader, KidsCamp( 1, 2, june8 ), June1 ).Problem );
    }

    [Theory]
    [InlineData( "2027-02-20" )]   // registering in the spring: judged June 2, 2027
    [InlineData( "2027-06-20" )]   // registration still open after grades moved up: judged that day
    public void Without_an_event_date_campers_register_for_the_grade_they_are_going_into( string today )
    {
        var day = DateTime.Parse( today );

        // 2nd grade when registration opened: the 3RD-5TH camp, not the 1ST-2ND one.
        var thirdToFifth = _svc.Check( SecondGrader, KidsCamp( 3, 5, null, day ), June1 );
        Assert.True( thirdToFifth.IsEligible );
        Assert.Equal( 3, thirdToFifth.Grade );
        Assert.Equal( EligibilityProblem.GradeTooHigh, _svc.Check( SecondGrader, KidsCamp( 1, 2, null, day ), June1 ).Problem );

        // "3RD-5TH" takes the children who were in 2nd-4th grade: a 4th grader, not a 5th or a 1st.
        Assert.True( _svc.Check( Student( 2035 ), KidsCamp( 3, 5, null, day ), June1 ).IsEligible );
        Assert.Equal( EligibilityProblem.Band, _svc.Check( Student( 2034 ), KidsCamp( 3, 5, null, day ), June1 ).Problem );
        Assert.Equal( EligibilityProblem.GradeTooLow, _svc.Check( Student( 2038 ), KidsCamp( 3, 5, null, day ), June1 ).Problem );
    }

    [Fact]
    public void Without_an_event_date_a_senior_still_goes_to_high_school_camp()
    {
        // Class of 2027, 18 since April. On the fallback day (June 2) they have just graduated,
        // and the graduating class stays High School through the end of the year.
        var senior = Student( 2027, new DateTime( 2009, 4, 10 ), isChild: false );
        var spring = new DateTime( 2027, 3, 15 );

        var highSchoolCamp = Dated( new( GradeBand.HighSchool, default ), null, spring );
        Assert.Equal( new DateTime( 2027, 6, 2 ), highSchoolCamp.AsOf );
        var standing = _svc.Check( senior, highSchoolCamp, June1 );
        Assert.True( standing.IsEligible );
        Assert.Equal( GradeBand.HighSchool, standing.Band );
        Assert.Equal( 12, standing.Grade );

        // An option for adults alone (camp leaders) takes them as an adult once they are 18.
        var leaders = Dated( new( GradeBand.Adults, default ), null, spring );
        Assert.Equal( GradeBand.Adults, _svc.Check( senior, leaders, June1 ).Band );
        Assert.True( _svc.Check( senior, leaders, June1 ).IsEligible );

        // A senior who is still 17 that day is not an adult yet, and a junior is no graduate.
        var youngSenior = Student( 2027, new DateTime( 2009, 8, 1 ), isChild: true );
        Assert.True( _svc.Check( youngSenior, highSchoolCamp, June1 ).IsEligible );
        Assert.Equal( EligibilityProblem.Band, _svc.Check( youngSenior, leaders, June1 ).Problem );
        Assert.Equal( EligibilityProblem.Band, _svc.Check( Student( 2028, new DateTime( 2009, 4, 10 ), isChild: false ), leaders, June1 ).Problem );
    }

    [Fact]
    public void Without_an_event_date_an_age_limit_is_checked_on_the_fallback_day()
    {
        // "UNDER 18" / "18 AND OVER" with no event date: the age on June 2, not at camp. A
        // senior who turns 18 on June 20 reads as 17, which is why the settings page says so.
        var senior = Student( 2027, new DateTime( 2009, 6, 20 ), isChild: true );
        var spring = new DateTime( 2027, 3, 15 );
        var under18 = Dated( new( GradeBand.HighSchool, default, MaxAge: 17 ), null, spring );
        var over18 = Dated( new( GradeBand.HighSchool, default, MinAge: 18 ), null, spring );
        Assert.True( _svc.Check( senior, under18, June1 ).IsEligible );
        Assert.Equal( EligibilityProblem.TooYoung, _svc.Check( senior, over18, June1 ).Problem );

        // With the camp's start date (July 12) they are 18 for it.
        Assert.Equal( EligibilityProblem.TooOld, _svc.Check( senior, Dated( under18, Camp, spring ), June1 ).Problem );
        Assert.True( _svc.Check( senior, Dated( over18, Camp, spring ), June1 ).IsEligible );
    }

    [Fact]
    public void A_retreat_in_the_school_year_its_registration_opens_in_needs_its_date()
    {
        // Registration opens October 1, 2026 for a January retreat. With no date a 5th grader
        // is judged as the 6th grader they will be next June; with the date, as a 5th grader.
        var fifthGrader = Student( 2034 );
        var october = new DateTime( 2026, 10, 5 );
        var middleSchool = new OptionLimits( GradeBand.MiddleSchool, default );

        var undated = EligibilityService.JudgedOn( october, null, new DateTime( 2026, 10, 1 ), June1 );
        Assert.True( _svc.Check( fifthGrader, middleSchool with { AsOf = undated.Date }, June1 ).IsEligible );

        var dated = EligibilityService.JudgedOn( october, new DateTime( 2027, 1, 15 ), new DateTime( 2026, 10, 1 ), June1 );
        Assert.Equal( EligibilityProblem.Band, _svc.Check( fifthGrader, middleSchool with { AsOf = dated.Date }, June1 ).Problem );
    }

    [Fact]
    public void A_camp_that_starts_on_the_transition_day_itself_is_for_the_new_grade()
    {
        // Rock moves grades up the day after the Grade Transition Date, but a camp dated on
        // the day itself is still for the grade its campers are going into.
        var june1 = new DateTime( 2027, 6, 1 );
        var thirdToFifth = _svc.Check( SecondGrader, KidsCamp( 3, 5, june1 ), June1 );
        Assert.True( thirdToFifth.IsEligible );
        Assert.Equal( 3, thirdToFifth.Grade );
        Assert.Equal( EligibilityProblem.GradeTooHigh, _svc.Check( SecondGrader, KidsCamp( 1, 2, june1 ), June1 ).Problem );

        var june2 = new DateTime( 2027, 6, 2 );
        Assert.True( _svc.Check( SecondGrader, KidsCamp( 3, 5, june2 ), June1 ).IsEligible );
        Assert.Equal( EligibilityProblem.GradeTooHigh, _svc.Check( SecondGrader, KidsCamp( 1, 2, june2 ), June1 ).Problem );

        // The class that graduates that year is High School at a camp dated on the day, as at
        // any camp that summer.
        var senior = Student( 2027 );
        var highSchoolCamp = Dated( new( GradeBand.HighSchool, default ), june1, February16 );
        Assert.Equal( GradeBand.HighSchool, _svc.Check( senior, highSchoolCamp, June1 ).Band );
        Assert.Equal( 12, _svc.Check( senior, highSchoolCamp, June1 ).Grade );
        // And this year's 8th graders have moved up to it.
        Assert.True( _svc.Check( Student( 2031 ), highSchoolCamp, June1 ).IsEligible );
    }

    [Fact]
    public void An_event_dated_before_the_transition_day_is_judged_in_the_grade_of_that_day()
    {
        // What makes a retreat during the school year right. A summer camp dated May 31 would
        // be judged in the grade being left: staff leave its date blank instead.
        var may31 = new DateTime( 2027, 5, 31 );
        Assert.Equal( EligibilityProblem.GradeTooLow, _svc.Check( SecondGrader, KidsCamp( 3, 5, may31 ), June1 ).Problem );
        Assert.True( _svc.Check( SecondGrader, KidsCamp( 1, 2, may31 ), June1 ).IsEligible );
        Assert.True( _svc.Check( SecondGrader, KidsCamp( 3, 5, null ), June1 ).IsEligible );
    }

    [Fact]
    public void Judged_as_of_today_the_transition_day_is_still_the_old_grade_as_Rock_shows_it()
    {
        // The camp starts today, June 1: judged as of today, and today Rock still shows 2nd grade.
        var june1 = new DateTime( 2027, 6, 1 );
        var startsToday = KidsCamp( 3, 5, june1, today: june1 );
        Assert.Equal( EligibilityBasis.Today, startsToday.Basis );
        var standing = _svc.Check( SecondGrader, startsToday, June1 );
        Assert.Equal( EligibilityProblem.GradeTooLow, standing.Problem );
        Assert.Equal( 2, standing.Grade );

        // An option with no event date is never judged on the transition day: on June 1 it is
        // still judged for the school year that starts June 2.
        var undated = KidsCamp( 3, 5, null, today: june1 );
        Assert.Equal( new DateTime( 2027, 6, 2 ), undated.AsOf );
        Assert.True( _svc.Check( SecondGrader, undated, June1 ).IsEligible );
    }

    [Theory]
    [InlineData( GradeBand.Elementary, null, null, true )]                           // students move up a grade
    [InlineData( GradeBand.All, null, null, true )]
    [InlineData( GradeBand.HighSchool | GradeBand.Adults, 18, null, true )]
    [InlineData( GradeBand.Adults, 18, null, true )]                                // "18 AND OVER": an age on a day
    [InlineData( GradeBand.Adults, null, 17, true )]
    [InlineData( GradeBand.Adults, null, null, true )]                              // who is an adult goes by age that day
    [InlineData( GradeBand.Adults, null, null, true, 3, 5 )]                        // a grade-range camp's volunteers too
    [InlineData( GradeBand.All | GradeBand.Adults, null, null, false )]             // open to everyone, no limit in its name: the same any day
    [InlineData( GradeBand.Everyone, 18, null, true )]                              // everyone ticked, but "18 AND OVER"
    [InlineData( GradeBand.Everyone, null, 17, true )]
    [InlineData( GradeBand.Everyone, null, null, true, 3, 5 )]                      // everyone ticked, but a "3RD-5TH" camp
    [InlineData( GradeBand.Elementary | GradeBand.MiddleSchool | GradeBand.Adults, null, null, true )]   // only some bands
    [InlineData( GradeBand.None, null, null, false )]                               // nobody may take it
    [InlineData( GradeBand.None, 18, null, false )]
    public void DependsOnDay_is_for_options_whose_eligibility_hangs_on_the_day( GradeBand bands, int? minAge, int? maxAge, bool expected, int? minGrade = null, int? maxGrade = null )
    {
        var option = new OptionLimits( bands, February16, minAge, maxAge, minGrade, maxGrade );
        Assert.Equal( expected, EligibilityService.DependsOnDay( option ) );
        Assert.Equal( expected, EligibilityService.DescribeDay( option, hasEventDate: false ) != null );
    }

    [Fact]
    public void An_option_for_adults_alone_depends_on_the_day_too()
    {
        // No grade on file, 18 on June 20, 2027. Adult leaders, no event date: judged June 2,
        // when they are 17. With the camp's July 12 start date they are an adult for it.
        var almost18 = new CamperFacts( null, new DateTime( 2009, 6, 20 ), IsChild: true );
        var undated = Dated( new( GradeBand.Adults, default ), null, February16 );
        Assert.Equal( EligibilityProblem.Band, _svc.Check( almost18, undated, June1 ).Problem );
        Assert.True( _svc.Check( almost18, Dated( undated, Camp, February16 ), June1 ).IsEligible );

        // So staff are told the day for such an option as well.
        Assert.Equal( "Ages judged as of Jun 2, 2027: the start of the school year after registration opens. For an event held before then, enter its start date.",
            EligibilityService.DescribeDay( undated, hasEventDate: false ) );
    }

    [Fact]
    public void DescribeDay_tells_staff_the_day_and_why()
    {
        var june8 = new DateTime( 2027, 6, 8 );
        Assert.Equal( "Grades and ages judged as of Jun 8, 2027, the day it starts.",
            EligibilityService.DescribeDay( KidsCamp( 3, 5, june8 ), hasEventDate: true ) );
        Assert.Equal( "Grades and ages judged as of Jun 2, 2027: the start of the school year after registration opens. For an event held before then, enter its start date.",
            EligibilityService.DescribeDay( KidsCamp( 3, 5, null ), hasEventDate: false ) );
        Assert.Equal( "Grades and ages judged as of today: the event has started.",
            EligibilityService.DescribeDay( KidsCamp( 3, 5, june8, june8 ), hasEventDate: true ) );
        Assert.Equal( "Grades and ages judged as of today: it has no event date, and the school year after its registration opened has begun.",
            EligibilityService.DescribeDay( KidsCamp( 3, 5, null, new DateTime( 2027, 6, 20 ) ), hasEventDate: false ) );

        // An age in the name is checked on the fallback day too, which staff should know.
        var leaders = Dated( new( GradeBand.Adults, default, MinAge: 18 ), null, February16 );
        Assert.Equal( "Ages judged as of Jun 2, 2027: the start of the school year after registration opens. For an event held before then, enter its start date. The age in its name is checked on that day too, not the day the event starts.",
            EligibilityService.DescribeDay( leaders, hasEventDate: false ) );
    }

    [Fact]
    public void Check_keeps_adults_out_of_a_grade_range_even_when_adults_are_ticked()
    {
        var thirdToFifth = new OptionLimits( GradeBand.Everyone, Camp, MinGrade: 3, MaxGrade: 5 );
        Assert.Equal( EligibilityProblem.Band, _svc.Check( Parent, thirdToFifth, June1 ).Problem );
    }

    [Fact]
    public void Check_does_not_hold_an_adults_only_option_to_the_camps_grades()
    {
        // A grade-range camp's volunteers, under a role name that doesn't say "leader": ticked
        // for adults alone, so it is not for the camp's campers.
        var volunteers = new OptionLimits( GradeBand.Adults, Camp, MinGrade: 3, MaxGrade: 5 );

        Assert.True( _svc.Check( Parent, volunteers, June1 ).IsEligible );
        Assert.Equal( EligibilityProblem.Band, _svc.Check( Student( 2036 ), volunteers, June1 ).Problem );
    }

    [Fact]
    public void Check_takes_a_new_graduate_who_is_18_as_an_adult_where_only_adults_may_register()
    {
        var adultLeaders = new OptionLimits( GradeBand.Adults, Camp, MinAge: 18 );
        var highSchoolCamp = new OptionLimits( GradeBand.HighSchool, Camp );
        var both = new OptionLimits( GradeBand.HighSchool | GradeBand.Adults, Camp );
        var graduate18 = Student( 2027, new DateTime( 2009, 3, 1 ) );
        var graduate17 = Student( 2027, new DateTime( 2009, 9, 1 ) );

        // Graduated in May, camp in July: an adult for the leaders' option...
        var leading = _svc.Check( graduate18, adultLeaders, June1 );
        Assert.True( leading.IsEligible );
        Assert.Equal( GradeBand.Adults, leading.Band );

        // ...and still High School wherever High School may register.
        Assert.Equal( GradeBand.HighSchool, _svc.Check( graduate18, highSchoolCamp, June1 ).Band );
        Assert.Equal( GradeBand.HighSchool, _svc.Check( graduate18, both, June1 ).Band );
        Assert.Equal( GradeBand.HighSchool, _svc.Check( graduate18, new OptionLimits( GradeBand.Elementary, Camp ), June1 ).Band );

        // A graduate who is still 17 is not an adult, and neither is a senior before the
        // class graduates.
        Assert.Equal( EligibilityProblem.Band, _svc.Check( graduate17, adultLeaders, June1 ).Problem );
        var beforeGraduation = new OptionLimits( GradeBand.Adults, new DateTime( 2027, 5, 1 ) );
        Assert.Equal( EligibilityProblem.Band, _svc.Check( graduate18, beforeGraduation, June1 ).Problem );
    }

    [Fact]
    public void Check_says_no_grade_on_file_only_when_there_is_none()
    {
        var kidsCamp = new OptionLimits( GradeBand.Elementary, Camp );

        // Not in school yet at camp (kindergarten starts the year after).
        var preschooler = Student( 2041, new DateTime( 2022, 9, 1 ) );
        Assert.Equal( EligibilityProblem.Band, _svc.Check( preschooler, kidsCamp, June1 ).Problem );

        // Graduated early, in an earlier year, and still 17.
        var earlyGraduate = Student( 2026, new DateTime( 2009, 9, 1 ) );
        Assert.Equal( EligibilityProblem.Band, _svc.Check( earlyGraduate, new OptionLimits( GradeBand.HighSchool, Camp ), June1 ).Problem );

        // Neither is a child with no grade on file: their grade is known, and it is not one of the camp's.
        Assert.False( _svc.Check( preschooler, kidsCamp, June1 ).IsGradeUnknown );
        Assert.False( _svc.Check( earlyGraduate, new OptionLimits( GradeBand.HighSchool, Camp ), June1 ).IsGradeUnknown );
    }

    [Fact]
    public void Check_splits_high_school_students_by_their_age_at_camp()
    {
        var under18 = new OptionLimits( GradeBand.HighSchool, Camp, MaxAge: 17 );
        var over18 = new OptionLimits( GradeBand.HighSchool, Camp, MinAge: 18 );

        // A senior who is 17 today and 18 by camp, still in their parents' household.
        var turning18 = Student( 2027, new DateTime( 2009, 5, 20 ) );
        Assert.Equal( EligibilityProblem.TooOld, _svc.Check( turning18, under18, June1 ).Problem );
        Assert.True( _svc.Check( turning18, over18, June1 ).IsEligible );
        Assert.Equal( 18, _svc.Check( turning18, over18, June1 ).Age );
        Assert.Equal( 12, _svc.Check( turning18, over18, June1 ).Grade );

        // Already 18, so Rock calls them an adult; their grade still makes them a student.
        var eighteen = Student( 2027, new DateTime( 2008, 11, 3 ), isChild: false );
        Assert.True( _svc.Check( eighteen, over18, June1 ).IsEligible );

        // A junior who is 17 at camp.
        var seventeen = Student( 2028, new DateTime( 2010, 1, 15 ) );
        Assert.True( _svc.Check( seventeen, under18, June1 ).IsEligible );
        Assert.Equal( EligibilityProblem.TooYoung, _svc.Check( seventeen, over18, June1 ).Problem );

        // A parent is not a high school student, however old the option says its students are.
        Assert.Equal( EligibilityProblem.Band, _svc.Check( Parent, over18, June1 ).Problem );
    }

    [Fact]
    public void Check_leaves_an_age_limit_alone_when_no_birth_date_is_on_file()
    {
        var under18 = new OptionLimits( GradeBand.HighSchool, Camp, MaxAge: 17 );
        Assert.True( _svc.Check( Student( 2029 ), under18, June1 ).IsEligible );
    }

    // A child Rock has no grade for (born 2018, 9 at camp).
    private static readonly CamperFacts NoGradeChild = new( null, new DateTime( 2018, 1, 1 ), IsChild: true );

    [Fact]
    public void A_child_with_no_grade_on_file_may_take_any_option_open_to_students()
    {
        // Neither the band nor the grades in the camp's name can be checked, so they don't apply.
        var thirdToFifth = new OptionLimits( GradeBand.Elementary, Camp, MinGrade: 3, MaxGrade: 5 );
        var standing = _svc.Check( NoGradeChild, thirdToFifth, June1 );
        Assert.True( standing.IsEligible );
        Assert.True( standing.IsGradeUnknown );
        Assert.Null( standing.Grade );
        Assert.Equal( 9, standing.Age );

        Assert.True( _svc.Check( NoGradeChild, new OptionLimits( GradeBand.Elementary, Camp, MinGrade: 1, MaxGrade: 2 ), June1 ).IsEligible );
        Assert.True( _svc.Check( NoGradeChild, new OptionLimits( GradeBand.HighSchool, Camp ), June1 ).IsEligible );
        Assert.True( _svc.Check( NoGradeChild, new OptionLimits( GradeBand.Everyone, Camp ), June1 ).IsEligible );

        // With no event date too, and with no birth date (Rock's classification says child).
        Assert.True( _svc.Check( NoGradeChild, KidsCamp( 3, 5, null ), June1 ).IsEligible );
        var noBirthDate = _svc.Check( new CamperFacts( null, null, IsChild: true ), thirdToFifth, June1 );
        Assert.True( noBirthDate.IsEligible );
        Assert.True( noBirthDate.IsGradeUnknown );
    }

    [Fact]
    public void A_child_with_no_grade_on_file_is_still_held_to_an_age_in_the_name()
    {
        // 17 at camp (born August 2009), no grade.
        var teen = new CamperFacts( null, new DateTime( 2009, 8, 1 ), IsChild: true );
        var under18 = _svc.Check( teen, new OptionLimits( GradeBand.HighSchool, Camp, MaxAge: 17 ), June1 );
        Assert.True( under18.IsEligible );
        Assert.True( under18.IsGradeUnknown );

        var over18 = _svc.Check( teen, new OptionLimits( GradeBand.HighSchool, Camp, MinAge: 18 ), June1 );
        Assert.Equal( EligibilityProblem.TooYoung, over18.Problem );
        Assert.True( over18.IsGradeUnknown );

        Assert.Equal( EligibilityProblem.TooOld, _svc.Check( NoGradeChild, new OptionLimits( GradeBand.Elementary, Camp, MaxAge: 8 ), June1 ).Problem );
    }

    [Fact]
    public void A_child_with_no_grade_on_file_is_not_taken_by_an_option_for_adults_alone()
    {
        var leaders = _svc.Check( NoGradeChild, new OptionLimits( GradeBand.Adults, Camp ), June1 );
        Assert.Equal( EligibilityProblem.Band, leaders.Problem );
        Assert.Equal( GradeBand.None, leaders.Band );
        Assert.True( leaders.IsGradeUnknown );

        Assert.Equal( EligibilityProblem.Band, _svc.Check( NoGradeChild, new OptionLimits( GradeBand.None, Camp ), June1 ).Problem );
    }

    [Fact]
    public void A_child_with_no_grade_on_file_counts_as_a_student_of_the_option_for_its_extras()
    {
        // Their band is the option's student bands, so an extra for its students is offered
        // and one for adults alone is not.
        var standing = _svc.Check( NoGradeChild, new OptionLimits( GradeBand.Elementary | GradeBand.Adults, Camp ), June1 );
        Assert.Equal( GradeBand.Elementary, standing.Band );
        Assert.True( _svc.IsAddOnEligible( new AddOnItem { EligibleGradeBands = GradeBand.Elementary }, standing.Band ) );
        Assert.True( _svc.IsAddOnEligible( new AddOnItem { EligibleGradeBands = GradeBand.All }, standing.Band ) );
        Assert.False( _svc.IsAddOnEligible( new AddOnItem { EligibleGradeBands = GradeBand.Adults }, standing.Band ) );
        Assert.False( _svc.IsAddOnEligible( new AddOnItem { EligibleGradeBands = GradeBand.HighSchool }, standing.Band ) );
    }

    [Fact]
    public void Only_a_child_with_no_grade_on_file_is_grade_unknown()
    {
        var kidsCamp = new OptionLimits( GradeBand.Elementary, Camp, MinGrade: 3, MaxGrade: 5 );

        // A student with a grade is checked as before.
        Assert.False( _svc.Check( SecondGrader, kidsCamp, June1 ).IsGradeUnknown );
        Assert.Equal( EligibilityProblem.GradeTooLow, _svc.Check( Student( 2038 ), kidsCamp, June1 ).Problem );

        // An adult with no grade is an adult, and a student option still refuses them.
        var parent = _svc.Check( Parent, kidsCamp, June1 );
        Assert.False( parent.IsGradeUnknown );
        Assert.Equal( EligibilityProblem.Band, parent.Problem );

        // No grade, 17 today and 18 by camp: an adult that day, not a child with no grade.
        var turning18 = new CamperFacts( null, new DateTime( 2009, 5, 20 ), IsChild: true );
        var atCamp = _svc.Check( turning18, new OptionLimits( GradeBand.HighSchool, Camp ), June1 );
        Assert.False( atCamp.IsGradeUnknown );
        Assert.Equal( GradeBand.Adults, atCamp.Band );
        Assert.Equal( EligibilityProblem.Band, atCamp.Problem );
    }

    [Fact]
    public void A_minor_role_takes_those_under_18_on_the_day_it_is_judged()
    {
        // "MINOR LEADER": CampNames reads it as a top age of 17 (see CampNamesTests). Camp is July 12, 2027.
        var minorLeader = new OptionLimits( GradeBand.HighSchool, Camp, MaxAge: 17 );

        // 17 today and 18 by camp: refused, though still a minor while registering.
        var turning18 = Student( 2027, new DateTime( 2009, 5, 20 ) );
        Assert.Equal( 17, EligibilityService.AgeOn( turning18.BirthDate, Registering ) );
        Assert.Equal( EligibilityProblem.TooOld, _svc.Check( turning18, minorLeader, June1 ).Problem );

        // 17 on the camp's first day (18 the day after): taken.
        var seventeen = Student( 2027, new DateTime( 2009, 7, 13 ) );
        Assert.True( _svc.Check( seventeen, minorLeader, June1 ).IsEligible );
        Assert.Equal( 17, _svc.Check( seventeen, minorLeader, June1 ).Age );
    }

    /// <summary>"HIGH SCHOOL CAMP | STUDENT 18 AND OVER": High School only, 18 and over. Camp is July 12, 2027.</summary>
    private static readonly OptionLimits Students18AndOver = new( GradeBand.HighSchool, Camp, MinAge: 18 );
    private static CamperFacts NoGrade( DateTime? birthDate, bool isChild = false ) => new( null, birthDate, isChild );

    [Fact]
    public void A_person_of_18_or_19_with_no_grade_may_take_a_student_option_for_18_and_over()
    {
        // 17 while registering and 18 by camp: age is judged on the option's day.
        var eighteen = NoGrade( new DateTime( 2009, 5, 20 ), isChild: true );
        Assert.Equal( 17, EligibilityService.AgeOn( eighteen.BirthDate, Registering ) );
        var standing = _svc.Check( eighteen, Students18AndOver, June1 );
        Assert.True( standing.IsEligible );
        Assert.Equal( 18, standing.Age );

        // Unchecked, like a child with no grade: taken for one of the option's students (its
        // extras), and never chosen or suggested on the strength of it.
        Assert.True( standing.IsGradeUnknown );
        Assert.Equal( GradeBand.HighSchool, standing.Band );
        Assert.Null( standing.Grade );
        Assert.True( _svc.IsAddOnEligible( new AddOnItem { EligibleGradeBands = GradeBand.HighSchool }, standing.Band ) );
        Assert.False( _svc.IsAddOnEligible( new AddOnItem { EligibleGradeBands = GradeBand.Adults }, standing.Band ) );

        // 19 on the camp's first day: a senior or new graduate can be.
        var nineteen = _svc.Check( NoGrade( new DateTime( 2008, 7, 12 ) ), Students18AndOver, June1 );
        Assert.True( nineteen.IsEligible );
        Assert.True( nineteen.IsGradeUnknown );

        // A student option that asks for more than 18 ("19+") takes them the same way, by its own age.
        var students19AndOver = new OptionLimits( GradeBand.HighSchool, Camp, MinAge: 19 );
        Assert.True( _svc.Check( NoGrade( new DateTime( 2008, 7, 12 ) ), students19AndOver, June1 ).IsEligible );
        Assert.Equal( EligibilityProblem.TooYoung, _svc.Check( eighteen, students19AndOver, June1 ).Problem );
    }

    [Fact]
    public void A_person_with_no_grade_who_is_17_at_camp_is_too_young_for_18_and_over()
    {
        // 18 the day after camp starts.
        var seventeen = _svc.Check( NoGrade( new DateTime( 2009, 7, 13 ), isChild: true ), Students18AndOver, June1 );
        Assert.Equal( EligibilityProblem.TooYoung, seventeen.Problem );
        Assert.Equal( 17, seventeen.Age );
    }

    [Fact]
    public void A_person_with_no_grade_who_is_20_or_more_is_not_a_student()
    {
        // The ceiling keeps parents out: nearly every adult has no grade on file.
        var twenty = _svc.Check( NoGrade( new DateTime( 2007, 7, 12 ) ), Students18AndOver, June1 );
        Assert.Equal( 20, twenty.Age );
        Assert.Equal( EligibilityProblem.Band, twenty.Problem );
        Assert.False( twenty.IsGradeUnknown );
        Assert.Equal( GradeBand.Adults, twenty.Band );

        Assert.Equal( EligibilityProblem.Band, _svc.Check( Parent, Students18AndOver, June1 ).Problem );
    }

    [Fact]
    public void With_no_grade_and_no_birth_year_Rocks_classification_decides()
    {
        // Rock gives a birthday with no year the year 1: no age can be told from it. The same
        // goes for no birth date at all.
        foreach ( var birthDate in new DateTime?[] { new DateTime( 1, 5, 20 ), null } )
        {
            // Classified an adult: nothing says they are 18 or 19, so they stay an adult.
            var adult = _svc.Check( NoGrade( birthDate ), Students18AndOver, June1 );
            Assert.Null( adult.Age );
            Assert.Equal( EligibilityProblem.Band, adult.Problem );
            Assert.False( adult.IsGradeUnknown );

            // Classified a child: a child with no grade, whose age can't be checked.
            var child = _svc.Check( NoGrade( birthDate, isChild: true ), Students18AndOver, June1 );
            Assert.True( child.IsEligible );
            Assert.True( child.IsGradeUnknown );
        }
    }

    [Fact]
    public void A_no_grade_18_year_old_is_only_a_student_for_an_option_for_18_and_over()
    {
        var eighteen = NoGrade( new DateTime( 2009, 5, 20 ), isChild: true );

        // No age in the name, or the under-18 option: an adult, refused as before.
        Assert.Equal( EligibilityProblem.Band, _svc.Check( eighteen, new OptionLimits( GradeBand.HighSchool, Camp ), June1 ).Problem );
        Assert.Equal( EligibilityProblem.Band, _svc.Check( eighteen, new OptionLimits( GradeBand.HighSchool, Camp, MaxAge: 17 ), June1 ).Problem );

        // An option for adults alone (leaders), with or without the age in its name.
        Assert.False( _svc.Check( eighteen, new OptionLimits( GradeBand.Adults, Camp, MinAge: 18 ), June1 ).IsGradeUnknown );
        Assert.True( _svc.Check( eighteen, new OptionLimits( GradeBand.Adults, Camp, MinAge: 18 ), June1 ).IsEligible );

        // Open to adults as well as students: they are taken as the adult they are.
        var both = _svc.Check( eighteen, new OptionLimits( GradeBand.HighSchool | GradeBand.Adults, Camp, MinAge: 18 ), June1 );
        Assert.True( both.IsEligible );
        Assert.False( both.IsGradeUnknown );
        Assert.Equal( GradeBand.Adults, both.Band );
    }

    [Fact]
    public void A_no_grade_18_year_old_is_judged_on_the_school_year_day_when_the_option_has_no_event_date()
    {
        // No event date: judged June 2, 2027, the start of the school year after registration opens.
        var option = Dated( new OptionLimits( GradeBand.HighSchool, default, MinAge: 18 ), null, February16 );
        Assert.Equal( new DateTime( 2027, 6, 2 ), option.AsOf );

        Assert.True( _svc.Check( NoGrade( new DateTime( 2009, 6, 2 ), isChild: true ), option, June1 ).IsEligible );
        Assert.Equal( EligibilityProblem.TooYoung, _svc.Check( NoGrade( new DateTime( 2009, 6, 3 ), isChild: true ), option, June1 ).Problem );
    }

    [Fact]
    public void A_senior_with_a_grade_on_file_is_checked_by_it_not_taken_unchecked()
    {
        // The class of 2027 at its last camp, 18 years old: High School by the senior exception.
        var graduate = _svc.Check( Student( 2027, new DateTime( 2009, 1, 15 ) ), Students18AndOver, June1 );
        Assert.True( graduate.IsEligible );
        Assert.False( graduate.IsGradeUnknown );
        Assert.Equal( 12, graduate.Grade );

        // The class of 2026 graduated the year before: an adult, whatever their age.
        var earlier = _svc.Check( Student( 2026, new DateTime( 2008, 9, 1 ) ), Students18AndOver, June1 );
        Assert.Equal( EligibilityProblem.Band, earlier.Problem );
        Assert.False( earlier.IsGradeUnknown );
    }

    // The cart runs the same check a second time on the camper's record as checkout will leave
    // it once the birthday and grade on their forms are saved (RegistrationForms.AsAnswered),
    // and both must pass. These give the record on file, then the record as answered.

    [Fact]
    public void A_typed_birthday_that_makes_the_camper_18_at_camp_is_refused_for_an_under_18_option()
    {
        var under18 = new OptionLimits( GradeBand.HighSchool, Camp, MaxAge: 17 );

        // On file: going into 12th grade, 17 at camp. Eligible when added.
        var onFile = Student( 2028, new DateTime( 2009, 8, 1 ) );
        Assert.True( _svc.Check( onFile, under18, June1 ).IsEligible );

        // The form says a month earlier: 18 at camp. Saving it would leave a record the option refuses.
        var asAnswered = _svc.Check( onFile with { BirthDate = new DateTime( 2009, 7, 1 ) }, under18, June1 );
        Assert.Equal( EligibilityProblem.TooOld, asAnswered.Problem );
        Assert.Equal( 18, asAnswered.Age );

        // A different birthday that still leaves them 17 at camp is fine.
        Assert.True( _svc.Check( onFile with { BirthDate = new DateTime( 2009, 7, 13 ) }, under18, June1 ).IsEligible );
    }

    [Fact]
    public void A_typed_birthday_that_makes_the_camper_17_at_camp_is_refused_for_an_18_and_over_option()
    {
        var onFile = Student( 2028, new DateTime( 2009, 7, 1 ) );
        Assert.True( _svc.Check( onFile, Students18AndOver, June1 ).IsEligible );
        Assert.Equal( EligibilityProblem.TooYoung, _svc.Check( onFile with { BirthDate = new DateTime( 2009, 8, 1 ) }, Students18AndOver, June1 ).Problem );
    }

    [Fact]
    public void A_typed_birthday_cannot_let_in_a_camper_their_record_keeps_out()
    {
        // On file 18 at camp; the form says 17. Both must pass, and the record does not.
        var under18 = new OptionLimits( GradeBand.HighSchool, Camp, MaxAge: 17 );
        var onFile = Student( 2028, new DateTime( 2009, 7, 1 ) );
        Assert.Equal( EligibilityProblem.TooOld, _svc.Check( onFile, under18, June1 ).Problem );
        Assert.True( _svc.Check( onFile with { BirthDate = new DateTime( 2009, 8, 1 ) }, under18, June1 ).IsEligible );
    }

    [Fact]
    public void A_typed_birthday_cannot_make_a_parent_a_student()
    {
        // On file: no grade, 18 at camp, so taken for a student of the 18 and over option.
        var onFile = NoGrade( new DateTime( 2009, 5, 20 ), isChild: true );
        Assert.True( _svc.Check( onFile, Students18AndOver, June1 ).IsEligible );

        // The form gives a parent's birthday: an adult, refused.
        var asAnswered = _svc.Check( onFile with { BirthDate = Parent.BirthDate }, Students18AndOver, June1 );
        Assert.Equal( EligibilityProblem.Band, asAnswered.Problem );
        Assert.Equal( GradeBand.Adults, asAnswered.Band );

        // A child with no grade and no birth date on file, whose form gives an adult's birthday.
        var noBirthDate = NoGrade( null, isChild: true );
        var kidsCamp = new OptionLimits( GradeBand.Elementary, Camp, MinGrade: 3, MaxGrade: 5 );
        Assert.True( _svc.Check( noBirthDate, kidsCamp, June1 ).IsEligible );
        Assert.Equal( EligibilityProblem.Band, _svc.Check( noBirthDate with { BirthDate = Parent.BirthDate }, kidsCamp, June1 ).Problem );
    }

    [Fact]
    public void A_typed_grade_outside_the_option_is_refused()
    {
        var thirdToFifth = new OptionLimits( GradeBand.Elementary, Camp, MinGrade: 3, MaxGrade: 5 );

        // No grade on file: the family picked this camp by hand, unchecked.
        Assert.True( _svc.Check( NoGradeChild, thirdToFifth, June1 ).IsGradeUnknown );

        // Rock reads the grade picked as the grade the child is in today (February): 5th now
        // is the class of 2034, in 6th grade (Middle School) by camp.
        var fifthNow = _svc.Check( NoGradeChild with { GraduationYear = 2034 }, thirdToFifth, June1 );
        Assert.Equal( EligibilityProblem.Band, fifthNow.Problem );
        Assert.Equal( GradeBand.MiddleSchool, fifthNow.Band );
        Assert.Equal( 6, fifthNow.Grade );
        Assert.False( fifthNow.IsGradeUnknown );

        // 2nd now, 3rd by camp: too high for the 1st-2nd camp.
        var firstToSecond = new OptionLimits( GradeBand.Elementary, Camp, MinGrade: 1, MaxGrade: 2 );
        Assert.Equal( EligibilityProblem.GradeTooHigh, _svc.Check( NoGradeChild with { GraduationYear = 2037 }, firstToSecond, June1 ).Problem );

        // 1st grade now, 2nd by camp: too low.
        Assert.Equal( EligibilityProblem.GradeTooLow, _svc.Check( NoGradeChild with { GraduationYear = 2038 }, thirdToFifth, June1 ).Problem );

        // 4th now, 5th by camp: the answer fits, and they are now checked by it.
        var fourthNow = _svc.Check( NoGradeChild with { GraduationYear = 2035 }, thirdToFifth, June1 );
        Assert.True( fourthNow.IsEligible );
        Assert.Equal( 5, fourthNow.Grade );
        Assert.False( fourthNow.IsGradeUnknown );

        // A grade in another band, for an option with no grades in its name.
        Assert.Equal( EligibilityProblem.Band, _svc.Check( NoGradeChild with { GraduationYear = 2031 }, new OptionLimits( GradeBand.Elementary, Camp ), June1 ).Problem );
    }

    [Fact]
    public void A_grade_left_blank_on_the_form_is_refused_where_it_would_leave_an_adult()
    {
        // Checkout clears the grade of a person still in school when the form's grade is blank.
        // The class of 2027 at High School Camp, 18 years old: High School by their grade,
        // an adult without it.
        var highSchoolCamp = new OptionLimits( GradeBand.HighSchool, Camp );
        var senior = Student( 2027, new DateTime( 2009, 1, 15 ) );
        Assert.True( _svc.Check( senior, highSchoolCamp, June1 ).IsEligible );
        var cleared = _svc.Check( senior with { GraduationYear = null }, highSchoolCamp, June1 );
        Assert.Equal( EligibilityProblem.Band, cleared.Problem );
        Assert.Equal( GradeBand.Adults, cleared.Band );

        // A younger student is not shut out: without a grade they are a child nobody can check.
        var fourthGrader = Student( 2036, new DateTime( 2017, 3, 3 ) );
        var kidsCamp = new OptionLimits( GradeBand.Elementary, Camp, MinGrade: 3, MaxGrade: 5 );
        var nowUnchecked = _svc.Check( fourthGrader with { GraduationYear = null }, kidsCamp, June1 );
        Assert.True( nowUnchecked.IsEligible );
        Assert.True( nowUnchecked.IsGradeUnknown );
    }

    [Fact]
    public void Two_forms_for_one_camper_are_judged_by_the_record_the_last_one_leaves()
    {
        // 17 at camp on file, in the cart for an under-18 option and for another High School
        // option whose form gives a birthday a month earlier. That birthday is what the record
        // will hold, so the under-18 option refuses it though its own form says nothing.
        var under18 = new OptionLimits( GradeBand.HighSchool, Camp, MaxAge: 17 );
        var anyAge = new OptionLimits( GradeBand.HighSchool, Camp );
        var onFile = Student( 2028, new DateTime( 2009, 8, 1 ) );
        var asAnswered = onFile with { BirthDate = new DateTime( 2009, 7, 1 ) };
        Assert.True( _svc.Check( onFile, under18, June1 ).IsEligible );
        Assert.True( _svc.Check( asAnswered, anyAge, June1 ).IsEligible );
        Assert.Equal( EligibilityProblem.TooOld, _svc.Check( asAnswered, under18, June1 ).Problem );
    }

    [Fact]
    public void A_typed_grade_cannot_let_in_a_camper_their_record_keeps_out()
    {
        // On file going into 6th grade; the form says a grade that would fit. The record does not pass.
        var thirdToFifth = new OptionLimits( GradeBand.Elementary, Camp, MinGrade: 3, MaxGrade: 5 );
        var onFile = Student( 2034 );
        Assert.False( _svc.Check( onFile, thirdToFifth, June1 ).IsEligible );
        Assert.True( _svc.Check( onFile with { GraduationYear = 2035 }, thirdToFifth, June1 ).IsEligible );
    }

    [Fact]
    public void A_typed_grade_follows_the_senior_exception()
    {
        var onFile = NoGrade( new DateTime( 2009, 5, 20 ), isChild: true );

        // The form says 12th grade now (class of 2027): High School for one last camp.
        var senior = _svc.Check( onFile with { GraduationYear = 2027 }, Students18AndOver, June1 );
        Assert.True( senior.IsEligible );
        Assert.Equal( GradeBand.HighSchool, senior.Band );
        Assert.Equal( 12, senior.Grade );
        Assert.False( senior.IsGradeUnknown );

        // 11th now, 12th at camp.
        Assert.Equal( 12, _svc.Check( onFile with { GraduationYear = 2028 }, Students18AndOver, June1 ).Grade );

        // 8th grade now is 9th at camp: High School, but 18 and over still holds them by age.
        var young = NoGrade( new DateTime( 2012, 5, 20 ), isChild: true );
        Assert.Equal( EligibilityProblem.TooYoung, _svc.Check( young with { GraduationYear = 2031 }, Students18AndOver, June1 ).Problem );
    }

    [Fact]
    public void EligibleAddOns_gates_items_by_band()
    {
        var group = new AddOnGroup
        {
            Items =
            {
                new AddOnItem { Name = "Zipline", EligibleGradeBands = GradeBand.MiddleSchool | GradeBand.HighSchool },
                new AddOnItem { Name = "Crafts", EligibleGradeBands = GradeBand.Elementary },
                new AddOnItem { Name = "Horseback", EligibleGradeBands = GradeBand.All },
            }
        };

        var elementary = _svc.EligibleAddOns(group, GradeBand.Elementary).Select(i => i.Name).ToList();
        var high = _svc.EligibleAddOns(group, GradeBand.HighSchool).Select(i => i.Name).ToList();

        Assert.Equal(new[] { "Crafts", "Horseback" }, elementary);
        Assert.Equal(new[] { "Zipline", "Horseback" }, high);
    }
}
