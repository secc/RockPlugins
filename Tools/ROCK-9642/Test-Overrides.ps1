# <copyright>
# Copyright Southeast Christian Church
#
# Licensed under the  Southeast Christian Church License (the "License");
# you may not use this file except in compliance with the License.
# A copy of the License should be included with this file.
#
# Unless required by applicable law or agreed to in writing, software
# distributed under the License is distributed on an "AS IS" BASIS,
# WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
# See the License for the specific language governing permissions and
# limitations under the License.
# </copyright>
#
$ErrorActionPreference = 'Stop'
$dir = $PSScriptRoot
$source = Get-Content -Raw "$dir/../../Plugins/org.secc.Jobs/Migrations/003_InactiveCommunicationOverrides.cs"
$up = [regex]::Match($source, '(?s)UpSql = @"(.*?)";').Groups[1].Value
if (!$up) { throw 'Migration SQL not found.' }
$check = Get-Content -Raw "$dir/001_check.sql"
$preview = Get-Content -Raw "$dir/002_delete_old_defined_values.sql"
$delete = $preview.Replace('@Preview BIT = 1', '@Preview BIT = 0').Replace('@BatchSize INT = 20000', '@BatchSize INT = 1')
$rollback = Get-Content -Raw "$dir/003_rollback.sql"
$db = 'OverrideTests_' + [guid]::NewGuid().ToString('N')
$connection = [System.Data.SqlClient.SqlConnection]::new('Server=(localdb)\MSSQLLocalDB;Database=master;Integrated Security=true;Pooling=false')
$connection.Open()

function Invoke-TestSql([string]$sql) {
    $cmd = $connection.CreateCommand()
    $cmd.CommandText = $sql
    $data = [System.Data.DataSet]::new()
    [void][System.Data.SqlClient.SqlDataAdapter]::new($cmd).Fill($data)
    return $data
}

function Assert-TestSql([string]$condition, [string]$message) {
    $null = Invoke-TestSql "IF NOT ($condition) THROW 51000, '$message', 1;"
}

function Assert-Rejected([string]$sql, [string]$reason) {
    try { $null = Invoke-TestSql $sql }
    catch {
        if ($_.Exception.GetBaseException().Number -ne 50000) { throw }
        return
    }
    throw $reason
}
$tbl = '_org_secc_Jobs_InactiveCommunicationOverride'
$migrate = "BEGIN TRANSACTION;`n$up`nCOMMIT TRANSACTION;"
$failed = 0
function Test-Scenario([string]$name, [scriptblock]$action) {
    $null = Invoke-TestSql @"
UPDATE ServiceJob SET IsActive=0;
DROP TABLE IF EXISTS $tbl;
TRUNCATE TABLE DefinedValue;
TRUNCATE TABLE DefinedType;
TRUNCATE TABLE AttributeValue;
INSERT DefinedType VALUES (1, 'Inactive Person Communication Overrides', NEWID());
INSERT DefinedValue (DefinedTypeId, [Value], [Description], [Guid]) VALUES (1, '10', '{"EmailPreference":0,"Phones":[]}', NEWID());
"@
    try { & $action; Write-Host "PASS $name" }
    catch {
        $script:failed++
        Write-Host "FAIL $name $_"
        $null = Invoke-TestSql 'IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;'
    }
}

