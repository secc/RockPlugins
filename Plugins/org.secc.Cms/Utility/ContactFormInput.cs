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
using Rock.Communication;

namespace org.secc.Cms.Utility
{
    /// <summary>
    /// Reads the name and email a visitor types into the Contact Group Leaders form.
    /// </summary>
    public static class ContactFormInput
    {
        /// <summary>
        /// Returns the name with every '{', '}' and control character (such as a line break or tab) removed.
        /// A null name returns an empty string.
        /// </summary>
        /// <param name="name">The name as typed.</param>
        /// <returns></returns>
        public static string CleanName( string name )
        {
            return new string( ( name ?? string.Empty ).Where( c => c != '{' && c != '}' && !char.IsControl( c ) ).ToArray() );
        }

        /// <summary>
        /// Reads an email address. The address is accepted when, after surrounding whitespace is removed, it passes
        /// Rock's email address check and contains no '{', '}', '"' or '['.
        /// </summary>
        /// <param name="value">The email address as typed.</param>
        /// <param name="email">The trimmed address when it is accepted; otherwise an empty string.</param>
        /// <returns>True when the address is accepted.</returns>
        public static bool TryGetEmail( string value, out string email )
        {
            var trimmed = ( value ?? string.Empty ).Trim();
            if ( trimmed.IndexOfAny( new[] { '{', '}', '"', '[' } ) >= 0 || !EmailAddressFieldValidator.IsValid( trimmed ) )
            {
                email = string.Empty;
                return false;
            }

            email = trimmed;
            return true;
        }
    }
}
