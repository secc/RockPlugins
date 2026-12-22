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
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Security.Cryptography.Xml;
using System.Text;
using System.Text.RegularExpressions;
using System.Web;
using System.Xml;
using Rock.Attribute;
using Rock.Field.Types;
using Rock.Model;
using Rock.Security;
using RockWeb.Plugins.org_secc.Security;
using Xunit;

namespace org.secc.Security.Tests
{
    /// <summary>
    /// The Church Online SSO Key and the WellRight Certificate Password are encrypted text settings
    /// shown as password boxes, and the blocks decrypt them before use.
    /// </summary>
    public class EncryptedSettingTests
    {
        private const string SsoKey = "test-sso-key";
        private const string RedirectUrl = "https://localhost/church";
        private const string ErrorText = "Error building authentication code for Church Online";

        #region Setting declarations

        [Theory]
        [InlineData( typeof( ChurchOnlineRedirect ), "SSOKey" )]
        [InlineData( typeof( WellrightRedirect ), "CertificatePassword" )]
        public void Setting_IsEncryptedTextField( Type blockType, string key )
        {
            // Single: no other setting, such as a plain text field, carries the key.
            var attribute = SettingAttributes( blockType, key ).Single();

            Assert.IsType<EncryptedTextFieldAttribute>( attribute );
            Assert.Equal( typeof( EncryptedTextFieldType ).FullName, attribute.FieldTypeClass );
        }

        [Theory]
        [InlineData( typeof( ChurchOnlineRedirect ), "SSOKey" )]
        [InlineData( typeof( WellrightRedirect ), "CertificatePassword" )]
        public void Setting_IsPassword( Type blockType, string key )
        {
            var attribute = SettingAttributes( blockType, key ).Single();

            // Rock stores FieldConfigurationValues as the attribute's qualifiers.
            Assert.True( attribute.FieldConfigurationValues.ContainsKey( "ispassword" ), "The ispassword qualifier is not set." );
            Assert.Equal( "True", attribute.FieldConfigurationValues["ispassword"].Value, StringComparer.OrdinalIgnoreCase );
        }

        private static FieldAttribute[] SettingAttributes( Type blockType, string key )
        {
            return blockType
                .GetCustomAttributes( typeof( FieldAttribute ), true )
                .Cast<FieldAttribute>()
                .Where( a => string.Equals( a.Key, key, StringComparison.OrdinalIgnoreCase ) )
                .ToArray();
        }

        #endregion

        #region Church Online

        [Fact]
        public void ChurchOnline_SignsWithDecryptedKey()
        {
            var storedValue = Encryption.EncryptString( SsoKey );
            Assert.NotEqual( SsoKey, storedValue );

            var text = RunChurchOnline( storedValue );

            var match = Regex.Match( text, "href='([^']+)'" );
            Assert.True( match.Success, "No URL in the notice: " + text );
            var url = match.Groups[1].Value;
            Assert.StartsWith( RedirectUrl + "/sso?", url );

            var query = HttpUtility.ParseQueryString( url.Substring( url.IndexOf( '?' ) + 1 ) );
            var cipherText = query["sso"];
            var signature = query["signature"];

            var keyBytes = Encoding.UTF8.GetBytes( SsoKey );
            using ( var hmac = new HMACSHA1( keyBytes ) )
            {
                Assert.Equal( Convert.ToBase64String( hmac.ComputeHash( Encoding.UTF8.GetBytes( cipherText ) ) ), signature );
            }

            using ( var sha256 = SHA256.Create() )
            using ( var aes = new RijndaelManaged { Mode = CipherMode.CBC, Padding = PaddingMode.PKCS7, KeySize = 256, BlockSize = 128 } )
            {
                aes.Key = sha256.ComputeHash( keyBytes );
                aes.IV = Encoding.UTF8.GetBytes( "OpenSSL for Ruby" );
                var data = Convert.FromBase64String( cipherText );
                var plain = Encoding.UTF8.GetString( aes.CreateDecryptor().TransformFinalBlock( data, 0, data.Length ) );
                Assert.Contains( "\"email\":\"test.person@example.com\"", plain );
            }
        }

        [Fact]
        public void ChurchOnline_LegacyPlainValue_ShowsError()
        {
            // The 5th character is a digit, so the decrypt attempt fails cheaply.
            Assert.Equal( ErrorText, RunChurchOnline( "0123456789abcdef0123456789abcdef" ) );
        }

