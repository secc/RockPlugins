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
namespace org.secc.RegistrationCart.Domain;

/// <summary>Whether a family member is shown as a child or an adult where the family picks who is going.</summary>
public enum AgeGroup
{
    Child = 0,
    Adult = 1
}

/// <summary>
/// Decides the child or adult label beside each family member. It is only a label: who may
/// register for what is decided by grade band and age elsewhere.
/// </summary>
public static class AgeGroups
{
    /// <summary>The age a person is shown as an adult from.</summary>
    public const int AdultAge = 18;

    public const string DefaultChildLabel = "Child";
    public const string AdultLabel = "Adult";

    /// <summary>
    /// The first of these that is known decides:
    /// 1. a person Rock has locked as a child is a child, whatever their age;
    /// 2. the age from the birth date on file: under 18 is a child, 18 and over an adult;
    /// 3. Rock's age classification, which without a birth date comes from the family role;
    /// 4. a grade on file that has not graduated yet makes a child;
    /// 5. otherwise an adult.
    /// </summary>
    /// <param name="isLockedAsChild">Rock's "locked as child" flag, which staff set on an adult who stays in a child's place.</param>
    /// <param name="age">Age in whole years, null without a birth date.</param>
    /// <param name="isRockChild">Rock's age classification: true for Child, false for Adult, null for Unknown.</param>
    /// <param name="gradeOffset">Rock's grade offset (years until graduation; 0 = 12th grade, negative once graduated).</param>
    public static AgeGroup Classify( bool isLockedAsChild, int? age, bool? isRockChild, int? gradeOffset )
    {
        if ( isLockedAsChild )
        {
            return AgeGroup.Child;
        }

        if ( age.HasValue )
        {
            return age.Value >= AdultAge ? AgeGroup.Adult : AgeGroup.Child;
        }

        if ( isRockChild.HasValue )
        {
            return isRockChild.Value ? AgeGroup.Child : AgeGroup.Adult;
        }

        return gradeOffset >= 0 ? AgeGroup.Child : AgeGroup.Adult;
    }

    /// <summary>The label to show; a blank <paramref name="childLabel"/> means "Child".</summary>
    public static string Label( AgeGroup group, string? childLabel )
    {
        if ( group == AgeGroup.Adult )
        {
            return AdultLabel;
        }

        return string.IsNullOrWhiteSpace( childLabel ) ? DefaultChildLabel : childLabel!.Trim();
    }
}
