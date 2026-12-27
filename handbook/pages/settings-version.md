---
title: Settings, Version
kind: page
route: settings/version
policy: admin
topics: [settings]
also: [release, update, upgrade, changelog, version, vilken version, ny version, uppdatera, uppdatering, uppgradera, uppgradering, senaste versionen, versionsnyheter, kan inte nå github, ny märke i menyn]
since: 0.18.0
generated: false
---

# Settings, Version

The section *Version* under *Settings* shows which version of Fors is running and whether there is a newer release.

## What it is for

The section *Version* in *Settings* tells you when it is time to upgrade. It compares the version that is running with the
newest release on GitHub, and links to the release notes. It cannot upgrade anything itself: that is done where Fors is
installed, by whoever runs the servers.

## Who sees it

The section *Version*, like all of *Settings*, opens only for the role *Gateway admin*. Only gateway admins see the mark *New* at
*Settings* in the menu. Nobody can change anything in the section.

## What is on it

The section *Version* in *Settings* has two rows, *Running* and *Latest release*, and a line that says when the check was made.
When there is a newer release, a notice above them names it and links to its *Release notes*.

### Running

*Running*, in the section *Version*, is the version of the admin API, the part of Fors that serves this console. The mark beside
it says how it compares with the newest release:

| Mark | Meaning |
|---|---|
| *Up to date* | There is no newer release. |
| *Update available* | There is a newer release. |
| *Development build* | Fors was built locally and not from a release. It is never compared. |
| No mark | The check is switched off, has not succeeded yet, or found no release. |

The gateway has a version of its own. [Health & operations](ops.md#version) shows both.

### Latest release

*Latest release*, in the section *Version*, is the newest published release of Fors, with a link to it on GitHub and the time it
was published. Drafts and pre-releases are not counted. Without a release to show, it says one of these:

- "Not checked (switched off with `Admin:CheckForReleases`)": the check is turned off in the installation.
- "Could not reach GitHub": the admin API got no usable answer.
- "No release published yet": GitHub answered, but there is no release.

### When the check is made

The line under the rows in the section *Version* says when the admin API last asked GitHub. It asks at most every 6 hours, when a
gateway admin opens the console, so a new release can take some hours to show. After a failed check it waits 30 minutes before
it tries again. There is no button to check at once.

The admin API asks, never your browser. It sends the running version with the question, and nothing about your organisation or
its usage.

## What you can do here

In the section *Version* you find out whether to upgrade, and what the new release changes.

### Upgrade to a new release

To upgrade when the section *Version* says that a newer release is available:

1. Choose *Release notes* in the notice and read what the release changes.
2. Read about every release between yours and the new one in the [upgrade guide](../../docs/upgrade-guide.md). It says whether the
   update can be made without a stop, and what has to be done first.
3. Ask whoever runs the servers to upgrade. The [runbook](../../docs/runbook.md#releases) says how.
4. Open the section *Version* again. *Running* shows the new version, and the mark is *Up to date*.
5. Check on [Health & operations](/operations) that the gateway has the new version too.

### Turn off the check

To stop the admin API from asking GitHub, for example because it has no internet access, set `Admin__CheckForReleases=false` for
the admin API in the installation and restart it. This cannot be done in the console. The section *Version* then shows only the
version that is running, and you have to look for new releases yourself.

## When something looks wrong

The section *Version* depends on one call from the admin API to GitHub. Applications that use the gateway are not affected when
it fails.

### It says that GitHub could not be reached

If the section *Version* says "Could not reach GitHub", or that the check failed, the admin API could not get an answer from
`api.github.com`. If an earlier check succeeded, its result is still shown. Ask whoever runs the servers to let the admin API
make HTTPS calls to that address, port 443, or to turn off the check.
[Network and ports](../../docs/network-and-ports.md#outbound-egress) lists all addresses that Fors calls. The admin API's log
has the reason, in the line "Could not check GitHub for a newer release".

### The old version is still shown after an upgrade

If *Running* in the section *Version* still shows the old version after an upgrade, first reload the page. If it does not change,
the admin API still runs the old image. This happens when the installation uses the tag `latest` and the new image was not
fetched. The [runbook](../../docs/runbook.md#portainer-and-other-hosts-without-shell-access) says how to fetch it with
Portainer.

### A new release is not shown

If there is a new release that the section *Version* does not show, look at the time of the last check: the next one is made at
most 6 hours later. Pre-releases are never shown. A *Development build* shows the latest release, but never says that an update
is available.

## Related

- [Health & operations](ops.md)
- [Upgrade guide](../../docs/upgrade-guide.md)
- [Runbook](../../docs/runbook.md)
- [Updates without downtime](../../docs/zero-downtime-updates.md)
- [Network and ports](../../docs/network-and-ports.md)
