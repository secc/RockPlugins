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
using System.ComponentModel;
using System.Data.Entity;
using System.Linq;

using Newtonsoft.Json;
using Rock;
using Rock.Attribute;
using Rock.Data;
using Rock.Jobs;
using Rock.Model;
using Rock.Web.Cache;

namespace org.secc.Jobs
{
    /// <summary>
    /// Job that restores email and SMS communication preferences for people
    /// who were previously disabled by DisableCommunicationsForInactivePeople
    /// and have since become active again.
    /// </summary>
    [DisplayName( "SECC | Restore Communications for Reactivated People" )]
    [Description( "Restores original email and SMS preferences for people who have become active again, using the preferences saved when they were disabled." )]
    [BooleanField( "Dry Run",
        Description = "When enabled, the job reports how many people would be restored without making any changes.",
        DefaultBooleanValue = true,
        Key = "DryRun",
        Order = 0 )]
    public class RestoreCommunicationsForReactivatedPeople : RockJob
    {
        private class PreferenceSnapshot
        {
            public int EmailPreference { get; set; }
            public List<PhoneSnapshot> Phones { get; set; }
        }

        private class PhoneSnapshot
        {
            public int PhoneNumberId { get; set; }
            public bool IsMessagingEnabled { get; set; }
        }

        public override void Execute()
        {
            bool dryRun = GetAttributeValue( "DryRun" ).AsBoolean();

            var rockContext = new RockContext();
            var personService = new PersonService( rockContext );

            // Get the Active record status DefinedValue Id
            var activeStatusCache = DefinedValueCache.Get( Rock.SystemGuid.DefinedValue.PERSON_RECORD_STATUS_ACTIVE.AsGuid() );
            if ( activeStatusCache == null )
            {
                throw new RockJobWarningException( "Could not find the Active Record Status DefinedValue." );
            }
            var activeStatusId = activeStatusCache.Id;

            var trackedPersonIds = InactiveCommunicationOverrideStore.GetPersonIds( rockContext );

            // Find everyone who is now Active AND has a tracking entry.
            // No lookback filter here — the tracking entry itself scopes the result set,
            // and this ensures nobody gets stranded if the job misses a run.
            var reactivatedPeople = personService.Queryable().AsNoTracking()
                .Where( p => p.RecordStatusValueId == activeStatusId )
                .OrderBy( p => p.Id )
                .Select( p => p.Id )
                .ToList()
                .Where( id => trackedPersonIds.Contains( id ) )
                .ToList();

            // Dry run: report what would happen without making changes
            if ( dryRun )
            {
                Result =$"[DRY RUN] Found {reactivatedPeople.Count} reactivated people with tracking entries. No changes were made.";
                return;
            }

            int restoredCount = 0;
            int errorCount = 0;
            int skippedCount = 0;
            int notSavedCount = 0;

            foreach ( var personId in reactivatedPeople )
            {
                try
                {
                    using ( var personContext = new RockContext() )
                    {
                    var pService = new PersonService( personContext );
                    var phService = new PhoneNumberService( personContext );

                    var personEntity = pService.Get( personId );
                    if ( personEntity == null )
                    {
                        skippedCount++;
                        continue;
                    }

                    // Find the saved preferences for this person
                    var snapshotJson = InactiveCommunicationOverrideStore.GetSnapshot( personContext, personId );

                    if ( snapshotJson == null )
                    {
                        skippedCount++;
                        continue;
                    }

                    // Parse the snapshot
                    var snapshot = JsonConvert.DeserializeObject<PreferenceSnapshot>( snapshotJson );
                    if ( snapshot == null )
                    {
                        skippedCount++;
                        continue;
                    }

                    // Restore email preference
                    personEntity.EmailPreference = ( EmailPreference ) snapshot.EmailPreference;

                    // Restore SMS preferences per phone number
                    if ( snapshot.Phones != null )
                    {
                        foreach ( var phoneSnapshot in snapshot.Phones )
                        {
                            var phone = phService.Get( phoneSnapshot.PhoneNumberId );
                            if ( phone != null && phone.PersonId == personEntity.Id )
                            {
                                phone.IsMessagingEnabled = phoneSnapshot.IsMessagingEnabled;
                            }
                        }
                    }

                    // Restore the preferences and remove the saved copy together, or not at all.
                    var isSaved = personContext.WrapTransactionIf( () =>
                    {
                        InactiveCommunicationOverrideStore.Delete( personContext, personId );
                        return InactiveCommunicationOverrideStore.TrySaveChanges( personContext );
                    } );

                    if ( isSaved )
                    {
                        restoredCount++;
                    }
                    else
                    {
                        notSavedCount++;
                    }
                    }
                }
                catch ( Exception ex )
                {
                    ExceptionLogService.LogException( ex );
                    errorCount++;
                }
            }

            var result = $"Evaluated {reactivatedPeople.Count} reactivated people with tracking entries. Restored communications for {restoredCount}. Skipped {skippedCount} (no longer found or snapshot unavailable).";
            if ( notSavedCount > 0 )
            {
                result += $" {notSavedCount} not saved (save cancelled).";
            }

            if ( errorCount > 0 )
            {
                result += $" {errorCount} errors occurred.";
                throw new RockJobWarningException( result );
            }

            Result =result;
        }
    }
}
