# Email notifications

*From the next release*

Fors can email people when something needs attention. A gateway admin sets it up under **Settings > Email notifications**: the mail
server, who gets the emails and what each list is told about. It is off until then, and needs no change where Fors is deployed.

## What is sent

What the Overview shows under [Needs attention](admin-ui.md#needs-attention), in six topics. Each list chooses its own:

| Topic | Someone is told when |
|---|---|
| Providers | a provider rejects its credential, is out of credit or has an open circuit |
| Budgets | a budget or token quota passes one of its alert levels |
| Routes and routing rules | one fails, is ignored or needs an owner |
| Models | a model is no longer offered, or retires within 60 days |
| Keys | a key expires within 14 days |
| Prices | a model has no price, so its cost is not counted |

- **When:** Fors looks every 5 minutes and sends each list one email with everything that is new. The first email to a list holds what
  already needs attention.
- **Once:** a list is told once about each thing. It is told again only if the thing gets worse, concerns another model, or comes back
  after being gone for a day. A provider whose circuit opens and closes all day is one email.
- **Not sent:** that something is solved. The Overview shows what is left.

An email holds names (of departments, teams, keys, providers, models, routes and rules), amounts, and a link to the console. It never
holds prompts, answers, credentials, personal data that was found, or a provider's error text. Email is outside Fors, though: everyone
on the list, and whoever runs the mail servers on the way, can read those names.

## Departments

Each department can also be emailed about its own keys and budgets, at addresses it chooses. A department admin opens **Organisation**,
the department, and *Email notifications › Change*: a switch, and up to 20 addresses. Gateway admins can do the same for every department.

- **What:** a key in the department that expires within 14 days, and a budget or token quota of the department, its teams or keys that passes an
  alert level: what the department's admins see under *Needs attention*, and nothing about other departments.
- **It needs the mail server:** nothing is sent until a gateway admin has turned email notifications on, and the page says so. The gateway's own
  lists can be empty.
- **A wrong address** in one department stops nobody else's emails. It shows on the department's page and as *Emails not delivered* on the
  Overview, for the department's admins and the gateway admins.
- Off keeps the addresses. An inactive department is not emailed. Viewers and team admins cannot see the addresses.

A list under Settings with the topics *Budgets* or *Keys* is still told about every department.

## Set it up

1. **Mail server.** Use your organisation's own SMTP server or relay. Fill in its address, port, encryption, and a user name and password if
   it wants them. *Sender address* must be one the server lets Fors send from.
2. **Send a test** at the bottom of the page. It uses what is typed, saved or not, and says what the server answered.
3. **Add a list**, unless only departments are to be emailed, with a name, one or more addresses, and what they are told about. A shared mailbox is better than a person's own address:
   it keeps working when someone leaves, and stores no name in Fors.
4. Tick **Send email notifications** and save.

The **admin API** connects to the mail server, so that is what the firewall must let through ([network and ports](network-and-ports.md)).
On Kubernetes with the network policies, add the port to `fors-adminapi`.

| Encryption | Use |
|---|---|
| STARTTLS | The usual choice. Fors never goes on in plain text if the server does not offer it. |
| TLS | For servers that expect it from the start. |
| None | Only for a relay on your own network. A user name and password are never sent this way. |

A certificate from your own CA needs that CA in the services' trust store (`--ca-file`, [runbook](runbook.md#reverse-proxy-and-pki)).

**Microsoft 365:** Microsoft is retiring user name and password for SMTP in Exchange Online, and turns it off by default for existing
tenants at the end of December 2026
([Microsoft's timeline](https://techcommunity.microsoft.com/blog/exchange/updated-exchange-online-smtp-auth-basic-authentication-deprecation-timeline/4489835)).
Fors does not support OAuth for SMTP. Send through an on-premises server or a relay instead.

## When an email does not arrive

If the mail server refuses, the page says why, and *Emails not delivered* shows on the Overview. Nothing is lost: what a list was not told is
sent later. Fors tries again after 15 minutes, or within 5 when you save the settings.

| What you see | What to do |
|---|---|
| *Could not be reached*, *did not answer in time* | Usually the firewall, or a wrong port. The admin API needs to reach the server, not your browser. |
| *No secure connection* | Try the other kind of encryption, or add your CA to the trust store. |
| *Refused the user name or password* | Check them with the server's owner. For Microsoft 365, see above. |
| *Does not let the sender address send* | Ask for the address to be allowed, or use one that is. |
| *Refused one or more recipients* | An address on a list is wrong or gone. The others on the list got the email. |
| *The stored password can no longer be read* | The certificate that protects stored secrets was replaced. Enter the password again. |
| The server took it, but nothing arrived | Look in the junk folder, then ask the server's owner. |

## What is stored

- **The password** is encrypted like the provider credentials and is never shown again. It is only sent to the server, port and user name it
  was saved for: change one of them and you enter it again.
- **The addresses** are stored until you remove them. They are personal data when they belong to a person, so include them in your record of
  processing. The audit log records changes with the number of addresses on a list and their domains, not the addresses.
- **What a list has been told** is stored as ids, without text or addresses, and removed a day after the thing is solved.

`Admin:EmailNotificationMinutes` (5) changes how often Fors looks; 0 stops all notification emails whatever the settings say.

For messages in Teams or Slack, see [Alerts in Teams and Slack](alerts.md). The two are independent and can both be on.
