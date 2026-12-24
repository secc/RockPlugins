<!--
Copyright Southeast Christian Church

Licensed under the  Southeast Christian Church License (the "License");
you may not use this file except in compliance with the License.
A copy of the License should be included with this file.

Unless required by applicable law or agreed to in writing, software
distributed under the License is distributed on an "AS IS" BASIS,
WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
See the License for the specific language governing permissions and
limitations under the License.
-->
# Rock upgrade checks

Runs the SECC plugins on two Rock sites on one computer, an old version and a new one, and shows what
differs. Built for the Rock 1.16.12 to 19.11 upgrade (ROCK-9087).

Run it by hand. It is not part of the pipeline.

**LocalDB only.** Starting a newer Rock version upgrades the database it points at. `run.ps1` reads both
connection strings first and refuses to start anything that is not `(localdb)\...`. Never point either
site at a shared database.

## Set up

1. Two built Rock sites with the SECC plugins, each with its own LocalDB database. Use copies you can
   throw away. Start both from the same database backup, because some checks compare data.
   - The old site needs the plugins from `master`, including PR #412 (SMS numbers on recurring
     communications). `Tools\build-plugin.ps1 -All -NoCopy` builds them without changing a Rock folder;
     copy the DLLs to the site yourself.
   - The checks expect Rock's sample data.
2. In this folder run `npm install`. The browser checks use the installed Chrome.
3. Copy `config.example.json` to `config.local.json` (ignored by git) and fill it in:

| Setting | What |
| --- | --- |
| `old`, `new` | The RockWeb folder and a free port for each site |
| `login` | A Rock administrator on both sites |
| `registrationIds` | Registrations to open. The last one is edited and put back |
| `kiosk.name`, `kiosk.searchPageId` | A kiosk with a kiosk type that is open now, and the page with the Quick Search block |
| `kiosk.phone`, `kiosk.family` | The family to check in. The example is the Decker family from the sample data |

A check without its setting is skipped, and the output says so.

## Run

```powershell
.\run.ps1                                # everything
.\run.ps1 actions,jobs -KeepRunning      # some checks, and leave the sites running for the next run
.\run.ps1 -NewOnly                       # only the new site, against the saved 1.16.12 results
.\run.ps1 actions,jobs -SaveBaseline     # save the old site's results again
```

A cold start takes two to three minutes, and the checks after it about five. The exit code is 0 when everything is the same.
Full output is in `results\old` and `results\new`.

## Checks

| Check | What it compares | Data |
| --- | --- | --- |
| `actions` | 37 runs of the custom workflow actions: people, SMS, discount codes, attribute matrixes, workflow control, connections, schedules, files | Its own, undone |
| `jobs` | 12 runs of scheduled jobs: attendance and medication reminders, recurring communications, inactive people, closing workflows, event check-in relationships, check-in schedules, first attendance | Its own, undone |
| `blocks` | Every SECC block on an empty page, on an internal and a public site: the exception it throws, or the errors and warnings it shows | None |
| `rest` | Read-only plugin REST addresses | Sample data |
| `login` | The OAuth login block, wrong and right password | The login in the config |
| `recurring` | Adding a recurring text with a phone number, and opening it again | Added, then deleted |
| `registration` | Registration detail: view, payments, edit, save, and the form for a new registration | The registrations in the config |
| `kiosk` | Phone search, class choices, check-in, saved attendance and label contents | The family's check-ins of today are deleted before and after |

`actions` and `jobs` call pages in `probe\`, which `run.ps1` copies into each site and removes at the end.
Each case runs in a transaction that is never completed, so its data is not kept. Email goes to a listener
inside the page and texts go to the SmsCapture plugin. Nothing is sent. The pages answer only on this
computer and only on LocalDB.

## Differences

A difference is a bug, or a change Rock made on purpose. For the second kind, add it to `known.json` with
the reason. Known differences are listed in every run.

If a case says the transaction ended early, some Rock code opened a second connection. Its result is not
reliable and it may have left rows behind.

## Not covered

- Attendance analytics: the stored procedures exist only in production.
- A paid registration through the registration cart: needs a test gateway.
- PDF and image creation, PayPal, and SMS login.
- Jobs that call other services: FrontPorch, Pushpay, LeagueApps, ServiceReef, Microframe.
- How pages look. Many blocks need settings or data. On an empty page about 50 of the 380
  page loads throw the same exception on both versions, so `blocks` proves only that they compile and start.

Last updated: 2026-12-23
