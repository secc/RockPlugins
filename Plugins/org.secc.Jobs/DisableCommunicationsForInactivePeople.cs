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
    /// Job that disables email and SMS communication preferences for people
    /// whose Record Status is Inactive. Stores original preferences in the
    /// _org_secc_Jobs_InactiveCommunicationOverride table so they can be restored if the person becomes active again.
    /// </summary>
    [DisplayName( "SECC | Disable Communications for Inactive People" )]
    [Description( "Disables email and SMS preferences for people with an Inactive record status. Original preferences are saved so they can be restored later." )]
    [IntegerField( "Lookback Days",
        Description = "Only process people whose record status changed within this many days. Set to 0 to process all inactive people regardless of when their status changed. Use 0 for the initial run.",
        IsRequired = false,
        DefaultIntegerValue = 15,
        Key = "LookbackDays",
        Order = 0 )]
    [BooleanField( "Dry Run",
        Description = "When enabled, the job reports how many people would be affected without making any changes. Use this to validate the job before processing real data.",
        DefaultBooleanValue = true,
        Key = "DryRun",
        Order = 1 )]
    public class DisableCommunicationsForInactivePeople : RockJob
    {
        public override void Execute()
        {
            int lookbackDays = GetAttributeValue( "LookbackDays" ).AsIntegerOrNull() ?? 15;
            bool dryRun = GetAttributeValue( "DryRun" ).AsBoolean();

            // Get the Inactive record status DefinedValue Id
            var inactiveStatusCache = DefinedValueCache.Get( Rock.SystemGuid.DefinedValue.PERSON_RECORD_STATUS_INACTIVE.AsGuid() );
            if ( inactiveStatusCache == null )
            {
                throw new RockJobWarningException( "Could not find the Inactive Record Status DefinedValue." );
            }
            var inactiveStatusId = inactiveStatusCache.Id;

            List<int> personIds;
            using ( var rockContext = new RockContext() )
            {
                var trackedIds = rockContext.Set<InactiveCommunicationOverride>().Select( o => o.PersonId );
                var query = new PersonService( rockContext ).Queryable()
                    .Where( p => p.RecordStatusValueId == inactiveStatusId )
                    .Where( p => !trackedIds.Contains( p.Id ) );

                if ( lookbackDays > 0 )
                {
                    var lookbackDate = RockDateTime.Now.AddDays( -lookbackDays );
                    query = query.Where( p => p.RecordStatusLastModifiedDateTime >= lookbackDate );
                }

                if ( dryRun )
                {
                    Result = $"[DRY RUN] Found {query.Count()} inactive people to process (lookback: {( lookbackDays > 0 ? lookbackDays + " days" : "all" )}). No changes were made.";
                    return;
                }

                personIds = query.OrderBy( p => p.Id ).Select( p => p.Id ).ToList();
            }

            int disabledCount = 0;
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
                            .FirstOrDefault( p => p.Id == personId && p.RecordStatusValueId == inactiveStatusId );
                        if ( person == null )
                        {
                            skippedCount++;
                            continue;
                        }

                        var overrides = personContext.Set<InactiveCommunicationOverride>();
                        overrides.Add( InactiveCommunicationOverride.CaptureAndDisable( person, RockDateTime.Now ) );

                        // The snapshot always changes, so zero means a workflow cancelled the save.
                        if ( personContext.SaveChanges() > 0 )
                        {
                            disabledCount++;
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

            var result = $"Evaluated {personIds.Count} inactive people (lookback: {( lookbackDays > 0 ? lookbackDays + " days" : "all" )}). Disabled communications for {disabledCount}. Skipped {skippedCount} (no longer eligible).";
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
