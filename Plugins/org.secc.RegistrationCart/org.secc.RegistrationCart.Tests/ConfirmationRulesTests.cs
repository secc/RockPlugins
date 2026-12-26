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
using org.secc.RegistrationCart.Domain;
using Xunit;

namespace org.secc.RegistrationCart.Tests;

public class ConfirmationRulesTests
{
    [Fact]
    public void Confirmation_email_goes_out_when_the_registration_has_an_address_and_the_template_an_email()
    {
        Assert.True(ConfirmationRules.SendsConfirmationEmail("parent@example.org", "<p>You're registered.</p>"));
    }

    [Theory]
    [InlineData(null, "<p>You're registered.</p>")] // the payer has no email address
    [InlineData("", "<p>You're registered.</p>")]
    [InlineData("  ", "<p>You're registered.</p>")]
    [InlineData("parent@example.org", null)] // the template sends no confirmation
    [InlineData("parent@example.org", "")]
    [InlineData("parent@example.org", " \r\n ")]
    public void No_confirmation_email_without_an_address_or_a_template(string? email, string? template)
    {
        Assert.False(ConfirmationRules.SendsConfirmationEmail(email, template));
    }

    [Theory]
    [InlineData(1, 1, "A confirmation email is on its way to")]
    [InlineData(3, 3, "3 confirmation emails, one for each registration, are on their way to")] // three campers: Rock sends three
    [InlineData(1, 2, "A confirmation email for 1 of your 2 registrations is on its way to")] // the other template sends none
    [InlineData(2, 3, "Confirmation emails for 2 of your 3 registrations are on their way to")]
    public void The_page_says_how_many_confirmation_emails_are_coming(int sending, int registrations, string expected)
    {
        Assert.Equal(expected, ConfirmationRules.EmailLead(sending, registrations));
    }

    [Fact]
    public void Items_are_one_per_line_without_blank_lines()
    {
        Assert.Equal(new[] { "Medications", "Allergies", "Emergency contact" },
            ConfirmationRules.Lines("Medications\r\n  Allergies  \n\n \r\nEmergency contact\n"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" \r\n ")]
    public void No_items_from_a_blank_setting(string? text)
    {
        Assert.Empty(ConfirmationRules.Lines(text));
    }

    [Theory]
    [InlineData("/MyAccount")]
    [InlineData("/page/3300?tab=medical#allergies")]
    [InlineData("https://www.example.org/profile")]
    [InlineData("  /MyAccount  ")]
    public void Site_paths_and_https_addresses_are_links(string url)
    {
        Assert.True(ConfirmationRules.IsPageLink(url));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("MyAccount")] // not a path: where it led would depend on the page it is shown on
    [InlineData("~/MyAccount")] // the block resolves "~/" first, so "~//example.org" can't pass as a site path
    [InlineData("javascript:alert(1)")]
    [InlineData("data:text/html,x")]
    [InlineData("//example.org/profile")]
    [InlineData("/\\example.org/profile")]
    [InlineData("/\t/example.org/profile")] // a browser drops the tab: "//example.org/profile"
    [InlineData("/\n/example.org/profile")]
    [InlineData("/\t\\example.org/profile")]
    [InlineData("/page\\3300")]
    [InlineData("https://www.example.org/pro\tfile")]
    [InlineData("http://example.org/profile")] // the profile holds medical details: https only
    [InlineData("mailto:office@example.org")]
    public void Anything_else_is_not_a_link(string? url)
    {
        Assert.False(ConfirmationRules.IsPageLink(url));
    }
}