try {
    $null = Invoke-TestSql "CREATE DATABASE [$db]"
    $connection.ChangeDatabase($db)
    $null = Invoke-TestSql @"
CREATE TABLE DefinedType (Id INT PRIMARY KEY, Name NVARCHAR(100), Guid UNIQUEIDENTIFIER);
CREATE TABLE DefinedValue (Id INT IDENTITY PRIMARY KEY, DefinedTypeId INT, [Value] NVARCHAR(250), [Description] NVARCHAR(MAX),
    Guid UNIQUEIDENTIFIER UNIQUE, CreatedDateTime DATETIME, ModifiedDateTime DATETIME, IsSystem BIT, IsActive BIT, [Order] INT);
CREATE TABLE ServiceJob (Id INT, Name NVARCHAR(100), Class NVARCHAR(200), IsActive BIT, CronExpression NVARCHAR(50), LastRunDateTime DATETIME, LastStatus NVARCHAR(50));
CREATE TABLE EntityType (Id INT, Name NVARCHAR(100));
CREATE TABLE Attribute (Id INT, EntityTypeId INT, [Key] NVARCHAR(100), EntityTypeQualifierValue NVARCHAR(200));
CREATE TABLE AttributeValue (AttributeId INT, EntityId INT, [Value] NVARCHAR(MAX));
INSERT ServiceJob (Id,Class,IsActive) VALUES (1,'org.secc.Jobs.DisableCommunicationsForInactivePeople',0), (2,'org.secc.Jobs.RestoreCommunicationsForReactivatedPeople',0);
INSERT EntityType VALUES (1,'Rock.Model.ServiceJob');
INSERT Attribute VALUES (1,1,'InactiveCommunicationOverridesDefinedType','org.secc.Jobs.DisableCommunicationsForInactivePeople');
"@
    Test-Scenario 'copy, retry, preview, partial cleanup, rollback' {
        $null = Invoke-TestSql $check
        $null = Invoke-TestSql "INSERT DefinedValue (DefinedTypeId,[Value],Description,Guid) VALUES (1,'11','{}',NEWID())"
        $null = Invoke-TestSql $migrate
        $null = Invoke-TestSql $migrate
        $null = Invoke-TestSql $preview
        Assert-TestSql "(SELECT COUNT(*) FROM $tbl) = 2 AND (SELECT COUNT(*) FROM DefinedValue) = 2" 'Wrong counts'
        $null = Invoke-TestSql $delete
        Assert-TestSql '(SELECT COUNT(*) FROM DefinedValue) = 1' 'Wrong batch size'
        $null = Invoke-TestSql $rollback
        Assert-TestSql "(SELECT COUNT(*) FROM DefinedValue d JOIN $tbl o ON o.Guid=d.Guid AND d.Description=o.SnapshotJson) = 2" 'Incomplete rollback'
    }
    Test-Scenario 'missing legacy type for installed jobs' {
        $null = Invoke-TestSql 'DELETE DefinedType'
        Assert-Rejected $migrate 'Installed jobs would run against an empty table'
    }
    Test-Scenario 'two competing sources' {
        $null = Invoke-TestSql "INSERT DefinedType VALUES (2,'Another source',NEWID()); INSERT AttributeValue SELECT 1,1,CONVERT(nvarchar(36),Guid) FROM DefinedType WHERE Id=2"
        Assert-Rejected $migrate 'Combined different Defined Types'
    }
    Test-Scenario 'invalid person Id aborts copy' {
        $null = Invoke-TestSql "UPDATE DefinedValue SET [Value]='abc'"
        Assert-Rejected $migrate 'Bad Id accepted'
        Assert-TestSql "OBJECT_ID('$tbl') IS NULL" 'Table left behind'
    }
    Test-Scenario 'replaced snapshot detected before deletion' {
        $null = Invoke-TestSql $migrate
        $null = Invoke-TestSql "UPDATE $tbl SET Guid=NEWID(), SnapshotJson='{}'"
        $report = Invoke-TestSql $check
        Assert-Rejected $delete 'Deleted the only copy of the original snapshot'
        if ($report.Tables[2].Rows[0].CopiedDifferently_ShouldBe0 -ne 1) { throw 'Mismatch not reported' }
    }
    Test-Scenario 'restore followed by another disable before rollback' {
        $null = Invoke-TestSql $migrate
        $null = Invoke-TestSql "UPDATE $tbl SET Guid=NEWID(), SnapshotJson='{}'"
        $null = Invoke-TestSql $rollback
        Assert-TestSql "EXISTS (SELECT 1 FROM DefinedValue d JOIN $tbl o ON d.Guid=o.Guid AND d.Description=o.SnapshotJson)" 'Rollback kept stale preferences'
    }
    Test-Scenario 'missing snapshot stops cleanup' {
        $null = Invoke-TestSql $migrate
        $null = Invoke-TestSql "DELETE $tbl"
        Assert-Rejected $delete 'Missing snapshot accepted'
    }
    Test-Scenario 'renamed source after job settings disappear' {
        $null = Invoke-TestSql "UPDATE DefinedType SET Name='Renamed'; INSERT AttributeValue SELECT 1,1,CONVERT(nvarchar(36),Guid) FROM DefinedType"
        $null = Invoke-TestSql $check
        $null = Invoke-TestSql $migrate
        $null = Invoke-TestSql "DELETE AttributeValue; INSERT DefinedType VALUES (2,'Inactive Person Communication Overrides',NEWID())"
        $null = Invoke-TestSql $delete
        Assert-TestSql 'NOT EXISTS (SELECT 1 FROM DefinedValue)' 'Wrong cleanup target'
        $null = Invoke-TestSql $rollback
        Assert-TestSql '(SELECT COUNT(*) FROM DefinedValue WHERE DefinedTypeId=1) = 1 AND NOT EXISTS (SELECT 1 FROM DefinedValue WHERE DefinedTypeId=2)' 'Wrong rollback target'
    }
    Test-Scenario 'jobs must be disabled' {
        $null = Invoke-TestSql $migrate
        $null = Invoke-TestSql 'UPDATE ServiceJob SET IsActive=1 WHERE Id=2'
        Assert-Rejected $delete 'Deleted with active job'
        Assert-Rejected $rollback 'Rolled back with active job'
    }
    Test-Scenario 'conflicting duplicate remains available for review' {
        $null = Invoke-TestSql "INSERT DefinedValue (DefinedTypeId,[Value],Description,Guid) VALUES (1,'10','{}',NEWID())"
        $null = Invoke-TestSql $migrate
        Assert-TestSql "EXISTS (SELECT 1 FROM $tbl o JOIN DefinedValue d ON d.Guid=o.Guid WHERE d.Id=1)" 'Wrong duplicate copied'
        Assert-Rejected $delete 'Conflicting duplicate deleted'
    }
    if ($failed) { throw "$failed failed" }
}
finally {
    $connection.ChangeDatabase('master')
    $null = Invoke-TestSql "DROP DATABASE IF EXISTS [$db]"
    $connection.Dispose()
}
