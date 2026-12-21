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
using Xunit;

namespace org.secc.RegistrationCart.Tests;

public class PaymentRulesTests
{
    private static readonly DateTime June = new(2027, 6, 14);
    private static readonly DateTime July = new(2027, 7, 12);

    // A family's cart: three campers, each camp with a $100 deposit.
    private static readonly LinePayment Kids = new(1, 305m, 100m, 100m, July);
    private static readonly LinePayment MiddleSchool = new(2, 320m, 100m, 100m, June);
    private static readonly LinePayment HighSchool = new(3, 360m, 100m, 100m, null);
    private static readonly LinePayment[] Family = { Kids, MiddleSchool, HighSchool };

    [Fact]
    public void Line_with_no_minimum_must_be_paid_in_full()
    {
        var line = new LinePayment(1, 305m, null, null);

        Assert.Equal(305m, line.MinimumDue);
        Assert.Equal(305m, line.DefaultDue);
    }

    [Theory]
    [InlineData(305, 100, 100)]   // the deposit
    [InlineData(60, 100, 60)]     // a discount code left less than the deposit
    [InlineData(0, 100, 0)]       // wait list, or a code that covers everything
    [InlineData(305, 0, 0)]       // nothing has to be paid now
    [InlineData(305, -5, 0)]
    [InlineData(-10, 100, 0)]
    public void Line_minimum_is_the_deposit_but_never_more_than_it_owes(decimal owed, decimal minimum, decimal expected)
    {
        Assert.Equal(expected, new LinePayment(1, owed, minimum, null).MinimumDue);
    }

    [Theory]
    [InlineData(305, 100, 150, 150)]
    [InlineData(305, 100, 50, 100)]    // a default under the minimum is raised to it
    [InlineData(305, 100, 500, 305)]   // and one over the total is the total
    [InlineData(305, 100, null, 305)]  // no default: pay in full
    [InlineData(305, null, 100, 305)]  // no minimum: nothing less than the total can be paid
    public void Line_default_stays_between_its_minimum_and_what_it_owes(decimal owed, int? minimum, int? defaultPayment, decimal expected)
    {
        Assert.Equal(expected, new LinePayment(1, owed, minimum, defaultPayment).DefaultDue);
    }

    [Fact]
    public void Cart_minimum_is_the_sum_of_each_lines_minimum()
    {
        Assert.Equal(985m, PaymentRules.Total(Family));
        Assert.Equal(300m, PaymentRules.MinimumDue(Family));
        Assert.Equal(300m, PaymentRules.DefaultPayment(Family));
        Assert.True(PaymentRules.AllowsPartialPayment(Family));
    }

    [Fact]
    public void Cart_with_no_minimums_cannot_be_part_paid()
    {
        var lines = new[] { new LinePayment(1, 305m, null, null), new LinePayment(2, 50m, null, null) };

        Assert.False(PaymentRules.AllowsPartialPayment(lines));
        Assert.True(PaymentRules.IsAllowed(355m, lines));
        Assert.False(PaymentRules.IsAllowed(354.99m, lines));
    }

    [Theory]
    [InlineData(299.99, false)]
    [InlineData(300, true)]
    [InlineData(500, true)]
    [InlineData(985, true)]
    [InlineData(985.01, false)]
    [InlineData(300.004, true)]   // a browser number that isn't quite the cents it shows
    [InlineData(0, false)]
    public void Amount_must_be_between_the_minimum_and_the_total(decimal amount, bool allowed)
    {
        Assert.Equal(allowed, PaymentRules.IsAllowed(amount, Family));
    }

    [Fact]
    public void Free_cart_is_paid_with_nothing()
    {
        var lines = new[] { new LinePayment(1, 0m, 100m, 100m) };

        Assert.True(PaymentRules.IsAllowed(0m, lines));
        Assert.Empty(PaymentRules.Allocate(0m, lines));
    }

    [Fact]
    public void Deposit_gives_each_line_its_minimum()
    {
        var paid = PaymentRules.Allocate(300m, Family);

        Assert.Equal(100m, paid[1]);
        Assert.Equal(100m, paid[2]);
        Assert.Equal(100m, paid[3]);
    }

