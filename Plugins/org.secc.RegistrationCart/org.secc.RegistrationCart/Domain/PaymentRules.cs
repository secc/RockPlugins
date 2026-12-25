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
/// <param name="MinimumInitialPayment">Rock's Minimum Initial Payment for the registration (null or zero = pay in full).</param>
/// <param name="DefaultPayment">Rock's Default Payment for the registration (null or zero = the full amount).</param>
public readonly record struct LinePayment(int LineItemId, decimal AmountDue, decimal? MinimumInitialPayment, decimal? DefaultPayment)
{
    /// <summary>
    /// The least that must be paid for this line now: Rock's minimum, never more than the line owes.
    /// A minimum of zero counts as none, so the line is paid in full: only a line that owes
    /// nothing is checked out without a payment.
    /// </summary>
    public decimal MinimumDue
    {
        get
        {
            var minimum = PaymentRules.Cents(MinimumInitialPayment ?? 0m);
            return minimum > 0m ? Math.Min(Owed, minimum) : Owed;
        }
    }

    /// <summary>
    /// The amount offered first for this line: Rock's default payment, kept between the minimum and
    /// what the line owes. A default of zero counts as none, as on Rock's registration page, so
    /// the full amount is offered.
    /// </summary>
    public decimal DefaultDue => PaymentRules.Cents(Math.Min(Owed, Math.Max(MinimumDue, DefaultPayment > 0m ? DefaultPayment.Value : Owed)));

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

    /// <summary>
    /// The least the cart may pay now: the sum of each line's minimum. Above zero whenever the
    /// cart owes something, so <see cref="IsAllowed"/> refuses a checkout that pays nothing then.
    /// </summary>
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
    /// <param name="shownTotal">The cart total the family is shown, when it is known. A line that
    /// nets below zero (a negative extra larger than its price) lowers that total but owes
    /// nothing here, so the lines can add up to more: the charge is never more than was shown.</param>
    public static bool IsAllowed(decimal amount, IEnumerable<LinePayment> lines, decimal? shownTotal = null)
    {
        var list = lines.ToList();
        var cents = Cents(amount);
        var most = Total(list);
        if (shownTotal.HasValue)
            most = Math.Min(most, Cents(shownTotal.Value));

        return cents >= MinimumDue(list) && cents <= most;
    }

    /// <summary>
    /// Splits <paramref name="amount"/> across the lines. Every line gets its minimum first; what
    /// is left is shared evenly between the lines that still owe something. A line never gets
    /// more than it owes: what it cannot take is shared between the others. Cents that do not
    /// divide evenly go one each to the lines added first.
    /// The amounts add up to <paramref name="amount"/>, which must be allowed
    /// (<see cref="IsAllowed"/>). Lines that get nothing are left out.
    /// </summary>
    public static IReadOnlyDictionary<int, decimal> Allocate(decimal amount, IEnumerable<LinePayment> lines)
    {
        var list = lines.OrderBy(l => l.LineItemId).ToList();
        if (!IsAllowed(amount, list))
            throw new ArgumentOutOfRangeException(nameof(amount), "The amount is less than the cart's minimum or more than its total.");

        // Whole cents, so the checkout page (which shows the split) can do the same sums exactly.
        var paid = list.ToDictionary(l => l.LineItemId, l => ToCents(l.MinimumDue));
        var owed = list.ToDictionary(l => l.LineItemId, l => ToCents(l.Owed));
        var left = ToCents(amount) - paid.Values.Sum();

        while (left > 0)
        {
            var open = list.Select(l => l.LineItemId).Where(id => paid[id] < owed[id]).ToList();
            var share = left / open.Count;
            if (share == 0)
            {
                foreach (var id in open.Take((int)left))
                    paid[id]++;
                break;
            }

            foreach (var id in open)
            {
                var more = Math.Min(share, owed[id] - paid[id]);
                paid[id] += more;
                left -= more;
            }
        }

        return paid.Where(p => p.Value > 0).ToDictionary(p => p.Key, p => p.Value / 100m);
    }

    /// <summary>
    /// Whether the partial payment still goes to the registrations the shopper saw. The page
    /// includes zero shares (e.g. wait-listed campers), which have no payment detail in Rock.
    /// </summary>
    public static bool MatchesAllocation(IReadOnlyDictionary<int, decimal>? shown, IReadOnlyDictionary<int, decimal> allocation) =>
        shown != null && shown.Count(p => p.Value != 0m) == allocation.Count
        && allocation.All(p => shown.TryGetValue(p.Key, out var amount) && amount == p.Value);

    internal static decimal Cents(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);

    private static long ToCents(decimal value) => (long)(Cents(value) * 100m);
}