        private static string RunChurchOnline( string storedValue )
        {
            var block = new ChurchOnlineRedirect();
            block.CreateControls();
            block.UseTestSettings( new Dictionary<string, string> { { "SSOKey", storedValue }, { "RedirectURL", RedirectUrl } } );

            var person = new Person { FirstName = "Test", NickName = "Test", LastName = "Person", Email = "Test.Person@example.com" };
            var method = typeof( ChurchOnlineRedirect ).GetMethod( "AuthChurchOnline", BindingFlags.Instance | BindingFlags.NonPublic );
            Assert.NotNull( method );
            method.Invoke( block, new object[] { person } );

            return block.AdminNoticeText;
        }

        #endregion

        #region WellRight

        private const string PfxPassword = "test-pfx-password";

        [Fact]
        public void WellRight_SignsWithCertificateFromEncryptedPassword()
        {
            var (pfx, certificate) = CreateTestCertificate();
            using ( certificate )
            {
                var storedPassword = Encryption.EncryptString( PfxPassword );
                var block = CreateWellRight( pfx, storedPassword );

                var response = GetResponse( block );

                // The response is signed with the configured certificate's key.
                var document = new XmlDocument { PreserveWhitespace = true };
                document.LoadXml( Encoding.UTF8.GetString( Convert.FromBase64String( response ) ) );
                var ns = new XmlNamespaceManager( document.NameTable );
                ns.AddNamespace( "saml", "urn:oasis:names:tc:SAML:2.0:assertion" );
                ns.AddNamespace( "ds", SignedXml.XmlDsigNamespaceUrl );
                var assertion = ( XmlElement ) document.SelectSingleNode( "//saml:Assertion", ns );
                Assert.NotNull( assertion );
                var signature = ( XmlElement ) assertion.SelectSingleNode( "ds:Signature", ns );
                Assert.NotNull( signature );

                var signedXml = new SignedXml( assertion );
                signedXml.LoadXml( signature );
                Assert.True( signedXml.CheckSignature( certificate, true ), "The signature doesn't verify with the test certificate." );
                Assert.Equal( "#" + assertion.GetAttribute( "ID" ), signedXml.SignedInfo.References.Cast<Reference>().Single().Uri );

                // The password is read once, for the certificate, and the debug view shows neither it
                // nor its stored value.
                block.CreateControls();
                typeof( WellrightRedirect ).GetMethod( "DisplayData", BindingFlags.Instance | BindingFlags.NonPublic ).Invoke( block, new object[] { response } );
                Assert.StartsWith( "If you had not been an administrator", block.DebugText );
                Assert.DoesNotContain( PfxPassword, block.DebugText );
                Assert.DoesNotContain( storedPassword, block.DebugText );
                Assert.Single( block.TestSettingReads, k => string.Equals( k, "CertificatePassword", StringComparison.OrdinalIgnoreCase ) );
            }
        }

        [Fact]
        public void WellRight_Redirect_PostsOnlyTheResponse()
        {
            var (pfx, certificate) = CreateTestCertificate();
            using ( certificate )
            {
                var storedPassword = Encryption.EncryptString( PfxPassword );
                var block = CreateWellRight( pfx, storedPassword );
                var response = GetResponse( block );

                typeof( WellrightRedirect ).GetMethod( "Redirect", BindingFlags.Instance | BindingFlags.NonPublic ).Invoke( block, new object[] { response } );

                var html = block.Response.Output.ToString();
                Assert.Contains( "<form action='https://localhost/post' method='post'>", html );
                Assert.Contains( "<input type='hidden' name='SAMLResponse' value='" + response + "'>", html );
                Assert.DoesNotContain( PfxPassword, html );
                Assert.DoesNotContain( storedPassword, html );
            }
        }

        [Fact]
        public void WellRight_PlainStoredPassword_DoesNotLoadCertificate()
        {
            var (pfx, certificate) = CreateTestCertificate();
            using ( certificate )
            {
                var block = CreateWellRight( pfx, PfxPassword );

                var ex = Assert.Throws<TargetInvocationException>( () => GetResponse( block ) );
                Assert.IsAssignableFrom<CryptographicException>( ex.InnerException );
            }
        }

        private static WellrightRedirect CreateWellRight( byte[] pfx, string storedPassword )
        {
            var fileGuid = Guid.NewGuid();
            WellrightRedirect.TestBinaryFiles[fileGuid] = new BinaryFile
            {
                Guid = fileGuid,
                ContentStream = new MemoryStream( pfx )
            };

            var block = new WellrightRedirect();
            block.TestPerson = new Person
            {
                FirstName = "Test",
                LastName = "Person",
                Email = "test.person@example.com",
                BirthDay = 1,
                BirthMonth = 2,
                BirthYear = 1990,
                Gender = Gender.Female
            };
            block.UseTestSettings( new Dictionary<string, string>
            {
                { "CertificateFile", fileGuid.ToString() },
                { "CertificatePassword", storedPassword },
                { "RequestUrl", "https://localhost/request" },
                { "PostUrl", "https://localhost/post" },
                { "DaysValid", "30" }
            } );
            return block;
        }

