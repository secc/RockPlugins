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
using System.Data.SqlClient;

using Rock.Plugin;

namespace org.secc.Jobs.Migrations
{
    /// <summary>
    /// Creates the table that replaces the "Inactive Person Communication Overrides" Defined Type
    /// and copies the existing entries into it. The copy must happen here, before the jobs can run:
    /// with an empty table, DisableCommunicationsForInactivePeople would record already-disabled
    /// preferences as the originals. The old Defined Values are left in place; Tools/ROCK-9642 has
    /// the script that removes them.
    /// </summary>
    [MigrationNumber( 3, "1.16.0" )]
    public partial class InactiveCommunicationOverrides : Migration
    {
        public override void Up()
        {
            // Not Sql(), which allows only 30 seconds: there are over 300,000 rows to copy.
            using ( var command = new SqlCommand( UpSql, SqlConnection, SqlTransaction ) )
            {
                command.CommandTimeout = 300;
                command.ExecuteNonQuery();
            }
        }

        public override void Down()
        {
            // The table holds the only copy of these preferences once the old Defined Values are
            // removed, so it is not dropped here. See Tools/ROCK-9642/003_rollback.sql.
        }

        private const string UpSql = @"
SET XACT_ABORT ON;

-- Web farm nodes can start together. The second one waits here, then finds the table.
EXEC sp_getapplock @Resource = '_org_secc_Jobs_InactiveCommunicationOverride', @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 280000;

IF OBJECT_ID( '[dbo].[_org_secc_Jobs_InactiveCommunicationOverride]', 'U' ) IS NULL
BEGIN
    -- No foreign key to Person: an entry whose person was merged or deleted is kept, as before.
    CREATE TABLE [dbo].[_org_secc_Jobs_InactiveCommunicationOverride] (
        [Id] INT IDENTITY(1,1) NOT NULL CONSTRAINT [PK__org_secc_Jobs_InactiveCommunicationOverride] PRIMARY KEY,
        [Guid] UNIQUEIDENTIFIER NOT NULL CONSTRAINT [DF__org_secc_Jobs_InactiveCommunicationOverride_Guid] DEFAULT NEWID(),
        [PersonId] INT NOT NULL,
        [SnapshotJson] NVARCHAR(MAX) NOT NULL,
        [CreatedDateTime] DATETIME NULL,
        CONSTRAINT [UX__org_secc_Jobs_InactiveCommunicationOverride_PersonId] UNIQUE ( [PersonId] )
    );

    -- The Defined Type was made by hand, so find it through the jobs' old setting or its name.
    DECLARE @DefinedTypes TABLE ( [Id] INT PRIMARY KEY );

    INSERT INTO @DefinedTypes ( [Id] )
    SELECT dt.[Id]
    FROM [DefinedType] dt
    WHERE dt.[Name] = 'Inactive Person Communication Overrides'
        OR CAST( dt.[Guid] AS NVARCHAR(36) ) IN (
            SELECT av.[Value]
            FROM [AttributeValue] av
            INNER JOIN [Attribute] a ON a.[Id] = av.[AttributeId]
            INNER JOIN [EntityType] et ON et.[Id] = a.[EntityTypeId]
            WHERE et.[Name] = 'Rock.Model.ServiceJob'
                AND a.[Key] = 'InactiveCommunicationOverridesDefinedType' );

    IF EXISTS (
        SELECT 1 FROM [DefinedValue]
        WHERE [DefinedTypeId] IN ( SELECT [Id] FROM @DefinedTypes ) AND TRY_CONVERT( INT, [Value] ) IS NULL )
        THROW 50000, 'An Inactive Person Communication Overrides value is not a person Id. Nothing was copied.', 1;

    -- If a person has two entries, the older one holds the true originals.
    INSERT INTO [dbo].[_org_secc_Jobs_InactiveCommunicationOverride] ( [Guid], [PersonId], [SnapshotJson], [CreatedDateTime] )
    SELECT v.[Guid], v.[PersonId], v.[SnapshotJson], v.[CreatedDateTime]
    FROM (
        SELECT dv.[Guid],
            TRY_CONVERT( INT, dv.[Value] ) AS [PersonId],
            ISNULL( dv.[Description], '' ) AS [SnapshotJson],
            dv.[CreatedDateTime],
            ROW_NUMBER() OVER ( PARTITION BY TRY_CONVERT( INT, dv.[Value] ) ORDER BY dv.[Id] ) AS [EntryNumber]
        FROM [DefinedValue] dv
        WHERE dv.[DefinedTypeId] IN ( SELECT [Id] FROM @DefinedTypes )
    ) v
    WHERE v.[EntryNumber] = 1;
END";
    }
}
