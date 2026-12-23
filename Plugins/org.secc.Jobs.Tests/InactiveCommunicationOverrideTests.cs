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

using Rock.Model;

using Xunit;

namespace org.secc.Jobs.Tests
{
    public class InactiveCommunicationOverrideTests
    {
        [Theory]
        [InlineData( EmailPreference.EmailAllowed, true )]
        [InlineData( EmailPreference.NoMassEmails, false )]
        [InlineData( EmailPreference.DoNotEmail, false )]
        public void DisableAndRestore_PreservesOriginalPreferences( EmailPreference email, bool sms )
        {
            var phone = new PhoneNumber { Id = 10, IsMessagingEnabled = sms };
            var person = new Person
            {
                Id = 42,
                EmailPreference = email,
                PhoneNumbers = new List<PhoneNumber> { phone }
            };

            var saved = InactiveCommunicationOverride.CaptureAndDisable( person, DateTime.Today );

            Assert.Equal( person.Id, saved.PersonId );
            Assert.Equal( EmailPreference.DoNotEmail, person.EmailPreference );
            Assert.False( phone.IsMessagingEnabled );

            saved.Restore( person );

            Assert.Equal( email, person.EmailPreference );
            Assert.Equal( sms, phone.IsMessagingEnabled );
        }

        [Fact]
        public void LegacySnapshot_RestoresOnlyNumbersStillOnThePerson()
        {
            var saved = new InactiveCommunicationOverride
            {
                PersonId = 42,
                SnapshotJson = @"{""EmailPreference"":1,""Phones"":[
                    {""PhoneNumberId"":10,""IsMessagingEnabled"":true},
                    {""PhoneNumberId"":11,""IsMessagingEnabled"":true}]}"
            };
            var original = new PhoneNumber { Id = 10 };
            var added = new PhoneNumber { Id = 12 };
            var person = new Person
            {
                Id = 42,
                EmailPreference = EmailPreference.DoNotEmail,
                PhoneNumbers = new List<PhoneNumber> { original, added }
            };

            saved.Restore( person );

            Assert.Equal( EmailPreference.NoMassEmails, person.EmailPreference );
            Assert.True( original.IsMessagingEnabled );
            Assert.False( added.IsMessagingEnabled );
        }

        [Theory]
        [InlineData( "{}" )]
        [InlineData( "null" )]
        [InlineData( @"{""EmailPreference"":42}" )]
        public void InvalidSnapshot_CannotDefaultToEmailAllowed( string json )
        {
            var saved = new InactiveCommunicationOverride { PersonId = 42, SnapshotJson = json };
            var person = new Person { Id = 42, EmailPreference = EmailPreference.DoNotEmail };

            Assert.Throws<InvalidOperationException>( () => saved.Restore( person ) );
            Assert.Equal( EmailPreference.DoNotEmail, person.EmailPreference );
        }
    }
}
