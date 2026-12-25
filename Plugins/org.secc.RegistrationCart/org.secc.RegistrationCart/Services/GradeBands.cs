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
using System.Linq;
using Rock;
using Rock.Model;
using org.secc.RegistrationCart.Domain;
using org.secc.RegistrationCart.Domain.Pricing;

namespace org.secc.RegistrationCart.Services
{
    /// <summary>
    /// Maps Rock's grade offset (years until high-school graduation, 0 = senior) to the
    /// cart's coarse bands. Adults get their own band so non-camp offerings (retreats,
    /// classes, events) can sell to grown-ups; a child with no grade on file is None.
    /// Who may register for an option is judged on the day it starts, or with no event date at
    /// the start of the coming school year (<see cref="Standing"/>).
    /// </summary>
    public static class GradeBands
    {
        private static readonly EligibilityService Eligibility = new EligibilityService();

        public static GradeBand FromGradeOffset( int? gradeOffset, bool isChild ) =>
            EligibilityService.BandForGradeOffset( gradeOffset, isChild );

        /// <summary>The person's band today. What they may register for goes by <see cref="Standing"/>.</summary>
        public static GradeBand ForPerson( Person person )
        {
            if ( person == null )
            {
                return GradeBand.None;
            }

            return FromGradeOffset( person.GradeOffset, EligibilityService.IsChildOn( Facts( person ), RockDateTime.Today ) );
        }

        private static CamperFacts Facts( Person person ) =>
            new CamperFacts( person.GraduationYear, person.BirthDate, person.AgeClassification == AgeClassification.Child, person.IsLockedAsChild );

        /// <summary>
        /// Where the person stands for an option on the day it is judged on: their band, grade
        /// and age that day, and whether they may register (see <see cref="EligibilityService.Check"/>).
        /// Grades move up on Rock's Grade Transition Date.
        /// </summary>
        public static CamperStanding Standing( Person person, OptionLimits option ) =>
            Eligibility.Check( Facts( person ), option, Transition() );

        /// <summary>
        /// Rock's own reading of the Grade Transition Date global attribute; only its month and
        /// day are used.
        /// </summary>
        public static GradeTransition Transition()
        {
            var transition = PersonService.GetCurrentGraduationDate();
            return new GradeTransition( transition.Month, transition.Day );
        }

        /// <summary>Why the person can't be registered for the option, in words for the family.</summary>
        public static string Refusal( Person person, string optionName, OptionLimits option, CamperStanding standing )
        {
            // An option with no event date is judged at the start of the coming school year, so
            // there is no "when it starts" to give; an age is then given with the day it is for.
            var isLater = option.AsOf.Date > RockDateTime.Today;
            var isSchoolYear = isLater && option.Basis == EligibilityBasis.SchoolYear;
            var when = isSchoolYear ? " this coming school year" : isLater ? " when it starts" : "";
            var ageWhen = isSchoolYear ? $" on {option.AsOf:MMMM d, yyyy}" : when;
            switch ( standing.Problem )
            {
                case EligibilityProblem.None:
                    return null;
                case EligibilityProblem.GradeTooLow:
                case EligibilityProblem.GradeTooHigh:
                    return $"{person.FullName} {( isLater ? "will be" : "is" )} in {GradeName( standing.Grade.Value )}{when}, so they are not eligible for {optionName}.";
                case EligibilityProblem.TooYoung:
                    return $"{person.FullName} {( isLater ? "will be" : "is" )} {standing.Age}{ageWhen}. {optionName} is for ages {option.MinAge} and over.";
                case EligibilityProblem.TooOld:
                    return $"{person.FullName} {( isLater ? "will be" : "is" )} {standing.Age}{ageWhen}. {optionName} is for ages {option.MaxAge} and under.";
                default:
                    return standing.Band == GradeBand.None
                        ? $"{person.FullName} is not eligible for {optionName}."
                        : $"{person.FullName} ({Friendly( standing.Band )}{( ( standing.Band & GradeBand.All ) != 0 ? when : "" )}) is not eligible for {optionName}.";
            }
        }

        /// <summary>
        /// Why the answers on the person's registration forms stop them being registered for the
        /// option, in words for the family: what the forms say that their record does not, then
        /// what that makes them for the option. The caller adds what to do about it.
        /// </summary>
        /// <param name="asAnswered">The person as checkout will leave them (<see cref="RegistrationForms.AsAnswered"/>).</param>
        /// <param name="standing">Where <paramref name="asAnswered"/> stands for the option.</param>
        public static string AnswerRefusal( Person person, Person asAnswered, string optionName, OptionLimits option, CamperStanding standing )
        {
            var refusal = Refusal( person, optionName, option, standing );
            var said = new System.Collections.Generic.List<string>();
            if ( asAnswered.BirthDate != person.BirthDate )
            {
                said.Add( $"were born on {asAnswered.BirthDate:MMMM d, yyyy}" );
            }

            if ( asAnswered.GraduationYear != person.GraduationYear )
            {
                said.Add( asAnswered.GradeOffset is int offset ? $"are in {GradeName( 12 - offset )} now" : "have no grade" );
            }

            return refusal == null || !said.Any() ? refusal : $"A registration form for {person.FullName} says they {string.Join( " and ", said )}. {refusal}";
        }

        private static string GradeName( int grade ) =>
            grade <= 0 ? "Kindergarten"
            : grade + ( grade == 1 ? "st" : grade == 2 ? "nd" : grade == 3 ? "rd" : "th" ) + " grade";

        /// <summary>A set of bands in words: "all students", "everyone", or the bands listed.</summary>
        public static string Describe( GradeBand bands )
        {
            switch ( bands )
            {
                case GradeBand.None: return "no one";
                case GradeBand.All: return "all students";
                case GradeBand.Everyone: return "everyone";
            }

            var names = new[] { GradeBand.Elementary, GradeBand.MiddleSchool, GradeBand.HighSchool, GradeBand.Adults }
                .Where( b => bands.HasFlag( b ) )
                .Select( b => b == GradeBand.Adults ? "adults" : Friendly( b ) );
            return string.Join( ", ", names );
        }

        public static string Friendly( GradeBand band )
        {
            switch ( band )
            {
                case GradeBand.Elementary: return "Elementary";
                case GradeBand.MiddleSchool: return "Middle School";
                case GradeBand.HighSchool: return "High School";
                case GradeBand.Adults: return "Adult";
                case GradeBand.All: return "All students";
                case GradeBand.Everyone: return "Everyone";
                default: return "Grade not set";
            }
        }
    }
}
