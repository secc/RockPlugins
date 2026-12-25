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
    /// year that is ending.
    /// </summary>
    public int GraduationYearOn( DateTime date )
    {
        var transition = new DateTime( date.Year, Month, Math.Min( Day, DateTime.DaysInMonth( date.Year, Month ) ) );
        return transition < date.Date ? date.Year + 1 : date.Year;
    }
}

/// <summary>What Rock has on file about a person that decides what they may register for.</summary>
/// <param name="GraduationYear">Rock's graduation year (null = no grade on file).</param>
/// <param name="IsChild">Rock's age classification is Child. Only used without a birth date (see <see cref="EligibilityService.IsChildOn"/>).</param>
/// <param name="IsLockedAsChild">Rock's "lock as child" flag: staff keep this person a child whatever their age.</param>
public record CamperFacts( int? GraduationYear, DateTime? BirthDate, bool IsChild, bool IsLockedAsChild = false );

/// <summary>Who an option is for, and the day that is judged on.</summary>
/// <param name="Bands">The bands staff ticked on the cart's settings page.</param>
/// <param name="AsOf">The day the option starts (today when that is unknown or already past).</param>
/// <param name="MinAge">Youngest age the option's name gives ("18 AND OVER"), if any.</param>
/// <param name="MaxAge">Oldest age the option's name gives ("UNDER 18"), if any.</param>
/// <param name="MinGrade">Lowest grade the option's name gives ("3RD-5TH"; 0 = Kindergarten), if any.</param>
/// <param name="MaxGrade">Highest grade the option's name gives, if any.</param>
public record OptionLimits( GradeBand Bands, DateTime AsOf, int? MinAge = null, int? MaxAge = null, int? MinGrade = null, int? MaxGrade = null );

/// <summary>Why a person may not register for an option.</summary>
public enum EligibilityProblem
{
    None = 0,
    /// <summary>A child with no grade on file: the cart can't tell what they may register for.</summary>
    NoGrade = 1,
    /// <summary>Not in a band the option is open to.</summary>
    Band = 2,
    GradeTooLow = 3,
    GradeTooHigh = 4,
    TooYoung = 5,
    TooOld = 6
}

/// <summary>Where a person stands for one option, on the day it starts.</summary>
/// <param name="Band">Their band that day.</param>
/// <param name="Grade">Their school grade that day (0 = Kindergarten, 12 for the class that has just graduated), if they are a student.</param>
/// <param name="Age">Their age that day, when a birth date is on file.</param>
public record CamperStanding( GradeBand Band, int? Grade, int? Age, EligibilityProblem Problem )
{
    public bool IsEligible => Problem == EligibilityProblem.None;
}
