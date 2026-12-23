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
DECLARE @LockResult INT;
EXEC @LockResult = sp_getapplock @Resource = '_org_secc_Jobs_InactiveCommunicationOverride', @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 280000;
IF @LockResult < 0
    THROW 50000, 'Could not lock the communication override migration.', 1;

IF OBJECT_ID( '[dbo].[_org_secc_Jobs_InactiveCommunicationOverride]', 'U' ) IS NULL
BEGIN
    -- No foreign key to Person: an entry whose person was merged or deleted is kept, as before.
    CREATE TABLE [dbo].[_org_secc_Jobs_InactiveCommunicationOverride] (
        [Id] INT IDENTITY(1,1) NOT NULL CONSTRAINT [PK__org_secc_Jobs_InactiveCommunicationOverride] PRIMARY KEY,
        [Guid] UNIQUEIDENTIFIER NOT NULL CONSTRAINT [DF__org_secc_Jobs_InactiveCommunicationOverride_Guid] DEFAULT NEWID(),
        [ForeignId] INT NULL,
        [ForeignGuid] UNIQUEIDENTIFIER NULL,
        [ForeignKey] NVARCHAR(100) NULL,
        [PersonId] INT NOT NULL,
        [SnapshotJson] NVARCHAR(MAX) NOT NULL,
        [CreatedDateTime] DATETIME NULL,
        CONSTRAINT [UX__org_secc_Jobs_InactiveCommunicationOverride_PersonId] UNIQUE ( [PersonId] )
    );

    -- Only a new installation without either job can safely start without a legacy source.
    DECLARE @Jobs TABLE ( [Id] INT PRIMARY KEY );
    INSERT INTO @Jobs
    SELECT [Id] FROM [ServiceJob]
    WHERE [Class] IN ( 'org.secc.Jobs.DisableCommunicationsForInactivePeople', 'org.secc.Jobs.RestoreCommunicationsForReactivatedPeople' );

    -- The Defined Type was created by hand. Never merge conflicting job settings or names.
    DECLARE @DefinedTypes TABLE ( [Id] INT PRIMARY KEY );

    INSERT INTO @DefinedTypes ( [Id] )
    SELECT dt.[Id]
    FROM [DefinedType] dt
    WHERE dt.[Name] = 'Inactive Person Communication Overrides'
        OR dt.[Guid] IN (
            SELECT TRY_CONVERT( UNIQUEIDENTIFIER, av.[Value] )
            FROM [AttributeValue] av
            INNER JOIN @Jobs j ON j.[Id] = av.[EntityId]
            INNER JOIN [Attribute] a ON a.[Id] = av.[AttributeId]
            INNER JOIN [EntityType] et ON et.[Id] = a.[EntityTypeId]
            WHERE et.[Name] = 'Rock.Model.ServiceJob'
                AND a.[Key] = 'InactiveCommunicationOverridesDefinedType' );

    IF ( SELECT COUNT(*) FROM @DefinedTypes ) > 1
        THROW 50000, 'Multiple communication override Defined Types found. Check both job settings and the Defined Type name.', 1;

    DECLARE @DefinedTypeId INT = ( SELECT [Id] FROM @DefinedTypes );
    IF @DefinedTypeId IS NULL AND EXISTS ( SELECT 1 FROM @Jobs )
        THROW 50000, 'Cannot locate the communication override Defined Type for the installed jobs.', 1;

    -- Job attributes can disappear after the upgrade. Keep the source identity for cleanup and rollback.
    IF @DefinedTypeId IS NOT NULL
    BEGIN
        DECLARE @SourceGuid UNIQUEIDENTIFIER = ( SELECT [Guid] FROM [DefinedType] WHERE [Id] = @DefinedTypeId );
        EXEC sys.sp_addextendedproperty @name = N'LegacyDefinedTypeGuid', @value = @SourceGuid,
            @level0type = N'SCHEMA', @level0name = N'dbo', @level1type = N'TABLE', @level1name = N'_org_secc_Jobs_InactiveCommunicationOverride';
    END

    IF EXISTS (
        SELECT 1 FROM [DefinedValue]
        WHERE [DefinedTypeId] = @DefinedTypeId AND ISNULL( TRY_CONVERT( INT, [Value] ), 0 ) <= 0 )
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
        WHERE dv.[DefinedTypeId] = @DefinedTypeId
    ) v
    WHERE v.[EntryNumber] = 1;
END";
    }
}
