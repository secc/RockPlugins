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
using org.secc.RegistrationCart.Domain.Entities;

namespace org.secc.RegistrationCart.Domain.Pricing;

/// <summary>
/// Decides which variants and add-ons a registrant may select, based on their
/// grade band. Pure and side-effect free so it can drive both the UI filtering
/// and be unit tested directly. This is the generic eligibility layer; grade band
/// is simply the camp configuration of it.
/// </summary>
public class EligibilityService
{
    /// <summary>A variant is eligible if its band set overlaps the registrant's band.</summary>
    public bool IsVariantEligible(OfferingVariant variant, GradeBand registrantBand) =>
        registrantBand != GradeBand.None
        && (variant.EligibleGradeBands & registrantBand) != 0;

    /// <summary>An add-on is eligible if its band set overlaps the registrant's band.</summary>
    public bool IsAddOnEligible(AddOnItem addOn, GradeBand registrantBand) =>
        registrantBand != GradeBand.None
        && (addOn.EligibleGradeBands & registrantBand) != 0;

    /// <summary>
    /// Whether a person may register for an option, judged on the option's day
    /// (<see cref="JudgedOn"/>) rather than today: camps are for the grade a camper is going into, and an age limit ("UNDER 18") is
    /// about how old they are at camp. They must be in a band the option is open to, in a grade
    /// its name gives (when it gives any), and of an age its name gives. An age limit only
    /// counts when a birth date is on file, and a grade range only for an option that is open
    /// to students: one ticked for adults alone (a camp's volunteers) is not for its campers.
    /// A child with no grade on file may take any option open to students: their band and grade
    /// can't be checked, so only its age limit holds them (<see cref="CamperStanding.IsGradeUnknown"/>).
    /// So may a person of 18 or 19 with none, for a student option whose name asks for 18 and
    /// over (<see cref="OldestStudentAgeWithoutGrade"/>).
    /// </summary>
    public CamperStanding Check( CamperFacts camper, OptionLimits option, GradeTransition transition )
    {
        // An event is for the grade its campers are going into, so one dated on the transition
        // day itself is judged in the new grade. Any other basis keeps Rock's reading (grades
        // move up the day after), so the cart agrees with the grade Rock shows today.
        if ( option.Basis == EligibilityBasis.EventStart )
        {
            transition = transition with { MovesUpOnTheDay = true };
        }

        var band = BandOn( camper, option.AsOf, transition );
        var age = AgeOn( camper.BirthDate, option.AsOf );

        // A child with no grade on file is taken for a student of whatever student option the
        // family picks, which also decides the extras they are offered. So is a person with
        // none who is just old enough to be an adult, for a student option for 18 and over:
        // that is a student whose grade was never entered, where anyone older is a parent.
        var isOlderStudentOption = ( option.Bands & GradeBand.All ) != 0 && ( option.Bands & GradeBand.Adults ) == 0
            && option.MinAge >= AdultAge;
        var isGradeUnknown = camper.GraduationYear == null
            && ( band == GradeBand.None
                || ( band == GradeBand.Adults && isOlderStudentOption && age <= OldestStudentAgeWithoutGrade ) );
        if ( isGradeUnknown )
        {
            band = option.Bands & GradeBand.All;
        }

        // The class that has just graduated is both: High School for one last summer and, once
        // 18, adults. An option only adults may take (leading at camp, an adults' retreat)
        // takes them as adults.
        if ( band == GradeBand.HighSchool && ( option.Bands & ( GradeBand.HighSchool | GradeBand.Adults ) ) == GradeBand.Adults
            && IsNewGraduate( camper, option.AsOf, transition ) && !IsChildOn( camper, option.AsOf ) )
        {
            band = GradeBand.Adults;
        }

        int? grade = !isGradeUnknown && ( band & GradeBand.All ) != 0
            ? Math.Min( 12, 12 - ( camper.GraduationYear!.Value - transition.GraduationYearOn( option.AsOf ) ) )
            : null;
        var hasGradeLimit = ( option.MinGrade.HasValue || option.MaxGrade.HasValue ) && ( option.Bands & GradeBand.All ) != 0;

        // No band: a child whose grade is outside school (not started yet, or graduated in an
        // earlier year while still under 18), or one with no grade on file and an option that
        // is not open to students.
        var problem = band == GradeBand.None ? EligibilityProblem.Band
            : !IsVariantEligible( new OfferingVariant { EligibleGradeBands = option.Bands }, band ) ? EligibilityProblem.Band
            // A grade range is for students in those grades: an adult is not in it.
            : hasGradeLimit && grade == null && !isGradeUnknown ? EligibilityProblem.Band
            : hasGradeLimit && grade < option.MinGrade ? EligibilityProblem.GradeTooLow
            : hasGradeLimit && grade > option.MaxGrade ? EligibilityProblem.GradeTooHigh
            : age < option.MinAge ? EligibilityProblem.TooYoung
            : age > option.MaxAge ? EligibilityProblem.TooOld
            : EligibilityProblem.None;

        return new CamperStanding( band, grade, age, problem, isGradeUnknown );
    }

