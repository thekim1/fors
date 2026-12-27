---
title: Audit log
kind: page
route: audit
policy: admin
topics: [audit]
also: [audit trail, history, who changed, change log, traceability, revision, logg, revisionslogg, granskningslogg, ändringslogg, historik, spårbarhet, vem har ändrat, vem tog bort, vem skapade nyckeln, vem har sett hemligheten, vad har ändrats, posten saknas]
since: 0.18.0
generated: false
---

# Audit log

The *Audit log* page shows what has been changed in the admin console, by whom and when.

## What it is for

The *Audit log* page answers questions such as who revoked a key, when a price was changed and what a setting was before. Use
it when something stopped working after a change, and when you must show who has done what.

Every change made in the admin console is recorded, whichever role made it. Some things that change nothing are recorded too,
because they matter for security: showing or copying a key's secret, and exporting usage or the configuration.

The log holds no secrets, prompts or answers. Its entries cannot be changed or removed in the console.

## Who sees it

The *Audit log* page opens only for a *Gateway admin*, who sees all entries, for every department. For other roles it is not
in the menu, although their changes are in the log.

Opening the log is itself recorded, not in the log but as a
[security event](../reference/security-events.md#2006-admindataread). A security team can get the entries through the
[Data API](../../docs/data-access.md#access).

## What is on it

The *Audit log* page has two filters and a table with the newest entry first, 50 per page. There is no filter for time: turn
the pages to go back.

### Type

*Type*, a filter on the *Audit log* page, keeps the entries about one kind of thing, such as *Key*, *Team* or *Settings*.
Three of them are less obvious:

- *Configuration* is exports and imports of the whole configuration.
- *All keys* is when someone made the gateways read all keys again.
- *Usage* is exports of usage to a file, and costs that were filled in afterwards.

### Who

*Who*, a filter on the *Audit log* page, keeps the entries of one person. Write a part of the name or e-mail address that is
shown under *Actor*, in capital or small letters. You can also write the person's whole id at the identity provider. For
automatic changes, write the whole name, such as `system:price-list`.

### Columns

The table on the *Audit log* page has one row per change.

| Column | Shows |
|---|---|
| *Time* | When it was done, in Swedish time |
| *Actor* | Who did it: the name or e-mail address at the time, or an id if there was none |
| *Action* | What was done, as one word |
| *What* | The name of what was changed, and its type. A budget or an alert is shown by its owner's name. |
| *Details* | *Show* opens the rest |

The name under *What* is most often the one it had when the change was made. It can have another name today, or be deleted.
Some entries, such as those for a price, do not hold the name and show today's.

### Action

*Action*, on the *Audit log* page, is one of these words:

| Action | Means |
|---|---|
| `create`, `update`, `delete` | Something was added, changed or removed |
| `rotate`, `revoke` | A key was replaced or stopped |
| `reveal`, `copy` | Someone showed or copied a key's secret |
| `price` | A model got a new price, or missing costs were filled in |
| `availability` | A provider stopped or started offering a model, or changed the date it retires |
| `acknowledge` | A budget alert or a warning about a model was dealt with |
| `drain`, `circuit` | A provider was drained or taken back, or its circuit was opened or closed by hand |
| `reorder`, `reassign`, `deactivate` | Routing rules got another order or other owners, or were turned off when their owner was deleted |
| `run` | Someone started a task or a test by hand, such as the removal of old data or a test e-mail |
| `invalidate` | The gateways were told to read all keys again |
| `export`, `import` | Usage or the configuration was exported, or a configuration was imported |

### Details

*Details*, on the *Audit log* page, has *Show* on each row. It opens who made the change and from where, and then the change
itself.

- *Id* is the id of what was changed, and *Actor* the person's id at the identity provider.
- *Roles* are the person's roles and departments at the time.
- *Address* is the address the person came from. *Browser* is the program they used.
- *Session* is the same for everything done after one sign-in.
- *Request* is an id for finding the change in the admin console's technical logs. It cannot be looked up under *Usage*.

The change is written as JSON, with the values under `before` and under `after`. When something was created, `before` is
`null`, and when it was deleted, `after` is. The value of a secret is never recorded, only facts such as whether one is set.

### Automatic changes

Some entries on the *Audit log* page were not made by a person. Their *Actor* says what made them:

| Actor | Made by |
|---|---|
| `system:price-list` | The daily update of prices and model details from the price lists |
| `system:model-check` | The daily check of which models the providers offer |
| `manifest:` and a name | An integration that was set up from a file when Fors was installed or updated |

They have no roles, address or session.

## What you can do here

On the *Audit log* page you look things up. To undo a change, read the old values there and enter them again on the page they
belong to.

### Find out who changed something

To find out who changed something, open the *Audit log* page:

1. Set *Type* to the kind of thing, such as *Key* or *Routing rule*.
2. Look for its name under *What*. The newest change is at the top.
3. Choose *Show* and compare the values under `before` and `after`.

### See what one person has done

To see what one person has done, write a part of the name or e-mail address in the filter *Who* on the *Audit log* page.
Choose *Show* on an entry to see the address and the session. The filters are kept in the address, so the view can be sent to
another gateway admin.

### See who has had access to a key's secret

To see who has had access to a key's secret, set *Type* to *Key* on the *Audit log* page and look for the actions `reveal`
and `copy` on the key. Whoever made the entry `create` or `rotate` was shown the secret then. If someone should no longer
have it, rotate the key: see [Replace a key without a stop](keys.md#replace-a-key-without-a-stop).

## When something looks wrong

When something on the *Audit log* page looks wrong, clear the filters first with *Clear filters*. "No audit entries match."
is shown when the filters together leave nothing.

### Something that happened is not there

If something is missing from the *Audit log* page, it is probably not a kind of thing the log records:

- Signing in, signing out and attempts that were refused are security events, not audit entries. They go to the
  organisation's security monitoring. See [Security events](../../docs/security-events.md).
- Requests from applications are under [Usage](/usage?tab=requests).
- A change that could not be saved leaves no entry.
- The entry may be older than the log is kept, which is 365 days until a gateway admin changes it under
  [Data retention](/settings/retention). The log can also be kept for ever. Removed entries cannot be restored, except from a
  backup.

### A price or a model changed by itself

If a price or a model changed and nobody did it, look at *Actor* on the *Audit log* page. `system:price-list` means that the
daily update did it, and `system:model-check` that the daily check of the providers' models did. How they work is set under
[Model prices](/settings/model-prices) and [Model availability](/settings/model-availability).

### Everyone has the same address

If all entries on the *Audit log* page have the same *Address*, it is that of a reverse proxy in front of the admin console.
A gateway admin lists the proxy under [Trusted proxies](/settings/trusted-proxies). New entries then get the person's own
address; older ones keep what was recorded. If there is no *Address* at all, the installation may be set not to record it.

### The filter Who finds nothing

If *Who* on the *Audit log* page finds nobody, the person may have had another name when the entries were made: the log keeps
the name from that time. Try a shorter part of the name, the e-mail address, or the whole id from *Actor* under *Show*. A
part of an id is not enough.

## Related

- [Security events and data for other teams](../../docs/security-events.md)
- [Security events by number](../reference/security-events.md)
- [Data retention and request logging](../../docs/data-retention.md)
- [Keys](keys.md)
- [Roles and what they can open](../reference/roles.md)
