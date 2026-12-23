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
using System.ComponentModel.DataAnnotations.Schema;
using System.Linq;
using System.Runtime.Serialization;

using Newtonsoft.Json;
using Rock.Data;
using Rock.Model;

namespace org.secc.Jobs
{
    /// <summary>
    /// One saved set of preferences per person. RockContext discovers this entity so
    /// both jobs can filter in SQL and save the snapshot and person in one SaveChanges.
    /// </summary>
    [DataContract]
    [Table( "_org_secc_Jobs_InactiveCommunicationOverride" )]
    public class InactiveCommunicationOverride : Entity<InactiveCommunicationOverride>, IRockEntity
    {
        public int PersonId { get; set; }
        public string SnapshotJson { get; set; }
        public DateTime? CreatedDateTime { get; set; }

        // Keep the JSON format written by the original Defined Value jobs.
        private class PreferenceSnapshot
        {
            public int? EmailPreference { get; set; }
            public List<PhoneSnapshot> Phones { get; set; }
        }

        private class PhoneSnapshot
        {
            public int PhoneNumberId { get; set; }
            public bool IsMessagingEnabled { get; set; }
        }

        internal static InactiveCommunicationOverride CaptureAndDisable( Person person, DateTime now )
        {
            var snapshot = new PreferenceSnapshot
            {
                EmailPreference = ( int ) person.EmailPreference,
                Phones = person.PhoneNumbers.Select( phone => new PhoneSnapshot
                {
                    PhoneNumberId = phone.Id,
                    IsMessagingEnabled = phone.IsMessagingEnabled
                } ).ToList()
            };

            person.EmailPreference = EmailPreference.DoNotEmail;
            foreach ( var phone in person.PhoneNumbers )
            {
                phone.IsMessagingEnabled = false;
            }

            return new InactiveCommunicationOverride
            {
                PersonId = person.Id,
                CreatedDateTime = now,
                SnapshotJson = JsonConvert.SerializeObject( snapshot )
            };
        }

        internal void Restore( Person person )
        {
            var snapshot = JsonConvert.DeserializeObject<PreferenceSnapshot>( SnapshotJson );
            if ( snapshot?.EmailPreference == null || !Enum.IsDefined( typeof( EmailPreference ), snapshot.EmailPreference.Value ) )
            {
                throw new InvalidOperationException( $"Invalid saved communication preferences for person {PersonId}." );
            }

            person.EmailPreference = ( EmailPreference ) snapshot.EmailPreference.Value;
            if ( snapshot.Phones != null )
            {
                foreach ( var saved in snapshot.Phones )
                {
                    // A saved number may have been removed or moved to another person.
                    var phone = person.PhoneNumbers.FirstOrDefault( p => p.Id == saved.PhoneNumberId );
                    if ( phone != null )
                    {
                        phone.IsMessagingEnabled = saved.IsMessagingEnabled;
                    }
                }
            }
        }
    }
}
