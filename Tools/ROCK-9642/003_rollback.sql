/*
    ROCK-9642: put the entries back as Defined Values. Needed only when going back to the older
    org.secc.Jobs, which reads them from there. Turn off both jobs first.

    The older code must not run without these rows: it would treat everyone it has already
    disabled as new and record "do not email" as their original preference.

    Makes the Defined Type match the table: adds missing entries and removes entries for people
    who have been restored since. Then roll back org.secc.Jobs, and only after that drop the
    table and delete the PluginMigration row (org.secc.Jobs, 3) so a later deploy copies again.
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;

DECLARE @DefinedTypeId INT = ( SELECT [Id] FROM [DefinedType] WHERE [Name] = 'Inactive Person Communication Overrides' );

IF @DefinedTypeId IS NULL
    THROW 50000, 'Defined Type not found.', 1;

IF EXISTS ( SELECT 1 FROM [ServiceJob] WHERE [IsActive] = 1
        AND [Class] IN ( 'org.secc.Jobs.DisableCommunicationsForInactivePeople', 'org.secc.Jobs.RestoreCommunicationsForReactivatedPeople' ) )
    THROW 50000, 'Turn off both communication preference jobs first.', 1;

BEGIN TRANSACTION;

DELETE dv
FROM [DefinedValue] dv
WHERE dv.[DefinedTypeId] = @DefinedTypeId
    AND NOT EXISTS ( SELECT 1 FROM [_org_secc_Jobs_InactiveCommunicationOverride] o WHERE o.[PersonId] = TRY_CONVERT( INT, dv.[Value] ) );

SELECT @@ROWCOUNT AS [RemovedBecauseRestored];

INSERT INTO [DefinedValue] ( [IsSystem], [DefinedTypeId], [Order], [Value], [Description], [Guid], [CreatedDateTime], [ModifiedDateTime], [IsActive] )
SELECT 0, @DefinedTypeId, 0, CAST( o.[PersonId] AS NVARCHAR(20) ), o.[SnapshotJson], o.[Guid], o.[CreatedDateTime], o.[CreatedDateTime], 1
FROM [_org_secc_Jobs_InactiveCommunicationOverride] o
WHERE NOT EXISTS ( SELECT 1 FROM [DefinedValue] dv WHERE dv.[DefinedTypeId] = @DefinedTypeId AND TRY_CONVERT( INT, dv.[Value] ) = o.[PersonId] );

SELECT @@ROWCOUNT AS [PutBack];

COMMIT TRANSACTION;