    [Fact]
    public void Paying_in_full_gives_each_line_all_it_owes()
    {
        var paid = PaymentRules.Allocate(985m, Family);

        Assert.Equal(305m, paid[1]);
        Assert.Equal(320m, paid[2]);
        Assert.Equal(360m, paid[3]);
    }

    [Fact]
    public void Extra_over_the_minimums_pays_the_earliest_camp_first()
    {
        // 300 of minimums, then 220 more pays off the June camp, and 80 goes to July's.
        var paid = PaymentRules.Allocate(600m, Family);

        Assert.Equal(320m, paid[2]);
        Assert.Equal(180m, paid[1]);
        Assert.Equal(100m, paid[3]);   // no date: paid down last
    }

    [Fact]
    public void Lines_with_the_same_date_are_paid_in_the_order_they_were_added()
    {
        var lines = new[] { new LinePayment(8, 200m, 50m, 50m, June), new LinePayment(7, 200m, 50m, 50m, June) };

        var paid = PaymentRules.Allocate(250m, lines);

        Assert.Equal(200m, paid[7]);
        Assert.Equal(50m, paid[8]);
    }

    [Theory]
    [InlineData(300)]
    [InlineData(300.01)]
    [InlineData(457.33)]
    [InlineData(984.99)]
    [InlineData(985)]
    public void Allocation_adds_up_to_the_amount_and_respects_each_line(decimal amount)
    {
        var paid = PaymentRules.Allocate(amount, Family);

        Assert.Equal(amount, paid.Values.Sum());
        Assert.All(Family, line =>
        {
            Assert.InRange(paid[line.LineItemId], line.MinimumDue, line.Owed);
        });
    }

    [Fact]
    public void Changed_event_order_requires_review_even_when_the_total_and_minimum_are_unchanged()
    {
        var shown = PaymentRules.Allocate(600m, Family);
        var rescheduled = new[] { Kids with { EventStart = June.AddDays(-1) }, MiddleSchool, HighSchool };
        var current = PaymentRules.Allocate(600m, rescheduled);

        Assert.False(PaymentRules.MatchesAllocation(shown, current));
        Assert.True(PaymentRules.MatchesAllocation(current, current));
        Assert.False(PaymentRules.MatchesAllocation(null, current));
    }

    [Fact]
    public void Split_preview_includes_zero_shares_but_only_paying_lines_get_details()
    {
        var lines = new[] { Kids, new LinePayment(2, 50m, 0m, 0m), new LinePayment(3, 0m, 100m, 100m) };
        var paid = PaymentRules.Allocate(100m, lines);
        var shown = new Dictionary<int, decimal> { [1] = 100m, [2] = 0m, [3] = 0m };

        Assert.True(PaymentRules.MatchesAllocation(shown, paid));
        shown[2] = 0.01m;
        Assert.False(PaymentRules.MatchesAllocation(shown, paid));
    }

    [Fact]
    public void Pay_later_leaves_the_full_balance_without_any_payment_details()
    {
        var lines = new[] { new LinePayment(1, 305m, 0m, 0m) };

        Assert.True(PaymentRules.AllowsPartialPayment(lines));
        Assert.True(PaymentRules.IsAllowed(0m, lines));
        Assert.Empty(PaymentRules.Allocate(0m, lines));
        Assert.False(PaymentRules.IsAllowed(-0.01m, lines));
    }

    [Fact]
    public void Pay_order_is_earliest_camp_first_then_undated_lines()
    {
        Assert.Equal(new[] { 2, 1, 3 }, PaymentRules.PayOrder(Family));
    }

    [Fact]
    public void Lines_that_get_nothing_are_left_out()
    {
        var lines = new[] { Kids, new LinePayment(9, 0m, 100m, 100m, June) };   // 9 is on the wait list

        var paid = PaymentRules.Allocate(100m, lines);

        Assert.Equal(new[] { 1 }, paid.Keys);
    }

    [Theory]
    [InlineData(299.99)]
    [InlineData(985.01)]
    public void Amount_outside_the_range_is_refused(decimal amount)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => PaymentRules.Allocate(amount, Family));
    }
}
