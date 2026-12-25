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
    /// Whether a person may register for an option, judged on the day it starts rather than
    /// today: camps are for the grade a camper is going into, and an age limit ("UNDER 18") is
    /// about how old they are at camp. They must be in a band the option is open to, in a grade
    /// its name gives (when it gives any), and of an age its name gives. An age limit only
    /// counts when a birth date is on file, and a grade range only for an option that is open
    /// to students: one ticked for adults alone (a camp's volunteers) is not for its campers.
    /// </summary>
    public CamperStanding Check( CamperFacts camper, OptionLimits option, GradeTransition transition )
    {
        var band = BandOn( camper, option.AsOf, transition );

        // The class that has just graduated is both: High School for one last summer and, once
        // 18, adults. An option only adults may take (leading at camp, an adults' retreat)
        // takes them as adults.
        if ( band == GradeBand.HighSchool && ( option.Bands & ( GradeBand.HighSchool | GradeBand.Adults ) ) == GradeBand.Adults
            && IsNewGraduate( camper, option.AsOf, transition ) && !IsChildOn( camper, option.AsOf ) )
        {
            band = GradeBand.Adults;
        }

        var age = AgeOn( camper.BirthDate, option.AsOf );
        int? grade = ( band & GradeBand.All ) != 0
            ? Math.Min( 12, 12 - ( camper.GraduationYear!.Value - transition.GraduationYearOn( option.AsOf ) ) )
            : null;
        var hasGradeLimit = ( option.MinGrade.HasValue || option.MaxGrade.HasValue ) && ( option.Bands & GradeBand.All ) != 0;

        // No band: a child with no grade on file, or one whose grade is outside school (not
        // started yet, or graduated in an earlier year while still under 18).
        var problem = band == GradeBand.None ? ( camper.GraduationYear == null ? EligibilityProblem.NoGrade : EligibilityProblem.Band )
            : !IsVariantEligible( new OfferingVariant { EligibleGradeBands = option.Bands }, band ) ? EligibilityProblem.Band
            // A grade range is for students in those grades: nobody without a grade is in it.
            : hasGradeLimit && grade == null ? EligibilityProblem.Band
            : hasGradeLimit && grade < option.MinGrade ? EligibilityProblem.GradeTooLow
            : hasGradeLimit && grade > option.MaxGrade ? EligibilityProblem.GradeTooHigh
            : age < option.MinAge ? EligibilityProblem.TooYoung
            : age > option.MaxAge ? EligibilityProblem.TooOld
            : EligibilityProblem.None;

        return new CamperStanding( band, grade, age, problem );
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

    /// <summary>Age in whole years on a day (null without a birth date, or before it).</summary>
    public static int? AgeOn( DateTime? birthDate, DateTime date )
    {
        if ( birthDate == null || birthDate.Value.Date > date.Date )
        {
            return null;
        }

        var age = date.Year - birthDate.Value.Year;
        return birthDate.Value.Date > date.Date.AddYears( -age ) ? age - 1 : age;
    }

    /// <summary>
    /// The day an option's eligibility is judged on: the day it starts, or today when that is
    /// unknown or already past (nobody is younger at camp than they are now).
    /// </summary>
    public static DateTime EligibilityDate( DateTime today, DateTime? eventStart ) =>
        eventStart.HasValue && eventStart.Value.Date > today.Date ? eventStart.Value.Date : today.Date;

    /// <summary>
    /// Whether an option is missing the date its eligibility hangs on. With no event start date
    /// it is judged as of today (<see cref="EligibilityDate"/>), which is wrong wherever the day
    /// matters: an option open to students (they move up a grade before a summer camp, so the
    /// child a camp is for is refused and the one who has outgrown it is let in), or one whose
    /// name gives an age. An option for adults with no age in its name reads the same any day.
    /// </summary>
    public static bool NeedsEventDate( OptionLimits option, DateTime? eventStart ) =>
        eventStart == null
        && ( ( option.Bands & GradeBand.All ) != 0 || option.MinAge.HasValue || option.MaxAge.HasValue );

    /// <summary>The variants of an offering a registrant may register for.</summary>
    public IEnumerable<OfferingVariant> EligibleVariants(Offering offering, GradeBand registrantBand) =>
        offering.Variants.Where(v => IsVariantEligible(v, registrantBand));

    /// <summary>The add-on items in a group a registrant may select.</summary>
    public IEnumerable<AddOnItem> EligibleAddOns(AddOnGroup group, GradeBand registrantBand) =>
        group.Items.Where(i => IsAddOnEligible(i, registrantBand));
}
