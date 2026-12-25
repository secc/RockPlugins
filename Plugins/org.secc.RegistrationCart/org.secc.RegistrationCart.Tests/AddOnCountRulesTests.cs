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
using System.Linq;
using org.secc.RegistrationCart.Domain;
using Xunit;

namespace org.secc.RegistrationCart.Tests;

public class AddOnCountRulesTests
{
    [Theory]
    [InlineData(null, null)]
    [InlineData(0, null)]
    [InlineData(-2, null)]
    [InlineData(3, 3)]
    public void A_blank_zero_or_negative_number_means_no_rule(int? saved, int? expected)
    {
        Assert.Equal(expected, AddOnCountRules.Normalize(saved));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    public void A_template_without_a_number_takes_any_count(int? templateCount)
    {
        Assert.Null(AddOnCountRules.Required(templateCount, 15));
        Assert.Null(AddOnCountRules.Problem(templateCount, 15, 0, "Track Times"));
        Assert.Null(AddOnCountRules.Problem(templateCount, 15, 7, "Track Times"));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void Fewer_than_the_number_is_refused(int chosen)
    {
        Assert.Equal($"Track Times: please choose exactly 3. You have chosen {chosen}.", AddOnCountRules.Problem(3, 15, chosen, "Track Times"));
    }

    [Theory]
    [InlineData(4)]
    [InlineData(15)]
    public void More_than_the_number_is_refused(int chosen)
    {
        Assert.Equal($"Track Times: please choose exactly 3. You have chosen {chosen}.", AddOnCountRules.Problem(3, 15, chosen, "Track Times"));
    }

    [Fact]
    public void Exactly_the_number_is_accepted()
    {
        Assert.Null(AddOnCountRules.Problem(3, 15, 3, "Track Times"));
        Assert.Null(AddOnCountRules.Problem(3, 3, 3, "Track Times"));
    }

    [Fact]
    public void The_number_is_whatever_staff_saved()
    {
        Assert.Null(AddOnCountRules.Problem(2, 15, 2, "Track Times"));
        Assert.NotNull(AddOnCountRules.Problem(2, 15, 3, "Track Times"));
        Assert.Null(AddOnCountRules.Problem(4, 15, 4, "Track Times"));
        Assert.NotNull(AddOnCountRules.Problem(4, 15, 3, "Track Times"));
    }

    [Fact]
    public void A_camper_with_fewer_left_must_choose_all_of_those()
    {
        Assert.Equal(2, AddOnCountRules.Required(3, 2));
        Assert.Null(AddOnCountRules.Problem(3, 2, 2, "Track Times"));
        Assert.Equal("Track Times: only 2 still available, so please choose exactly 2. You have chosen 1.", AddOnCountRules.Problem(3, 2, 1, "Track Times"));
    }

    [Fact]
    public void A_camper_with_none_left_can_still_register()
    {
        Assert.Equal(0, AddOnCountRules.Required(3, 0));
        Assert.Null(AddOnCountRules.Problem(3, 0, 0, "Track Times"));
        Assert.Equal("Track Times: none are still available. Please remove the ones chosen.", AddOnCountRules.Problem(3, 0, 1, "Track Times"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void A_template_without_a_fee_term_says_extras(string? term)
    {
        Assert.Equal("Extras: please choose exactly 3. You have chosen 1.", AddOnCountRules.Problem(3, 15, 1, term));
    }

    [Theory]
    [InlineData(false, 5, 5)]   // a list: every open item can be chosen
    [InlineData(false, 0, 0)]
    [InlineData(true, 5, 1)]    // "choose one": one at most
    [InlineData(true, 0, 0)]
    [InlineData(false, -1, 0)]
    public void A_fee_adds_what_a_camper_could_choose_from_it(bool chooseOne, int openItems, int expected)
    {
        Assert.Equal(expected, AddOnCountRules.Choosable(chooseOne, openItems));
    }

    /// <summary>A Southeast Kids template: each track time is its own optional one-item fee.</summary>
    private static FeeChoices[] Tracks(int open, int chosen) =>
        Enumerable.Range(0, 15).Select(i => new FeeChoices(false, false, i < open ? 1 : 0, i < chosen ? 1 : 0)).ToArray();

    [Theory]
    [InlineData(2, false)]
    [InlineData(3, true)]
    [InlineData(4, false)]
    public void A_kids_camper_needs_exactly_three_track_times(int chosen, bool accepted)
    {
        Assert.Equal(accepted, AddOnCountRules.Problem(3, Tracks(open: 15, chosen: chosen), "Track Times") == null);
    }

    [Fact]
    public void Track_times_that_sold_out_lower_the_number_only_when_fewer_than_it_are_left()
    {
        Assert.NotNull(AddOnCountRules.Problem(3, Tracks(open: 4, chosen: 2), "Track Times"));
        Assert.Null(AddOnCountRules.Problem(3, Tracks(open: 2, chosen: 2), "Track Times"));
    }

    [Fact]
    public void A_fee_that_is_always_added_is_not_counted()
    {
        var fees = Tracks(open: 15, chosen: 3).Append(new FeeChoices(IsAlwaysAdded: true, IsChooseOne: false, OpenItems: 1, ChosenItems: 1));

        Assert.Null(AddOnCountRules.Problem(3, fees, "Track Times"));
    }

    [Fact]
    public void A_choose_one_fee_counts_once_however_many_items_it_has()
    {
        // Two choose-one fees with four items each: two is the most a camper could choose.
        var fees = new[] { new FeeChoices(false, true, 4, 1), new FeeChoices(false, true, 4, 1) };

        Assert.Null(AddOnCountRules.Problem(3, fees, "Sessions"));
        Assert.Equal("Sessions: only 2 still available, so please choose exactly 2. You have chosen 1.",
            AddOnCountRules.Problem(3, new[] { new FeeChoices(false, true, 4, 1), new FeeChoices(false, true, 4, 0) }, "Sessions"));
    }

    [Fact]
    public void A_template_without_a_number_ignores_its_fees()
    {
        Assert.Null(AddOnCountRules.Problem(null, Tracks(open: 15, chosen: 9), "Track Times"));
    }

    [Theory]
    [InlineData(null, 2, true)]     // no rule: nothing to check
    [InlineData(3, 0, true)]        // the Kids templates: no required fees
    [InlineData(2, 2, true)]
    [InlineData(1, 2, false)]       // two required fees each take a choice: 1 could never be met
    public void Staff_cannot_save_a_number_below_the_required_fees(int? count, int requiredFees, bool accepted)
    {
        Assert.Equal(accepted, AddOnCountRules.SettingProblem(count, requiredFees, "Sessions") == null);
    }
}
