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
/// What the page shown after checkout may say: where the confirmation email goes, and the
/// "what's left to do" section staff word in the Checkout block's settings.
/// </summary>
public static class ConfirmationRules
{
    /// <summary>
    /// Whether Rock emails a registration's confirmation, as its
    /// ProcessSendRegistrationConfirmation task decides: the registration has an address and
    /// its template has a confirmation email. Rock sends to that address whatever the person's
    /// email preference is.
    /// </summary>
    public static bool SendsConfirmationEmail(string? confirmationEmail, string? confirmationEmailTemplate) =>
        !string.IsNullOrWhiteSpace(confirmationEmail) && !string.IsNullOrWhiteSpace(confirmationEmailTemplate);

    /// <summary>The items of a setting typed one per line: trimmed, blank lines dropped.</summary>
    public static List<string> Lines(string? text) =>
        (text ?? "").Split('\n').Select(line => line.Trim()).Where(line => line.Length > 0).ToList();

    /// <summary>
    /// Whether a link typed in a setting may go on the page: a path on this site ("/MyAccount";
    /// ask once Rock has resolved a "~/" path) or an http(s) address. Anything else (a
    /// "javascript:" address, a protocol-relative "//host") is left off.
    /// </summary>
    public static bool IsPageLink(string? url)
    {
        var link = (url ?? "").Trim();
        if (link.StartsWith("/", StringComparison.Ordinal))
        {
            return !link.StartsWith("//", StringComparison.Ordinal) && !link.StartsWith("/\\", StringComparison.Ordinal);
        }

        return Uri.TryCreate(link, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
    }
}
