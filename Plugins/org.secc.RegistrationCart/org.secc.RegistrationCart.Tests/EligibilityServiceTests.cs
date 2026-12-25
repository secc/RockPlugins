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
    public void A_camp_that_starts_on_the_transition_day_itself_is_still_in_the_old_grade()
    {
        // As in Rock, grades move up the day after the Grade Transition Date: a camp that
        // starts on June 1 is judged in the grade being left, one that starts June 2 in the new.
        var june1 = new DateTime( 2027, 6, 1 );
        Assert.Equal( EligibilityProblem.GradeTooLow, _svc.Check( SecondGrader, KidsCamp( 3, 5, june1 ), June1 ).Problem );
        Assert.True( _svc.Check( SecondGrader, KidsCamp( 1, 2, june1 ), June1 ).IsEligible );

        var june2 = new DateTime( 2027, 6, 2 );
        Assert.True( _svc.Check( SecondGrader, KidsCamp( 3, 5, june2 ), June1 ).IsEligible );
        Assert.Equal( EligibilityProblem.GradeTooHigh, _svc.Check( SecondGrader, KidsCamp( 1, 2, june2 ), June1 ).Problem );
    }

    [Theory]
    [InlineData( GradeBand.Elementary, null, null, true )]                           // students move up a grade
    [InlineData( GradeBand.All, null, null, true )]
    [InlineData( GradeBand.HighSchool | GradeBand.Adults, 18, null, true )]
    [InlineData( GradeBand.Adults, 18, null, true )]                                // "18 AND OVER": an age on a day
    [InlineData( GradeBand.Adults, null, 17, true )]
    [InlineData( GradeBand.Adults, null, null, false )]                             // adults, no age in the name: the same any day
    [InlineData( GradeBand.None, null, null, false )]
    public void DependsOnDay_is_for_options_whose_eligibility_hangs_on_the_day( GradeBand bands, int? minAge, int? maxAge, bool expected )
    {
        var option = new OptionLimits( bands, February16, minAge, maxAge );
        Assert.Equal( expected, EligibilityService.DependsOnDay( option ) );
        Assert.Equal( expected, EligibilityService.DescribeDay( option, hasEventDate: false ) != null );
    }

    [Fact]
    public void DependsOnDay_ignores_a_grade_range_nobody_is_held_to()
    {
        // Adults alone on a grade-range camp (its volunteers): the grades aren't applied to them.
        var volunteers = new OptionLimits( GradeBand.Adults, February16, MinGrade: 3, MaxGrade: 5 );
        Assert.False( EligibilityService.DependsOnDay( volunteers ) );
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

        Assert.Equal( EligibilityProblem.NoGrade, _svc.Check( new CamperFacts( null, new DateTime( 2018, 1, 1 ), IsChild: true ), kidsCamp, June1 ).Problem );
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

    [Fact]
    public void Check_cannot_place_a_child_with_no_grade()
    {
        var standing = _svc.Check( new CamperFacts( null, new DateTime( 2016, 3, 3 ), IsChild: true ), new OptionLimits( GradeBand.Everyone, Camp ), June1 );
        Assert.Equal( EligibilityProblem.NoGrade, standing.Problem );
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
