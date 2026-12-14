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
using System;
using System.Linq;

namespace org.secc.Authentication
{
    /// <summary>
    /// Decides whether a login may redirect to a return URL.
    /// </summary>
    public static class ReturnUrl
    {
        /// <summary>
        /// True when the URL stays on this Rock instance: a path on the current site, or an
        /// http(s) URL whose host is the current request's host or one of Rock's site domains.
        /// </summary>
        /// <param name="url">The URL as it would be sent in the Location header.</param>
        /// <param name="requestUrl">The URL of the current request.</param>
        /// <param name="isSiteDomain">Returns true for a host that is one of Rock's site domains. May be null.</param>
        /// <returns></returns>
        public static bool IsLocal( string url, Uri requestUrl, Func<string, bool> isSiteDomain )
        {
            if ( string.IsNullOrWhiteSpace( url ) )
            {
                return false;
            }

            // Browsers read "\" as "/" and drop tabs and line breaks, so "/\host" and "/<tab>/host" leave the site.
            // Spaces are allowed: a decoded query string can hold them.
            if ( url.Any( c => c == '\\' || char.IsControl( c ) ) )
            {
                return false;
            }

            if ( url[0] == '/' )
            {
                // "//host" is a URL on another host.
                return url.Length == 1 || url[1] != '/';
            }

            Uri uri;
            if ( !Uri.TryCreate( url, UriKind.Absolute, out uri ) || ( uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps ) )
            {
                return false;
            }

            if ( requestUrl != null && string.Equals( uri.Host, requestUrl.Host, StringComparison.OrdinalIgnoreCase ) )
            {
                return true;
            }

            return isSiteDomain != null && isSiteDomain( uri.Host );
        }
    }
}
