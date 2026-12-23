/*
    ROCK-9642: put the entries back as Defined Values. Needed only when going back to the older
    org.secc.Jobs, which reads them from there. Turn off both jobs first.

    The older code must not run without these rows: it would treat everyone it has already
    disabled as new and record "do not email" as their original preference.

    Replaces stale entries, adds missing ones and removes entries for people who have been
    restored since. Then roll back org.secc.Jobs, and only after that drop the
    table and delete the PluginMigration row (org.secc.Jobs, 3) so a later deploy copies again.
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;

DECLARE @DefinedTypeId INT = (
    SELECT dt.[Id] FROM sys.extended_properties ep
    INNER JOIN [DefinedType] dt ON dt.[Guid] = CONVERT( UNIQUEIDENTIFIER, ep.[value] )
    WHERE ep.[class] = 1 AND ep.[major_id] = OBJECT_ID( 'dbo._org_secc_Jobs_InactiveCommunicationOverride' )
        AND ep.[minor_id] = 0 AND ep.[name] = 'LegacyDefinedTypeGuid' );

IF @DefinedTypeId IS NULL
    THROW 50000, 'Cannot identify the migrated Defined Type.', 1;

IF EXISTS ( SELECT 1 FROM [ServiceJob] WHERE [IsActive] = 1
        AND [Class] IN ( 'org.secc.Jobs.DisableCommunicationsForInactivePeople', 'org.secc.Jobs.RestoreCommunicationsForReactivatedPeople' ) )
    THROW 50000, 'Turn off both communication preference jobs first.', 1;

BEGIN TRANSACTION;

DELETE dv
FROM [DefinedValue] dv
WHERE dv.[DefinedTypeId] = @DefinedTypeId
    AND NOT EXISTS (
        SELECT 1 FROM [_org_secc_Jobs_InactiveCommunicationOverride] o
        WHERE o.[Guid] = dv.[Guid] AND dv.[Value] = CONVERT( NVARCHAR(20), o.[PersonId] )
            AND CONVERT( VARBINARY(MAX), o.[SnapshotJson] ) = CONVERT( VARBINARY(MAX), ISNULL( dv.[Description], '' ) ) );

SELECT @@ROWCOUNT AS [RemovedStaleEntries];

INSERT INTO [DefinedValue] ( [IsSystem], [DefinedTypeId], [Order], [Value], [Description], [Guid], [CreatedDateTime], [ModifiedDateTime], [IsActive] )
SELECT 0, @DefinedTypeId, 0, CAST( o.[PersonId] AS NVARCHAR(20) ), o.[SnapshotJson], o.[Guid], o.[CreatedDateTime], o.[CreatedDateTime], 1
FROM [_org_secc_Jobs_InactiveCommunicationOverride] o
WHERE NOT EXISTS ( SELECT 1 FROM [DefinedValue] dv WHERE dv.[DefinedTypeId] = @DefinedTypeId AND dv.[Guid] = o.[Guid] );

SELECT @@ROWCOUNT AS [PutBack];

COMMIT TRANSACTION;
