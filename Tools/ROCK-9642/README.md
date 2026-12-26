# ROCK-9642: move Inactive Person Communication Overrides out of Defined Values

The two communication preference jobs saved each inactive person's original email and SMS preferences
as a Defined Value. There are more than 320,000 of them, and Rock loads every Defined Value into cache
each time a node starts. They now live in `_org_secc_Jobs_InactiveCommunicationOverride`.

Migration `003_InactiveCommunicationOverrides` creates the table and copies the rows when Rock starts
after the deploy. It leaves the old Defined Values alone. The scripts here are for a person to run.

## Steps

1. Before the deploy, disable **SECC | Disable Communications for Inactive People** and
   **SECC | Restore Communications for Reactivated People**. Wait for any running instances
   to finish.
2. Run `001_check.sql`. Confirm the Defined Type Id matches the setting on both jobs and
   `NotAPersonId_ShouldBe0` is 0. Resolve missing or competing sources before deploying.
   The migration records the source GUID on the table so the scripts still find the same type
   after Rock removes the job setting.
3. Deploy, and let every node start on the new version.
4. Run `001_check.sql` again. `NewEntries` must equal `OldPeople`, and `OldEntriesNotInNewTable` and
   `CopiedDifferently_ShouldBe0` must be 0. If the table is missing, look in the Exception List for
   the migration error. The jobs fail without changing anyone until the table exists.
5. Run `002_delete_old_defined_values.sql` as it is (preview). Then set `@Preview = 0` and run one
   batch outside busy hours. Raise `@MaxBatches` once you know how long a batch takes.
   Continue until `Remaining` is 0.
6. Turn the jobs back on. The "Defined Type" setting is gone from both; the other settings are kept.

Nodes drop the old values from memory at their next restart.

If a saved preference is missing or differs, stop and reconcile the affected people before
deleting anything. This can happen if a job ran during the deploy or a person had conflicting
legacy entries. The migration keeps the oldest entry for each person. Cleanup checks the content
of every old entry, including duplicates.

## Going back

Disable both jobs, wait for them to finish, then run `003_rollback.sql` while the new table still
holds the current preferences. It replaces stale entries even if a person was restored and disabled
again. On every node, switch back to the older plugin before re-enabling either job. Verify both
jobs point to the original Defined Type again and reselect it if Rock removed the setting.

Before a later upgrade, follow the reset instructions in `003_rollback.sql` with the jobs off.
Otherwise the migration will skip the existing table and miss changes made by the older jobs.

## Regression checks

Run `./Test-Overrides.ps1` from this directory with SQL Server LocalDB installed. It creates a
temporary database with synthetic tables, exercises the migration and scripts, and drops it on exit.
