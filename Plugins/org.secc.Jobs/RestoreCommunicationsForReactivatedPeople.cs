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
        public override void Execute()
        {
            bool dryRun = GetAttributeValue( "DryRun" ).AsBoolean();

            // Get the Active record status DefinedValue Id
            var activeStatusCache = DefinedValueCache.Get( Rock.SystemGuid.DefinedValue.PERSON_RECORD_STATUS_ACTIVE.AsGuid() );
            if ( activeStatusCache == null )
            {
                throw new RockJobWarningException( "Could not find the Active Record Status DefinedValue." );
            }
            var activeStatusId = activeStatusCache.Id;

            List<int> personIds;
            using ( var rockContext = new RockContext() )
            {
                var trackedIds = rockContext.Set<InactiveCommunicationOverride>().Select( o => o.PersonId );
                var query = new PersonService( rockContext ).Queryable()
                    .Where( p => p.RecordStatusValueId == activeStatusId )
                    .Where( p => trackedIds.Contains( p.Id ) );

                if ( dryRun )
                {
                    Result = $"[DRY RUN] Found {query.Count()} reactivated people with tracking entries. No changes were made.";
                    return;
                }

                personIds = query.OrderBy( p => p.Id ).Select( p => p.Id ).ToList();
            }

            int restoredCount = 0;
            int errorCount = 0;
            int skippedCount = 0;
            int notSavedCount = 0;

            foreach ( var personId in personIds )
            {
                try
                {
                    using ( var personContext = new RockContext() )
                    {
                        // Status and preferences can change while a long run is in progress.
                        var person = new PersonService( personContext ).Queryable()
                            .Include( p => p.PhoneNumbers )
                            .FirstOrDefault( p => p.Id == personId && p.RecordStatusValueId == activeStatusId );
                        if ( person == null )
                        {
                            skippedCount++;
                            continue;
                        }

                        var overrides = personContext.Set<InactiveCommunicationOverride>();
                        var saved = overrides.SingleOrDefault( o => o.PersonId == personId );
                        if ( saved == null )
                        {
                            skippedCount++;
                            continue;
                        }

                        saved.Restore( person );
                        overrides.Remove( saved );

                        // The snapshot always changes, so zero means a workflow cancelled the save.
                        if ( personContext.SaveChanges() > 0 )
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

            var result = $"Evaluated {personIds.Count} reactivated people with tracking entries. Restored communications for {restoredCount}. Skipped {skippedCount} (no longer eligible or snapshot unavailable).";
            if ( notSavedCount > 0 )
            {
                result += $" {notSavedCount} not saved (save cancelled).";
            }

            if ( errorCount > 0 )
            {
                result += $" {errorCount} errors occurred.";
                throw new RockJobWarningException( result );
            }

            Result = result;
        }
    }
}
