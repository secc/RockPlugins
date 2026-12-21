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
/// What one cart line (one registration) owes and how little of it may be paid at checkout.
/// </summary>
/// <param name="LineItemId">The cart line.</param>
/// <param name="AmountDue">The line's price after its discount code; zero on a wait-listed line.</param>
/// <param name="MinimumInitialPayment">Rock's Minimum Initial Payment for the registration (null = pay in full).</param>
/// <param name="DefaultPayment">Rock's Default Payment for the registration (null = the full amount).</param>
/// <param name="EventStart">When the camp starts, when known: the earliest camp is paid down first.</param>
public readonly record struct LinePayment(int LineItemId, decimal AmountDue, decimal? MinimumInitialPayment, decimal? DefaultPayment, DateTime? EventStart = null)
{
    /// <summary>The least that must be paid for this line now: Rock's minimum, never more than the line owes.</summary>
    public decimal MinimumDue => PaymentRules.Cents(Math.Min(Owed, Math.Max(0m, MinimumInitialPayment ?? Owed)));

    /// <summary>The amount offered first for this line: Rock's default payment, kept between the minimum and what the line owes.</summary>
    public decimal DefaultDue => PaymentRules.Cents(Math.Min(Owed, Math.Max(MinimumDue, DefaultPayment ?? Owed)));

    /// <summary>What the line owes, never below zero.</summary>
    public decimal Owed => PaymentRules.Cents(Math.Max(0m, AmountDue));
}

/// <summary>
/// Paying part of a cart at checkout (a deposit), the way Rock's own registration does it per
/// registration: each registration has a minimum initial payment and a default payment, set on
/// its template (or on its instance when the template sets cost on the instance). A cart holds
/// several registrations, so the cart's minimum is the sum of its lines' minimums, and whatever
/// is paid is split so that every line gets at least its own minimum.
/// Pure: no persistence, no Rock.
/// </summary>
public static class PaymentRules
{
    /// <summary>What the cart owes in all.</summary>
    public static decimal Total(IEnumerable<LinePayment> lines) => lines.Sum(l => l.Owed);

    /// <summary>The least the cart may pay now: the sum of each line's minimum.</summary>
    public static decimal MinimumDue(IEnumerable<LinePayment> lines) => lines.Sum(l => l.MinimumDue);

    /// <summary>The amount offered first: the sum of each line's default payment.</summary>
    public static decimal DefaultPayment(IEnumerable<LinePayment> lines) => lines.Sum(l => l.DefaultDue);

    /// <summary>Whether the cart can be checked out for less than its total.</summary>
    public static bool AllowsPartialPayment(IEnumerable<LinePayment> lines)
    {
        var list = lines.ToList();
        return MinimumDue(list) < Total(list);
    }

    /// <summary>
    /// Whether <paramref name="amount"/> may be paid now: no less than the cart's minimum and no
    /// more than its total. Compared in cents, as the amount comes from the browser.
    /// </summary>
    public static bool IsAllowed(decimal amount, IEnumerable<LinePayment> lines)
    {
        var list = lines.ToList();
        var cents = Cents(amount);
        return cents >= MinimumDue(list) && cents <= Total(list);
    }

    /// <summary>
    /// Splits <paramref name="amount"/> across the lines. Every line gets its minimum first; what
    /// is left pays lines down in full, the earliest camp first (lines with no date last, then in
    /// the order they were added), so no camp is left owing while a later one is paid ahead.
    /// The amounts add up to <paramref name="amount"/>, which must be allowed
    /// (<see cref="IsAllowed"/>). Lines that get nothing are left out.
    /// </summary>
    public static IReadOnlyDictionary<int, decimal> Allocate(decimal amount, IEnumerable<LinePayment> lines)
    {
        var list = lines.ToList();
        if (!IsAllowed(amount, list))
            throw new ArgumentOutOfRangeException(nameof(amount), "The amount is less than the cart's minimum or more than its total.");

        var paid = list.ToDictionary(l => l.LineItemId, l => l.MinimumDue);
        var left = Cents(amount) - paid.Values.Sum();

        var byId = list.ToDictionary(l => l.LineItemId);
        foreach (var lineItemId in PayOrder(list))
        {
            if (left <= 0m)
                break;

            var line = byId[lineItemId];
            var more = Math.Min(left, line.Owed - paid[line.LineItemId]);
            paid[line.LineItemId] += more;
            left -= more;
        }

        return paid.Where(p => p.Value > 0m).ToDictionary(p => p.Key, p => p.Value);
    }

    /// <summary>
    /// Whether the partial payment still goes to the registrations the shopper saw. The page
    /// includes zero shares (e.g. wait-listed campers), which have no payment detail in Rock.
    /// </summary>
    public static bool MatchesAllocation(IReadOnlyDictionary<int, decimal>? shown, IReadOnlyDictionary<int, decimal> allocation) =>
        shown != null && shown.Count(p => p.Value != 0m) == allocation.Count
        && allocation.All(p => shown.TryGetValue(p.Key, out var amount) && amount == p.Value);

    /// <summary>
    /// The order lines are paid down in once each has its minimum: the earliest camp first, lines
    /// with no date last, then the order they were added. The checkout page shows the split as
    /// the shopper chooses an amount, so it is given this order rather than working it out again.
    /// </summary>
    public static IReadOnlyList<int> PayOrder(IEnumerable<LinePayment> lines) =>
        lines.OrderBy(l => l.EventStart is null).ThenBy(l => l.EventStart).ThenBy(l => l.LineItemId).Select(l => l.LineItemId).ToList();

    internal static decimal Cents(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);
}
