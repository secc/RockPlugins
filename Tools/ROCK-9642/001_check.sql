/*
    ROCK-9642: Inactive Person Communication Overrides, read-only check.
    Run it before the deploy, after the deploy, and before 002. Changes nothing.
*/
SET NOCOUNT ON;

DECLARE @DefinedTypeId INT = ( SELECT [Id] FROM [DefinedType] WHERE [Name] = 'Inactive Person Communication Overrides' );

SELECT @DefinedTypeId AS [DefinedTypeId],
    COUNT(*) AS [OldEntries],
    COUNT( DISTINCT [Value] ) AS [OldPeople],
    ISNULL( SUM( CASE WHEN TRY_CONVERT( INT, [Value] ) IS NULL THEN 1 ELSE 0 END ), 0 ) AS [NotAPersonId_ShouldBe0],
    MAX( [CreatedDateTime] ) AS [NewestOldEntry]
FROM [DefinedValue]
WHERE [DefinedTypeId] = @DefinedTypeId;

SELECT [Id], [Name], [IsActive], [CronExpression], [LastRunDateTime], [LastStatus]
FROM [ServiceJob]
WHERE [Class] IN ( 'org.secc.Jobs.DisableCommunicationsForInactivePeople', 'org.secc.Jobs.RestoreCommunicationsForReactivatedPeople' );

IF OBJECT_ID( '[dbo].[_org_secc_Jobs_InactiveCommunicationOverride]', 'U' ) IS NULL
    SELECT 'The new table does not exist yet: the deploy has not run migration 003.' AS [NewTable];
ELSE
    EXEC sp_executesql N'
        SELECT COUNT(*) AS [NewEntries],
            ( SELECT COUNT(*) FROM [DefinedValue] dv
                WHERE dv.[DefinedTypeId] = @DefinedTypeId
                    AND NOT EXISTS ( SELECT 1 FROM [_org_secc_Jobs_InactiveCommunicationOverride] o WHERE o.[PersonId] = TRY_CONVERT( INT, dv.[Value] ) )
            ) AS [OldEntriesNotInNewTable],
            ( SELECT COUNT(*) FROM [DefinedValue] dv
                INNER JOIN [_org_secc_Jobs_InactiveCommunicationOverride] o ON o.[Guid] = dv.[Guid]
                WHERE dv.[DefinedTypeId] = @DefinedTypeId AND o.[SnapshotJson] <> ISNULL( dv.[Description], '''' )
            ) AS [CopiedDifferently_ShouldBe0]
        FROM [_org_secc_Jobs_InactiveCommunicationOverride];', N'@DefinedTypeId INT', @DefinedTypeId;
