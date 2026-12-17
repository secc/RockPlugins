-- ROCK9086 pass 18: rows from the production ExceptionLog review of 2026-12-04..11 (engine still FluidVerification).
-- Same shape as the earlier passes: guarded REPLACE per row, @DryRun = 1 rolls back, live run is all-or-nothing, backups to
-- dbo._ROCK9086_LavaBackup. Clear the Rock cache afterwards.
--
-- Row                                   Where                               Pattern                                             Fluid today
-- HtmlContent 2324 (block 4651)         /sermons (page 1676, Feature zone)  include of a file that exists only in SECC2019      "File Load Failed" + parse failed on every hit (162/week)
-- AttributeValue 254074637 (action 8805) WF type 723, Set Registration Time `'Now' | Date:'...' | AsDateTime` printed raw        12/7/2026 10:07:00 AM  (DotLiquid: 2026-12-07 10:07:00 AM)
-- AttributeValue 254074640 (action 8807) WF type 723, Get Tomorrow At Midnight `'Now' | Date:'MM/dd/yyyy' | DateAdd:1,'d'` raw    12/8/2026 12:00:00 AM  (DotLiquid: 2026-12-08 12:00:00 AM)
--
-- Page 1676 has a Redirect block (7407, always, permanent) to /watch, so the hero in block 4651 is never shown; it only
-- renders on the way to the 301. The include is replaced with a Lava comment rather than pointed at another file, so the
-- page stops running a content channel query nobody sees. To show a hero again, set the block content to
-- {% include '~~/Assets/Lava/Sermons/SermonParallax.lava' %} (the SECC2024 copy).
--
-- Both date templates feed Date Time workflow attributes (RegistrationTime, ExpireAt). The explicit ISO format makes the
-- two engines write the same string. LavaProbe: both rewrites render identically on Fluid and RockLiquid.
SET NOCOUNT ON; SET XACT_ABORT ON; SET QUOTED_IDENTIFIER ON; SET ANSI_NULLS ON;
DECLARE @DryRun bit = 1;
DECLARE @log TABLE (Tbl sysname, Id int, FixRule varchar(40), [Rows] int);
BEGIN TRAN;

IF OBJECT_ID('dbo._ROCK9086_LavaBackup') IS NULL
    CREATE TABLE dbo._ROCK9086_LavaBackup (Tbl sysname NOT NULL, Id int NOT NULL, Col sysname NOT NULL, OldValue nvarchar(max) NULL, BackedUpAt datetime NOT NULL DEFAULT GETDATE());

INSERT dbo._ROCK9086_LavaBackup (Tbl, Id, Col, OldValue)
SELECT 'HtmlContent', [Id], 'Content', [Content] FROM HtmlContent h WHERE h.[Id] = 2324
  AND NOT EXISTS (SELECT 1 FROM dbo._ROCK9086_LavaBackup b WHERE b.Tbl = 'HtmlContent' AND b.Id = h.[Id]);
INSERT dbo._ROCK9086_LavaBackup (Tbl, Id, Col, OldValue)
SELECT 'AttributeValue', [Id], 'Value', [Value] FROM AttributeValue av WHERE av.[Id] IN (254074637, 254074640)
  AND NOT EXISTS (SELECT 1 FROM dbo._ROCK9086_LavaBackup b WHERE b.Tbl = 'AttributeValue' AND b.Id = av.[Id]);

-- /sermons hero: include of a file the SECC2024 theme does not have
UPDATE HtmlContent SET [Content] = REPLACE([Content],
    N'{% include ''~~/Assets/Lava/Sermons/SermonParallax_07272023.lava'' %}',
    N'{% comment %}ROCK-9086: this page redirects to /watch, so the hero is off. It included Sermons/SermonParallax_07272023.lava, which exists only in the SECC2019 theme.{% endcomment %}')
WHERE [Id] = 2324 AND [BlockId] = 4651
  AND [Version] = (SELECT MAX(x.[Version]) FROM HtmlContent x WHERE x.[BlockId] = 4651)
  AND CHARINDEX(N'{% include ''~~/Assets/Lava/Sermons/SermonParallax_07272023.lava'' %}', [Content]) > 0;
INSERT @log VALUES ('HtmlContent', 2324, 'include-missing-in-theme', @@ROWCOUNT);

-- Sports and Fitness guest: Set Registration Time
UPDATE AttributeValue SET [Value] = REPLACE([Value],
    N'{{ ''Now'' | Date:''MM/dd/yyyy hh:mm tt'' | AsDateTime }}',
    N'{{ ''Now'' | Date:''MM/dd/yyyy hh:mm tt'' | AsDateTime | Date:''yyyy-MM-ddTHH:mm:ss'' }}')
WHERE [Id] = 254074637 AND CHARINDEX(N'{{ ''Now'' | Date:''MM/dd/yyyy hh:mm tt'' | AsDateTime }}', [Value]) > 0;
INSERT @log VALUES ('AttributeValue', 254074637, 'datetime-printed-raw', @@ROWCOUNT);

-- Sports and Fitness guest: Get Tomorrow At Midnight
UPDATE AttributeValue SET [Value] = REPLACE([Value],
    N'{{ ''Now'' | Date:''MM/dd/yyyy'' | DateAdd:1,''d'' }}',
    N'{{ ''Now'' | Date:''MM/dd/yyyy'' | DateAdd:1,''d'' | Date:''yyyy-MM-ddTHH:mm:ss'' }}')
WHERE [Id] = 254074640 AND CHARINDEX(N'{{ ''Now'' | Date:''MM/dd/yyyy'' | DateAdd:1,''d'' }}', [Value]) > 0;
INSERT @log VALUES ('AttributeValue', 254074640, 'datetime-printed-raw', @@ROWCOUNT);

SELECT * FROM @log ORDER BY Id;
IF EXISTS (SELECT 1 FROM @log WHERE [Rows] <> 1) PRINT 'WARNING: some statements did not update exactly one row - review before committing.';
IF @DryRun = 0 AND EXISTS (SELECT 1 FROM @log WHERE [Rows] <> 1)
BEGIN ROLLBACK; THROW 50000, 'ROCK9086 pass 18: a guarded update did not match exactly one row; nothing committed.', 1; END

SELECT 'HtmlContent' Tbl, h.Id, h.[Content] NewValue FROM HtmlContent h WHERE h.Id = 2324
UNION ALL
SELECT 'AttributeValue', av.Id, av.[Value] FROM AttributeValue av WHERE av.Id IN (254074637, 254074640);

IF @DryRun = 1 BEGIN ROLLBACK; PRINT 'Dry run - rolled back.'; END ELSE BEGIN COMMIT; PRINT 'Committed. Now clear the Rock cache.'; END
