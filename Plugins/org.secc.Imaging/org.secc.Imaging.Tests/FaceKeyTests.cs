using System;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Azure.CognitiveServices.Vision.Face;
using org.secc.Imaging.AI;
using org.secc.Imaging.Components;
using Rock.Attribute;
using Rock.Field.Types;
using Rock.Security;
using Xunit;

namespace org.secc.Imaging.Tests
{
    /// <summary>
    /// The Microsoft Face Subscription Key setting is an encrypted text field, and FaceCrop
    /// decrypts it before building the Face client. No test sends a request anywhere: the
    /// client's credentials are applied to a local HttpRequestMessage that is never sent.
    /// </summary>
    public class FaceKeyTests
    {
        private const string Endpoint = "https://localhost/";
        private const string NotSetMessage = "The Microsoft Face Subscription Key is not set. Enter it in Component Settings.";

        private static Func<string, string> Settings( string subscriptionKey )
        {
            return key => key == "Endpoint" ? Endpoint : key == "SubscriptionKey" ? subscriptionKey : null;
        }

        [Fact]
        public void SubscriptionKey_IsEncryptedTextField()
        {
            var attribute = typeof( MicrosoftFaceSettings )
                .GetCustomAttributes( typeof( FieldAttribute ), true )
                .Cast<FieldAttribute>()
                .Single( a => a.Key == "SubscriptionKey" );

            Assert.Equal( typeof( EncryptedTextFieldType ).FullName, attribute.FieldTypeClass );
        }

        [Fact]
        public async Task Constructor_SendsDecryptedKey()
        {
            var storedValue = Encryption.EncryptString( "test-key" );
            Assert.NotEqual( "test-key", storedValue );

            var crop = new FaceCrop( Settings( storedValue ) );

            var client = ( FaceClient ) crop.faceClient;
            Assert.Equal( Endpoint, client.Endpoint );

            using ( var request = new HttpRequestMessage( HttpMethod.Get, Endpoint ) )
            {
                await client.Credentials.ProcessHttpRequestAsync( request, CancellationToken.None );
                Assert.Equal( "test-key", request.Headers.GetValues( "Ocp-Apim-Subscription-Key" ).Single() );
            }
        }

        [Fact]
        public void Constructor_LegacyPlainValue_Throws()
        {
            // The 5th character is a digit, so the decrypt attempt fails cheaply.
            var ex = Assert.Throws<InvalidOperationException>( () => new FaceCrop( Settings( "0123456789abcdef0123456789abcdef" ) ) );
            Assert.Equal( NotSetMessage, ex.Message );
        }

        [Theory]
        [InlineData( null, false )]
        [InlineData( "", false )]
        [InlineData( "   ", false )]
        [InlineData( "   ", true )]
        public void Constructor_BlankOrNull_Throws( string value, bool encrypt )
        {
            var storedValue = encrypt ? Encryption.EncryptString( value ) : value;

            var ex = Assert.Throws<InvalidOperationException>( () => new FaceCrop( Settings( storedValue ) ) );
            Assert.Equal( NotSetMessage, ex.Message );
        }
    }
}
