---
title: Settings, Data retention
kind: page
route: settings/retention
policy: admin
topics: [settings]
also: [retention, delete old data, purge, gdpr, records management, gallring, gallringsbeslut, gallra, lagringstid, bevarandetid, hur länge sparas data, radera gamla data, ta bort gamla loggar, rensa, städning, arkivering, granskningslogg, gamla anrop syns inte, historik saknas]
since: 0.18.0
generated: false
---

# Settings, Data retention

*Data retention*, on the *Settings* page, decides how long the gateway keeps the details of requests and the audit log.
Older data is removed every night.

## What it is for

*Data retention* keeps the database from growing for ever, and lets you follow your organisation's decision on how long such
records are kept (in Swedish _gallringsbeslut_). Set both periods from that decision before the gateway is used for real
work, because removed rows can only come back from a backup.

Costs and budgets do not suffer. Before the usage records of a month are removed, the gateway saves the month's totals per
key, team, department, model, provider and endpoint. Applications notice nothing.

## Who sees it

*Data retention* is seen and changed by gateway admins only, like everything on the *Settings* page. Other roles do not have
the page in their menu. Changes, and each use of *Run now*, are recorded in the audit log.

## What is on it

*Data retention* has two periods, the folded text *What is kept and what is removed*, and at the bottom the state of the
nightly removal with the button *Run now*.

### Usage data, days

*Usage data, days*, under *Data retention*, is how long the details of requests are kept. It is a whole number from 90 to
3,650, and 365 until someone changes it. It covers usage records, refused keys, failed attempts at providers and old budget
alerts. A budget alert is also kept for at least 13 months from the start of its budget period, however short the setting
is.

Whole calendar months are removed, so up to a month more than the setting is kept. With 365 days, a run on 27 December 2026
removes what is older than 1 December 2025.

For removed months, budgets, the usage summary and the CSV export still work from the monthly totals. The list of requests
and *PII incidents* are empty, and usage by day shows one row per month. Systems that read the Data API's feeds must fetch
their rows before they are removed.

### Audit log, days

*Audit log, days*, under *Data retention*, is how long the record of who changed what in the console is kept. It is a whole
number from 90 to 3,650, and 365 until someone changes it. Entries are removed one by one when they are older than that, not
by whole months, and nothing is saved in their place. Check what your archiving rules say before you shorten it.

### Keep the audit log for ever

*Keep the audit log for ever*, under *Data retention*, stops the removal of audit entries. It is off from the start. When it
is on, *Audit log, days* is hidden, and *Usage data, days* still applies to the rest.

### Run now

*Run now*, at the bottom of *Data retention*, starts the removal at once instead of waiting for the night. It uses the saved
settings, not what you have typed. It is greyed out while a run is going, and a message says when the run has finished.

The lines above the button say how far back usage records reach, what the next run will remove, when the last run was and
how many rows it removed. The nightly run is at 03:00 Swedish time, unless the deployment sets another time in
`Retention__RunAt`.

## What you can do here

Under *Data retention* you can change how long data is kept, and remove old data without waiting for the night.

### Change how long data is kept

To change how long usage data or the audit log is kept:

1. Open [Data retention](/settings/retention) and enter the new number of days, or tick *Keep the audit log for ever*.
2. Choose *Save changes*. The dialog *Change data retention?* says what will be removed.
3. Read it, and choose *Save retention*.

Nothing is removed until the next run. A longer period does not bring back what is already gone.

### Remove old data now

To remove old data at once, save the periods you want and then choose *Run now* under *Data retention*. The first run on a
gateway with years of usage can remove many rows, so start it at a quiet time.

## When something looks wrong

Most questions about *Data retention* are about data that is gone, or that is still there. The lines at the bottom of the
section answer both.

### Old requests are missing from Usage

If the requests of an old period are missing on the *Usage* page, they have probably been removed. Look at "Usage records
are kept from" at the bottom of *Data retention*: before that date there are only monthly totals. The details can only be
read from a backup taken before the removal.

### Old data is still there

If data older than the period is still there, look at the bottom of *Data retention*. A changed period applies from the next
run, and the date of that run is shown. Usage is removed by whole months, so days just past the period stay until their
month goes. If the last run failed or the nightly run is switched off, the removal is not finished or has not been done.

### The last run failed

If the last run says "failed", the admin API could not finish the removal. What it had removed stays removed, and the next
run continues where it stopped. The admin API's log has the reason. Choose *Run now* when the cause is fixed.

### The nightly run is switched off

If *Data retention* says "The nightly run is switched off", the deployment has set `Retention__Enabled` to `false` for the
admin API. Nothing is then removed except with *Run now*. Ask those who run the installation.

### The change is not saved

The message "Enter a whole number of days from 90 to 3 650." means that a period is empty or outside the limits.

The message "Someone changed this, after you opened it. Nothing was saved." means that another gateway admin saved
*Data retention* while you had it open. Choose *Load the new values*, which replaces what you entered, and make your change
again.

"The clean-up is already running." means that a run was started a moment ago. Wait for it to finish.

## Related

- [Audit log](audit.md)
- [Usage, requests and costs](usage-requests.md)
- [PII incidents](pii-incidents.md)
- [Data retention and request logging](../../docs/data-retention.md)
- [Data retention in the runbook](../../docs/runbook.md#data-retention)
- [Backup and restore](../../docs/runbook.md#backup-and-restore)
