# ROCK-9642: move Inactive Person Communication Overrides out of Defined Values

The two communication preference jobs saved each inactive person's original email and SMS preferences
as a Defined Value. There are more than 320,000 of them, and Rock loads every Defined Value into cache
each time a node starts. They now live in `_org_secc_Jobs_InactiveCommunicationOverride`.

Migration `003_InactiveCommunicationOverrides` creates the table and copies the rows when Rock starts
after the deploy. It leaves the old Defined Values alone. The scripts here are for a person to run.

## Steps

1. Before the deploy, turn off both jobs: **SECC | Disable Communications for Inactive People** and
   **SECC | Restore Communications for Reactivated People**. A node still on the old code must not run
   them after the copy.
2. Run `001_check.sql`. `NotAPersonId_ShouldBe0` must be 0, or the migration will refuse to copy.
3. Deploy, and let every node start on the new version.
4. Run `001_check.sql` again. `NewEntries` must equal `OldPeople`, and `OldEntriesNotInNewTable` and
   `CopiedDifferently_ShouldBe0` must be 0. If the table is missing, look in the Exception List for
   the migration error; the jobs fail without changing anyone until it exists.
5. Run `002_delete_old_defined_values.sql` as it is (preview). Then set `@Preview = 0` and run one
   batch outside busy hours. Raise `@MaxBatches` once you know how long a batch takes.
6. Turn the jobs back on. The "Defined Type" setting is gone from both; the other settings are kept.

Nodes drop the old values from memory at their next restart.

If the restore job ran between steps 3 and 5, the people it restored are no longer in the new table, so
`OldEntriesNotInNewTable` is above 0 and `002` stops. Check that the number matches the job's
"Restored communications for" count, then set `@ExpectedMissing` to it.

## Going back

Run `003_rollback.sql` before putting the older `org.secc.Jobs` back. Without the old rows, that version
would record "do not email" as the original preference of people it has already disabled.
