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
using System.Collections.Generic;
using System.Data.SqlClient;
using System.Linq;

using Rock.Data;

namespace org.secc.Jobs
{
    /// <summary>
    /// Reads and writes the original communication preferences of inactive people, kept in
    /// _org_secc_Jobs_InactiveCommunicationOverride (one row per person). They used to be
    /// Defined Values, but Rock loads every Defined Value into cache on each start and there
    /// are hundreds of thousands of these.
    /// </summary>
    internal static class InactiveCommunicationOverrideStore
    {
        public static HashSet<int> GetPersonIds( RockContext rockContext )
        {
            return new HashSet<int>( rockContext.Database.SqlQuery<int>(
                "SELECT [PersonId] FROM [_org_secc_Jobs_InactiveCommunicationOverride]" ) );
        }

        /// <summary>
        /// Gets the saved preferences, or null when the person has none.
        /// </summary>
        public static string GetSnapshot( RockContext rockContext, int personId )
        {
            return rockContext.Database.SqlQuery<string>(
                "SELECT [SnapshotJson] FROM [_org_secc_Jobs_InactiveCommunicationOverride] WHERE [PersonId] = @PersonId",
                new SqlParameter( "@PersonId", personId ) ).FirstOrDefault();
        }

        public static void Add( RockContext rockContext, int personId, string snapshotJson )
        {
            rockContext.Database.ExecuteSqlCommand(
                "INSERT INTO [_org_secc_Jobs_InactiveCommunicationOverride] ( [PersonId], [SnapshotJson], [CreatedDateTime] ) VALUES ( @PersonId, @SnapshotJson, @CreatedDateTime )",
                new SqlParameter( "@PersonId", personId ),
                new SqlParameter( "@SnapshotJson", snapshotJson ),
                new SqlParameter( "@CreatedDateTime", Rock.RockDateTime.Now ) );
        }

        public static void Delete( RockContext rockContext, int personId )
        {
            rockContext.Database.ExecuteSqlCommand(
                "DELETE FROM [_org_secc_Jobs_InactiveCommunicationOverride] WHERE [PersonId] = @PersonId",
                new SqlParameter( "@PersonId", personId ) );
        }

        /// <summary>
        /// Saves the context. Returns false when a workflow trigger cancelled the save, which
        /// Rock reports as 0 records without throwing. Having nothing to save counts as saved.
        /// </summary>
        public static bool TrySaveChanges( RockContext rockContext )
        {
            return !rockContext.ChangeTracker.HasChanges() || rockContext.SaveChanges() > 0;
        }
    }
}
