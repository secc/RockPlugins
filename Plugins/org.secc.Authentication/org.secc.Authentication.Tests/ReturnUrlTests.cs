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
using Xunit;

namespace org.secc.Authentication.Tests
{
    /// <summary>
    /// ReturnUrl.IsLocal for paths, URLs on this Rock instance and URLs that leave it.
    /// </summary>
    public class ReturnUrlTests
    {
        private static readonly Uri _requestUrl = new Uri( "https://www.example.org/smslogin?returnurl=x" );

        private static bool IsLocal( string url )
        {
            return ReturnUrl.IsLocal( url, _requestUrl, host => host == "rock.example.org" );
        }

        [Theory]
        [InlineData( "/" )]
        [InlineData( "/page/12" )]
        [InlineData( "/page/12?Item=3&Tab=a%20b#top" )]
        [InlineData( "/page/12?Name=a b" )]
        [InlineData( "/OAuth/Authorize?client_id=abc&redirect_uri=https%3A%2F%2Fapp.example.com%2Fcb&state=x" )]
        [InlineData( "https://www.example.org/page/12" )]
        [InlineData( "http://WWW.EXAMPLE.ORG/page/12" )]
        [InlineData( "https://www.example.org:8443/page/12" )]
        [InlineData( "https://rock.example.org/page/12" )]
        public void UrlOnThisRockInstance_IsLocal( string url )
        {
            Assert.True( IsLocal( url ) );
        }

        [Theory]
        [InlineData( null )]
        [InlineData( "" )]
        [InlineData( "   " )]
        [InlineData( "https://evil.example/phish" )]
        [InlineData( "http://evil.example" )]
        [InlineData( "//evil.example/phish" )]
        [InlineData( "/\\evil.example" )]
        [InlineData( "\\\\evil.example" )]
        [InlineData( "/\t/evil.example" )]
        [InlineData( "/\n/evil.example" )]
        [InlineData( " /page/12" )]
        [InlineData( "https://www.example.org@evil.example/" )]
        [InlineData( "https://www.example.org.evil.example/" )]
        [InlineData( "https://evilwww.example.org/" )]
        [InlineData( "javascript:alert(1)" )]
        [InlineData( "data:text/html,x" )]
        [InlineData( "ftp://www.example.org/file" )]
        [InlineData( "page/12" )]
        [InlineData( "~/page/12" )]
        [InlineData( "evil.example" )]
        public void UrlThatLeavesOrIsNotAUrl_IsNotLocal( string url )
        {
            Assert.False( IsLocal( url ) );
        }

        [Fact]
        public void AbsoluteUrl_WithoutRequestOrDomainLookup_IsNotLocal()
        {
            Assert.False( ReturnUrl.IsLocal( "https://www.example.org/page/12", null, null ) );
            Assert.True( ReturnUrl.IsLocal( "/page/12", null, null ) );
        }
    }
}