        private static string GetResponse( WellrightRedirect block )
        {
            var method = typeof( WellrightRedirect ).GetMethod( "GetResponse", BindingFlags.Instance | BindingFlags.NonPublic );
            Assert.NotNull( method );
            return ( string ) method.Invoke( block, null );
        }

        /// <summary>
        /// A password-protected PFX of a self-signed certificate made for the test run only, and the
        /// certificate without its key for checking signatures.
        /// </summary>
        private static (byte[] Pfx, X509Certificate2 Certificate) CreateTestCertificate()
        {
            using ( var rsa = new RSACryptoServiceProvider( 2048 ) )
            {
                rsa.PersistKeyInCsp = false;
                var request = new CertificateRequest( "CN=org.secc.Security.Tests", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1 );
                using ( var withKey = request.CreateSelfSigned( DateTimeOffset.UtcNow.AddDays( -1 ), DateTimeOffset.UtcNow.AddDays( 1 ) ) )
                {
                    return (withKey.Export( X509ContentType.Pfx, PfxPassword ), new X509Certificate2( withKey.RawData ));
                }
            }
        }

        // The checks below read the block's source (copied into the test output): the certificate is
        // created with the decrypted password, each GetAttributeValue call names a known AttributeKey, the
        // password is read only in that call, and the key name appears nowhere else.

        private const string CertificateWithDecryptedPassword =
            @"new\s+X509Certificate2\s*\(\s*\w+\s*,\s*Encryption\.DecryptString\s*\(\s*GetAttributeValue\s*\(\s*AttributeKey\.CertificatePassword\s*\)\s*\)\s*,";

        private static readonly string[] KnownSettingKeys = { "RequestUrl", "PostUrl", "CertificateFile", "CertificatePassword", "DaysValid", "ShowDebug" };

        [Fact]
        public void WellRight_CertificateGetsDecryptedPassword()
        {
            var source = WellRightSource();

            Assert.Single( Regex.Matches( source, @"new\s+X509Certificate2\s*\(" ).Cast<Match>() );
            Assert.Single( Regex.Matches( source, CertificateWithDecryptedPassword ).Cast<Match>() );
        }

        [Fact]
        public void WellRight_ReadsPasswordOnlyForCertificate()
        {
            var source = WellRightSource();
            var certificate = Regex.Match( source, CertificateWithDecryptedPassword );
            Assert.True( certificate.Success, "The certificate isn't created with the decrypted password." );

            // Every setting read names a known key, and the password is read only for the certificate.
            var keyArgument = new Regex( @"\G\s*AttributeKey\.(\w+)\s*\)" );
            foreach ( Match read in Regex.Matches( source, @"GetAttributeValue\s*\(" ) )
            {
                var key = keyArgument.Match( source, read.Index + read.Length );
                Assert.True( key.Success && KnownSettingKeys.Contains( key.Groups[1].Value ),
                    "A setting read doesn't name a known AttributeKey: " + LineOf( source, read.Index ) );

                if ( key.Groups[1].Value == "CertificatePassword" )
                {
                    Assert.True( read.Index > certificate.Index && read.Index < certificate.Index + certificate.Length,
                        "The password is read outside the certificate call: " + LineOf( source, read.Index ) );
                }
            }

            // The key name appears only in its constant, the setting declaration and the certificate call.
            var rest = Blank( source, certificate );
            rest = Blank( rest, Regex.Matches( source, @"const\s+string\s+CertificatePassword\s*=\s*""CertificatePassword""\s*;" ).Cast<Match>().Single() );
            rest = Blank( rest, Regex.Matches( source, @"Key\s*=\s*AttributeKey\.CertificatePassword\b" ).Cast<Match>().Single() );
            var other = Regex.Match( rest, @"CertificatePassword" );
            Assert.False( other.Success, "The password key is used elsewhere: " + ( other.Success ? LineOf( source, other.Index ) : "" ) );
        }

        private static string WellRightSource()
        {
            var path = Path.Combine( AppDomain.CurrentDomain.BaseDirectory, "Blocks", "WellrightRedirect.ascx.cs" );
            Assert.True( File.Exists( path ), "Block source not found in the test output: " + path );
            return File.ReadAllText( path );
        }

        private static string Blank( string text, Match match )
        {
            return text.Substring( 0, match.Index ) + new string( ' ', match.Length ) + text.Substring( match.Index + match.Length );
        }

        private static string LineOf( string source, int index )
        {
            var start = source.LastIndexOf( '\n', index ) + 1;
            var end = source.IndexOf( '\n', index );
            return source.Substring( start, ( end < 0 ? source.Length : end ) - start ).Trim();
        }

        #endregion
    }
}
