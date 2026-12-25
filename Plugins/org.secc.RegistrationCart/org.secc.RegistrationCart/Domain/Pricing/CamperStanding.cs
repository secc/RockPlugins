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

namespace org.secc.RegistrationCart.Domain.Pricing;

/// <summary>
/// The day of the year students move up a grade (Rock's Grade Transition Date global
/// attribute), so a grade can be worked out for a date other than today.
/// </summary>
public record GradeTransition( int Month, int Day )
{
    /// <summary>
    /// The graduation year of the class in 12th grade on <paramref name="date"/>, as Rock works
    /// out its current graduation year: the transition day itself still belongs to the school
    /// year that is ending, unless <see cref="MovesUpOnTheDay"/> says otherwise.
    /// </summary>
    public int GraduationYearOn( DateTime date )
    {
        var transition = In( date.Year );
        return transition < date.Date || ( MovesUpOnTheDay && transition == date.Date ) ? date.Year + 1 : date.Year;
    }

    /// <summary>
    /// Counts the transition day itself as the first day of the new school year. Rock does
    /// not (grades move up the day after), so this is off wherever the answer has to match the
    /// grade Rock shows for a person; it is on for an event dated on the transition day, which
    /// is for the grade its campers are going into (<see cref="EligibilityService.Check"/>).
    /// </summary>
    public bool MovesUpOnTheDay { get; init; }

    /// <summary>The transition date in a year.</summary>
    public DateTime In( int year ) => new DateTime( year, Month, Math.Min( Day, DateTime.DaysInMonth( year, Month ) ) );

    /// <summary>
    /// The first day of the school year that follows <paramref name="date"/>: the day after the
    /// first transition date on or after it.
    /// </summary>
    public DateTime NextSchoolYearStart( DateTime date )
    {
        var transition = In( date.Year );
        return ( transition < date.Date ? In( date.Year + 1 ) : transition ).AddDays( 1 );
    }
}

/// <summary>What Rock has on file about a person that decides what they may register for.</summary>
/// <param name="GraduationYear">Rock's graduation year (null = no grade on file).</param>
/// <param name="IsChild">Rock's age classification is Child. Only used without a birth date (see <see cref="EligibilityService.IsChildOn"/>).</param>
/// <param name="IsLockedAsChild">Rock's "lock as child" flag: staff keep this person a child whatever their age.</param>
public record CamperFacts( int? GraduationYear, DateTime? BirthDate, bool IsChild, bool IsLockedAsChild = false )
{
    /// <summary>The person as their record will be once checkout has saved a form's answers to it.</summary>
    public CamperFacts With( AnsweredFacts answered ) =>
        this with { GraduationYear = answered.GraduationYear ?? GraduationYear, BirthDate = answered.BirthDate ?? BirthDate };
}

/// <summary>
/// What the answers on a registration form will change on the camper's record when checkout
/// saves them, of the things that decide who may register (null = the form leaves it alone).
/// </summary>
/// <param name="BirthDate">The birthday the form gives.</param>
/// <param name="GraduationYear">The graduation year of the grade the form gives.</param>
public record AnsweredFacts( DateTime? BirthDate = null, int? GraduationYear = null );

/// <summary>Why an option is judged on the day it is (<see cref="EligibilityService.JudgedOn"/>).</summary>
public enum EligibilityBasis
{
    /// <summary>The day its event starts.</summary>
    EventStart = 0,
    /// <summary>Today: its event has started, or it has no event date and the school year after its registration opened has begun.</summary>
    Today = 1,
    /// <summary>No event date: the first day of the school year that follows the day its registration opens.</summary>
    SchoolYear = 2
}

/// <summary>The day an option is judged on, and why that day.</summary>
public record EligibilityDay( DateTime Date, EligibilityBasis Basis );

/// <summary>Who an option is for, and the day that is judged on.</summary>
/// <param name="Bands">The bands staff ticked on the cart's settings page.</param>
/// <param name="AsOf">The day the option is judged on (<see cref="EligibilityService.JudgedOn"/>).</param>
/// <param name="MinAge">Youngest age the option's name gives ("18 AND OVER"), if any.</param>
/// <param name="MaxAge">Oldest age the option's name gives ("UNDER 18"), if any.</param>
/// <param name="MinGrade">Lowest grade the option's name gives ("3RD-5TH"; 0 = Kindergarten), if any.</param>
/// <param name="MaxGrade">Highest grade the option's name gives, if any.</param>
/// <param name="Basis">Why <paramref name="AsOf"/> is the day it is. Only the wording goes by it.</param>
public record OptionLimits( GradeBand Bands, DateTime AsOf, int? MinAge = null, int? MaxAge = null, int? MinGrade = null, int? MaxGrade = null, EligibilityBasis Basis = EligibilityBasis.EventStart );

/// <summary>Why a person may not register for an option.</summary>
public enum EligibilityProblem
{
    None = 0,
    /// <summary>Not in a band the option is open to.</summary>
    Band = 2,
    GradeTooLow = 3,
    GradeTooHigh = 4,
    TooYoung = 5,
    TooOld = 6
}

/// <summary>Where a person stands for one option, on the day it is judged on.</summary>
/// <param name="Band">Their band that day. For a person whose grade is unknown: the student bands the option is open to, as they are taken for one of its students.</param>
/// <param name="Grade">Their school grade that day (0 = Kindergarten, 12 for the class that has just graduated), if they are a student with a grade on file.</param>
/// <param name="Age">Their age that day, when a birth date is on file.</param>
/// <param name="IsGradeUnknown">
/// A child with no grade on file, or a person of 18 or 19 with none for a student option for
/// 18 and over. A student option takes them unchecked (the family picks the camp for the grade
/// they are going into), so being eligible does not mean the option fits them: nothing may be
/// chosen or suggested for them on the strength of it.
/// </param>
public record CamperStanding( GradeBand Band, int? Grade, int? Age, EligibilityProblem Problem, bool IsGradeUnknown = false )
{
    public bool IsEligible => Problem == EligibilityProblem.None;
}