    /// <summary>
    /// A person's band on a day. A student's is the grade they are in that day, so a camp after
    /// the grade transition goes by the grade they are going into. The class that graduates in
    /// the year of the camp is still High School for the rest of that year: the summer after
    /// senior year is their last High School Camp. Nobody is a student by age alone: without a
    /// grade on file a child (<see cref="IsChildOn"/>) has no band and everyone else is an adult.
    /// </summary>
    public static GradeBand BandOn( CamperFacts camper, DateTime date, GradeTransition transition )
    {
        var isChild = IsChildOn( camper, date );
        if ( camper.GraduationYear is not int graduationYear )
        {
            return BandForGradeOffset( null, isChild );
        }

        return IsNewGraduate( camper, date, transition )
            ? GradeBand.HighSchool
            : BandForGradeOffset( graduationYear - transition.GraduationYearOn( date ), isChild );
    }

    /// <summary>Whether the person's class graduated earlier in the year of the day asked about.</summary>
    public static bool IsNewGraduate( CamperFacts camper, DateTime date, GradeTransition transition ) =>
        camper.GraduationYear == date.Year && transition.GraduationYearOn( date ) == date.Year + 1;

    /// <summary>The age Rock counts as an adult.</summary>
    public const int AdultAge = 18;

    /// <summary>
    /// The oldest a person with no grade on file may be, on the day an option is judged on, to
    /// be taken for one of its students when its name asks for 18 and over ("STUDENT 18 AND
    /// OVER"). Seniors and the class that has just graduated are 18 or 19 at camp; without a
    /// ceiling every parent with no grade on file could register as a student.
    /// </summary>
    public const int OldestStudentAgeWithoutGrade = 19;

    /// <summary>
    /// Whether a person is a child on a day. The birth date decides when there is one, because
    /// Rock's age classification can't be relied on for it: a teenager who is an adult in a
    /// family of their own (their own login often makes one) is classified Adult, and a person
    /// just added is Unknown until Rock works it out. Staff's "lock as child" flag wins over
    /// age, as it does in Rock; with no birth date the classification is all there is.
    /// </summary>
    public static bool IsChildOn( CamperFacts camper, DateTime date ) =>
        camper.IsLockedAsChild || ( AgeOn( camper.BirthDate, date ) is int age ? age < AdultAge : camper.IsChild );

    /// <summary>
    /// Rock's grade offset (years until high-school graduation, 0 = 12th grade, 12 =
    /// Kindergarten) as a band. Adults get their own band so non-camp offerings (retreats,
    /// classes, events) can sell to grown-ups; a child with no grade on file is None.
    /// </summary>
    public static GradeBand BandForGradeOffset( int? gradeOffset, bool isChild )
    {
        if ( gradeOffset == null || gradeOffset < 0 )
        {
            return isChild ? GradeBand.None : GradeBand.Adults;
        }

        if ( gradeOffset <= 3 ) return GradeBand.HighSchool;
        if ( gradeOffset <= 6 ) return GradeBand.MiddleSchool;
        if ( gradeOffset <= 12 ) return GradeBand.Elementary;
        return GradeBand.None;
    }

