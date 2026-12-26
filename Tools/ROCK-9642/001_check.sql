/*
    ROCK-9642: Inactive Person Communication Overrides, read-only check.
    Run it before the deploy, after the deploy, and before 002. Changes nothing.
*/
SET NOCOUNT ON;

DECLARE @DefinedTypeId INT = (
    SELECT dt.[Id] FROM sys.extended_properties ep
    INNER JOIN [DefinedType] dt ON dt.[Guid] = CONVERT( UNIQUEIDENTIFIER, ep.[value] )
    WHERE ep.[class] = 1 AND ep.[major_id] = OBJECT_ID( 'dbo._org_secc_Jobs_InactiveCommunicationOverride' )
        AND ep.[minor_id] = 0 AND ep.[name] = 'LegacyDefinedTypeGuid' );
IF OBJECT_ID( 'dbo._org_secc_Jobs_InactiveCommunicationOverride', 'U' ) IS NULL
BEGIN
    -- Before the deploy, use the same sources as migration 003.
    DECLARE @Matches INT;
    SELECT @Matches = COUNT(*), @DefinedTypeId = MIN( dt.[Id] )
    FROM [DefinedType] dt
    WHERE dt.[Name] = 'Inactive Person Communication Overrides'
        OR dt.[Guid] IN (
            SELECT TRY_CONVERT( UNIQUEIDENTIFIER, av.[Value] )
            FROM [AttributeValue] av
            INNER JOIN [ServiceJob] j ON j.[Id] = av.[EntityId]
            INNER JOIN [Attribute] a ON a.[Id] = av.[AttributeId]
            INNER JOIN [EntityType] et ON et.[Id] = a.[EntityTypeId]
            WHERE et.[Name] = 'Rock.Model.ServiceJob'
                AND a.[Key] = 'InactiveCommunicationOverridesDefinedType'
                AND j.[Class] IN ( 'org.secc.Jobs.DisableCommunicationsForInactivePeople', 'org.secc.Jobs.RestoreCommunicationsForReactivatedPeople' ) );

    IF @Matches > 1
        THROW 50000, 'Multiple communication override Defined Types found. Check both job settings and the Defined Type name.', 1;
END

IF @DefinedTypeId IS NULL
    THROW 50000, 'Cannot identify the legacy Defined Type. Check the source before continuing.', 1;

SELECT @DefinedTypeId AS [DefinedTypeId],
    COUNT(*) AS [OldEntries],
    COUNT( DISTINCT TRY_CONVERT( INT, [Value] ) ) AS [OldPeople],
    ISNULL( SUM( CASE WHEN ISNULL( TRY_CONVERT( INT, [Value] ), 0 ) <= 0 THEN 1 ELSE 0 END ), 0 ) AS [NotAPersonId_ShouldBe0],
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
                INNER JOIN [_org_secc_Jobs_InactiveCommunicationOverride] o ON o.[PersonId] = TRY_CONVERT( INT, dv.[Value] )
                WHERE dv.[DefinedTypeId] = @DefinedTypeId AND CONVERT( VARBINARY(MAX), o.[SnapshotJson] ) <> CONVERT( VARBINARY(MAX), ISNULL( dv.[Description], '''' ) )
            ) AS [CopiedDifferently_ShouldBe0]
        FROM [_org_secc_Jobs_InactiveCommunicationOverride];', N'@DefinedTypeId INT', @DefinedTypeId;
