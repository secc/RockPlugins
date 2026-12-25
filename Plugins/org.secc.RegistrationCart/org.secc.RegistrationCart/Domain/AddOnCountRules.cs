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

namespace org.secc.RegistrationCart.Domain;

/// <summary>
/// A template's required number of extras: each camper must choose exactly that many of the
/// template's fee items (Southeast Kids camps: exactly 3 track times). Staff set the number per
/// template in the cart's settings; no number means no rule. Fees that are always added
/// (a required single-item fee) are not a choice, so they don't count.
/// </summary>
public static class AddOnCountRules
{
    /// <summary>The number staff saved, or null (no rule) when it is blank, zero or negative.</summary>
    public static int? Normalize(int? count) => count is int n && n > 0 ? n : null;

    /// <summary>
    /// Why staff can't save this number for a template, or null. A required fee the camper
    /// chooses from (not one that is always added) takes one of their choices whatever the
    /// number, so a number below how many of those the template has could never be met.
    /// </summary>
    public static string? SettingProblem(int? count, int requiredFees, string? term)
    {
        if (Normalize(count) is not int n || n >= requiredFees)
            return null;

        var what = string.IsNullOrWhiteSpace(term) ? "Extras" : term!.Trim();
        return $"{what} each camper must choose can't be less than {requiredFees}: this template has {requiredFees} required fees a camper must choose from. Nothing was saved.";
    }

    /// <summary>
    /// How many of one fee's items a camper can still choose: the items open to them (for their
    /// grade band, and not sold out), and one at most when the fee is "choose one".
    /// </summary>
    public static int Choosable(bool chooseOne, int openItems) =>
        chooseOne ? Math.Min(1, Math.Max(0, openItems)) : Math.Max(0, openItems);

    /// <summary>
    /// The number a camper must choose: the template's number, or every item still open to them
    /// when fewer are left (as a required fee whose items are all sold out stops being required,
    /// so a camp with seats left can still be registered for). Null means no rule.
    /// </summary>
    /// <param name="choosable">The sum of <see cref="Choosable"/> over the fees that count.</param>
    public static int? Required(int? templateCount, int choosable) =>
        Normalize(templateCount) is int n ? Math.Min(n, Math.Max(0, choosable)) : null;

    /// <summary>
    /// <see cref="Problem(int?, int, int, string?)"/> for a camper's choices fee by fee. A fee
    /// that is always added is left out of both counts.
    /// </summary>
    public static string? Problem(int? templateCount, IEnumerable<FeeChoices> fees, string? term)
    {
        var counted = fees.Where(f => !f.IsAlwaysAdded).ToList();
        return Problem(templateCount, counted.Sum(f => Choosable(f.IsChooseOne, f.OpenItems)), counted.Sum(f => f.ChosenItems), term);
    }

    /// <summary>
    /// What to tell the family when a camper's choices don't match the required number, or null
    /// when they do (or the template has no rule).
    /// </summary>
    /// <param name="term">What the template calls its fees (Rock's Fee Term), e.g. "Track Times".</param>
    public static string? Problem(int? templateCount, int choosable, int chosen, string? term)
    {
        if (Required(templateCount, choosable) is not int required || chosen == required)
            return null;

        var what = string.IsNullOrWhiteSpace(term) ? "Extras" : term!.Trim();
        if (required == 0)
            return $"{what}: none are still available. Please remove the ones chosen.";

        return required < Normalize(templateCount)
            ? $"{what}: only {required} still available, so please choose exactly {required}. You have chosen {chosen}."
            : $"{what}: please choose exactly {required}. You have chosen {chosen}.";
    }
}

/// <summary>One fee of a template, as one camper sees it.</summary>
/// <param name="IsAlwaysAdded">A required single-item fee: added to every registration, so not a choice.</param>
/// <param name="IsChooseOne">The camper may take one of its items at most.</param>
/// <param name="OpenItems">Its items the camper can have: for their grade band and not sold out for them.</param>
/// <param name="ChosenItems">Its items on the camper's line.</param>
public readonly record struct FeeChoices(bool IsAlwaysAdded, bool IsChooseOne, int OpenItems, int ChosenItems);
