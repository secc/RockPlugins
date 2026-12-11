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
using org.secc.Cms.Utility;
using Rock.Communication;
using Xunit;

namespace org.secc.Cms.Tests
{
    /// <summary>
    /// ContactFormInput.CleanName and ContactFormInput.TryGetEmail for the values the Contact Group Leaders form posts.
    /// </summary>
    public class ContactFormInputTests
    {
        [Theory]
        [InlineData( "Ann", "Ann" )]
        [InlineData( "Mary Ann", "Mary Ann" )]
        [InlineData( "O'Brien-Smith", "O'Brien-Smith" )]
        [InlineData( "José", "José" )]
        [InlineData( " Ann ", " Ann " )]
        [InlineData( "", "" )]
        [InlineData( "Ann\u2028Smith", "Ann\u2028Smith" )]
        public void CleanName_KeepsNamesWithoutBracesOrControlCharacters( string name, string expected )
        {
            Assert.Equal( expected, ContactFormInput.CleanName( name ) );
        }

        [Theory]
        [InlineData( "{Ann}", "Ann" )]
        [InlineData( "A{n}n", "Ann" )]
        [InlineData( "{{ Ann }}", " Ann " )]
        [InlineData( "{% Ann %}", "% Ann %" )]
        [InlineData( "{{{Ann}}}", "Ann" )]
        [InlineData( "{", "" )]
        [InlineData( "}", "" )]
        [InlineData( "}{", "" )]
        public void CleanName_RemovesEveryBrace( string name, string expected )
        {
            var cleaned = ContactFormInput.CleanName( name );

            Assert.Equal( expected, cleaned );
            Assert.DoesNotContain( "{", cleaned );
            Assert.DoesNotContain( "}", cleaned );
        }

        [Theory]
        [InlineData( "Ann\r\nSmith", "AnnSmith" )]
        [InlineData( "Ann\rSmith", "AnnSmith" )]
        [InlineData( "Ann\nSmith", "AnnSmith" )]
        [InlineData( "Ann\tSmith", "AnnSmith" )]
        [InlineData( "Mary Ann\r\n", "Mary Ann" )]
        [InlineData( "\u0000Ann\u001F", "Ann" )]
        [InlineData( "Ann\u0085Smith", "AnnSmith" )]
        [InlineData( "{Ann}\r\n{{ Smith }}", "Ann Smith " )]
        public void CleanName_RemovesControlCharacters( string name, string expected )
        {
            var cleaned = ContactFormInput.CleanName( name );

            Assert.Equal( expected, cleaned );
            Assert.DoesNotContain( cleaned, c => char.IsControl( c ) );
        }

        [Fact]
        public void CleanName_NullReturnsEmpty()
        {
            Assert.Equal( string.Empty, ContactFormInput.CleanName( null ) );
        }

        [Theory]
        [InlineData( "ann@example.com", "ann@example.com" )]
        [InlineData( "  ann@example.com  ", "ann@example.com" )]
        [InlineData( "o'brien@example.com", "o'brien@example.com" )]
        [InlineData( "ann.smith+groups@mail.example.org", "ann.smith+groups@mail.example.org" )]
        public void TryGetEmail_AcceptsValidAddresses( string value, string expected )
        {
            string email;

            Assert.True( ContactFormInput.TryGetEmail( value, out email ) );
            Assert.Equal( expected, email );
        }

        [Theory]
        [InlineData( "a{b}@example.com" )]
        [InlineData( "{ann}@example.com" )]
        [InlineData( "ann{@example.com" )]
        [InlineData( "ann}@example.com" )]
        public void TryGetEmail_RejectsBracesThatRockAcceptsAsEmail( string value )
        {
            // Rock's own check accepts these, so the brace rule is what refuses them.
            Assert.True( EmailAddressFieldValidator.IsValid( value ) );

            string email;

            Assert.False( ContactFormInput.TryGetEmail( value, out email ) );
            Assert.Equal( string.Empty, email );
        }

        [Theory]
        [InlineData( "\"a,b\"@example.com" )]
        [InlineData( "\"a;b\"@example.com" )]
        [InlineData( "\"ann\"@example.com" )]
        [InlineData( "  \"ann\"@example.com  " )]
        public void TryGetEmail_RejectsQuotesThatRockAcceptsAsEmail( string value )
        {
            // Rock's own check accepts these, so the quote rule is what refuses them.
            Assert.True( EmailAddressFieldValidator.IsValid( value ) );

            string email;

            Assert.False( ContactFormInput.TryGetEmail( value, out email ) );
            Assert.Equal( string.Empty, email );
        }

        [Theory]
        [InlineData( "ann@[192.168.0.1]" )]
        [InlineData( "ann@[1.1.1.x:y],bob@example.org,z@[1.1.1.1]" )]
        [InlineData( "ann@[1.1.1.x:y;z]" )]
        [InlineData( "  ann@[192.168.0.1]  " )]
        public void TryGetEmail_RejectsBracketedDomainsThatRockAcceptsAsEmail( string value )
        {
            // Rock's own check accepts these, so the bracket rule is what refuses them.
            Assert.True( EmailAddressFieldValidator.IsValid( value ) );

            string email;

            Assert.False( ContactFormInput.TryGetEmail( value, out email ) );
            Assert.Equal( string.Empty, email );
        }

        [Theory]
        [InlineData( null )]
        [InlineData( "" )]
        [InlineData( "   " )]
        [InlineData( "ann" )]
        [InlineData( "ann@" )]
        [InlineData( "@example.com" )]
        [InlineData( "ann example@example.com" )]
        [InlineData( "ann@example.com, bob@example.com" )]
        [InlineData( "{{ Email }}" )]
        public void TryGetEmail_RejectsAddressesRockRejects( string value )
        {
            string email;

            Assert.False( ContactFormInput.TryGetEmail( value, out email ) );
            Assert.Equal( string.Empty, email );
        }
    }
}