    /// <summary>
    /// Age in whole years on a day (null without a birth date, or before it). Rock gives a
    /// birthday with no year on file the year 1; as in Rock, no age can be told from that.
    /// </summary>
    public static int? AgeOn( DateTime? birthDate, DateTime date )
    {
        if ( birthDate == null || birthDate.Value.Year == DateTime.MinValue.Year || birthDate.Value.Date > date.Date )
        {
            return null;
        }

        var age = date.Year - birthDate.Value.Year;
        return birthDate.Value.Date > date.Date.AddYears( -age ) ? age - 1 : age;
    }

    /// <summary>
    /// The day an option's eligibility is judged on. With an event start date, that day (today
    /// once it has started: nobody is younger at camp than they are now). With none, the first
    /// day of the school year that follows the day its registration opens, because families
    /// register in the grade a child is leaving for the camp of the grade they are going into;
    /// today once that day has passed, and from today when no opening day is known either.
    /// Ages are judged on the same day.
    /// </summary>
    /// <param name="registrationOpens">The day the option's registration opens; only used without an event start date.</param>
    public static EligibilityDay JudgedOn( DateTime today, DateTime? eventStart, DateTime? registrationOpens, GradeTransition transition )
    {
        var day = eventStart?.Date ?? transition.NextSchoolYearStart( ( registrationOpens ?? today ).Date );
        return day > today.Date
            ? new EligibilityDay( day, eventStart.HasValue ? EligibilityBasis.EventStart : EligibilityBasis.SchoolYear )
            : new EligibilityDay( today.Date, EligibilityBasis.Today );
    }

    /// <summary>
    /// Whether who may register for an option depends on the day it is judged on. It does when
    /// the option is for some bands and not others: students move up a grade, and child or
    /// adult goes by age that day, which is also who an option for adults alone takes (a
    /// 17-year-old who is 18 by camp, the class that has just graduated). It does when its name
    /// gives an age or grades. It does not for an option open to every band with no limit from
    /// its name, nor for one with no band, which nobody may take.
    /// </summary>
    public static bool DependsOnDay( OptionLimits option ) =>
        option.Bands != GradeBand.None
        && ( ( option.Bands & GradeBand.Everyone ) != GradeBand.Everyone
            || option.MinAge.HasValue || option.MaxAge.HasValue || option.MinGrade.HasValue || option.MaxGrade.HasValue );

    /// <summary>
    /// For staff: the day an option is judged on and why, or null when the day makes no
    /// difference to it (<see cref="DependsOnDay"/>).
    /// </summary>
    /// <param name="hasEventDate">The option has an event start date (the cart setting or a linked calendar event).</param>
    public static string? DescribeDay( OptionLimits option, bool hasEventDate )
    {
        if ( !DependsOnDay( option ) )
        {
            return null;
        }

        var hasAgeLimit = option.MinAge.HasValue || option.MaxAge.HasValue;
        var what = ( option.Bands & GradeBand.All ) != 0 ? "Grades and ages" : "Ages";
        var day = option.AsOf.ToString( "MMM d, yyyy" );
        switch ( option.Basis )
        {
            case EligibilityBasis.EventStart:
                return $"{what} judged as of {day}, the day it starts.";
            case EligibilityBasis.SchoolYear:
                return $"{what} judged as of {day}: the start of the school year after registration opens. For an event held before then, enter its start date."
                    + ( hasAgeLimit ? " The age in its name is checked on that day too, not the day the event starts." : "" );
            default:
                return hasEventDate
                    ? $"{what} judged as of today: the event has started."
                    : $"{what} judged as of today: it has no event date, and the school year after its registration opened has begun.";
        }
    }

    /// <summary>The variants of an offering a registrant may register for.</summary>
    public IEnumerable<OfferingVariant> EligibleVariants(Offering offering, GradeBand registrantBand) =>
        offering.Variants.Where(v => IsVariantEligible(v, registrantBand));

    /// <summary>The add-on items in a group a registrant may select.</summary>
    public IEnumerable<AddOnItem> EligibleAddOns(AddOnGroup group, GradeBand registrantBand) =>
        group.Items.Where(i => IsAddOnEligible(i, registrantBand));
}
