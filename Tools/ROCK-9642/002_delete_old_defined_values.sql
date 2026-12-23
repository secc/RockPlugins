/*
    ROCK-9642: remove the old "Inactive Person Communication Overrides" Defined Values.

    Run only after migration 003 has copied them (001_check.sql) and with both jobs turned off.
    @Preview = 1 changes nothing and shows what would be deleted. Set it to 0 to delete.

    Works in batches, each its own transaction, so it can be stopped and run again at any time.
    Checking the foreign keys to DefinedValue is the slow part, not the delete itself. Start with
    one batch (@MaxBatches = 1) on production and look at the time before raising it.
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;

DECLARE @Preview BIT = 1;
DECLARE @BatchSize INT = 20000;
DECLARE @MaxBatches INT = 1;

DECLARE @DefinedTypeId INT = (
    SELECT dt.[Id] FROM sys.extended_properties ep
    INNER JOIN [DefinedType] dt ON dt.[Guid] = CONVERT( UNIQUEIDENTIFIER, ep.[value] )
    WHERE ep.[class] = 1 AND ep.[major_id] = OBJECT_ID( 'dbo._org_secc_Jobs_InactiveCommunicationOverride' )
        AND ep.[minor_id] = 0 AND ep.[name] = 'LegacyDefinedTypeGuid' );

IF OBJECT_ID( '[dbo].[_org_secc_Jobs_InactiveCommunicationOverride]', 'U' ) IS NULL
    THROW 50000, 'The new table does not exist. Deploy migration 003 first.', 1;

IF @DefinedTypeId IS NULL
    THROW 50000, 'Cannot identify the migrated Defined Type.', 1;

IF EXISTS ( SELECT 1 FROM [ServiceJob] WHERE [IsActive] = 1
        AND [Class] IN ( 'org.secc.Jobs.DisableCommunicationsForInactivePeople', 'org.secc.Jobs.RestoreCommunicationsForReactivatedPeople' ) )
    THROW 50000, 'Turn off both communication preference jobs first.', 1;

-- Every entry must be in the new table, with the same content.
IF EXISTS (
    SELECT 1 FROM [DefinedValue] dv
    LEFT JOIN [_org_secc_Jobs_InactiveCommunicationOverride] o ON o.[PersonId] = TRY_CONVERT( INT, dv.[Value] )
    WHERE dv.[DefinedTypeId] = @DefinedTypeId
        AND ( o.[Id] IS NULL OR CONVERT( VARBINARY(MAX), o.[SnapshotJson] ) <> CONVERT( VARBINARY(MAX), ISNULL( dv.[Description], '' ) ) ) )
    THROW 50000, 'Missing or different saved preferences. Nothing was deleted. See README.md.', 1;

IF @Preview = 1
BEGIN
    SELECT COUNT(*) AS [WouldDelete] FROM [DefinedValue] WHERE [DefinedTypeId] = @DefinedTypeId;
    RETURN;
END

DECLARE @Batch INT = 0, @Deleted INT = 1, @Started DATETIME2, @Message NVARCHAR(200);

WHILE @Batch < @MaxBatches AND @Deleted > 0
BEGIN
    SET @Batch += 1;
    SET @Started = SYSDATETIME();

    -- A later batch must never delete an entry added or changed after the initial check.
    DELETE TOP ( @BatchSize ) dv
    FROM [DefinedValue] dv
    INNER JOIN [_org_secc_Jobs_InactiveCommunicationOverride] o ON o.[PersonId] = TRY_CONVERT( INT, dv.[Value] )
    WHERE dv.[DefinedTypeId] = @DefinedTypeId
        AND CONVERT( VARBINARY(MAX), o.[SnapshotJson] ) = CONVERT( VARBINARY(MAX), ISNULL( dv.[Description], '' ) );

    SET @Deleted = @@ROWCOUNT;
    SET @Message = CONCAT( 'Batch ', @Batch, ': deleted ', @Deleted, ' in ', DATEDIFF( MILLISECOND, @Started, SYSDATETIME() ), ' ms' );
    RAISERROR( @Message, 0, 1 ) WITH NOWAIT;
END

SELECT COUNT(*) AS [Remaining] FROM [DefinedValue] WHERE [DefinedTypeId] = @DefinedTypeId;
