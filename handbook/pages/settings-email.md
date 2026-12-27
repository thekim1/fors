---
title: Settings, Email notifications
kind: page
route: settings/email
policy: admin
topics: [settings]
also: [email, mail, smtp, notifications, recipients, mail server, relay, starttls, e-post, mejl, epost, avisering, aviseringar, meddelanden, mottagare, sändlista, mejlserver, e-postserver, avsändaradress, få mejl vid fel, budgetvarning, mejlet kommer inte fram, inga mejl kommer, får inga aviseringar, skräppost, testa mejl]
since: 0.18.0
generated: false
---

# Settings, Email notifications

*Email notifications*, on the *Settings* page, decides who gets an email when something needs attention, and through which
mail server it is sent.

## What it is for

*Email notifications* tells people about problems without their having to open the console. The emails are about the same
things as *Needs attention* on *Overview*: a provider that fails, a budget that is running out, a model that will be
retired.

The admin API looks every 5 minutes and sends each list one email with everything that is new. A list is told once about
each thing. It is told again only if the thing gets worse, concerns another model, or comes back after being gone for a day.
No email says that something is solved.

Emails hold names and amounts and a link to the console, never prompts, answers or credentials.

## Who sees it

*Email notifications* under *Settings* is seen and changed by gateway admins only. The recipients of a list need no account
in Fors. A department can also have recipients of its own, for its own keys and budgets: its department
admin or a gateway admin sets them on the [Organisation](/organisation) page. They get emails only when the mail server is
set up here and *Send email notifications* is on.

Changes are recorded in the audit log, with the number of addresses on each list and their domains, not the addresses.

## What is on it

*Email notifications* has a switch, the lists under *Who is told about what*, the *Mail server*, and *Send a test*. If the
last email could not be delivered, a message at the top says why. Everything but the test is saved with *Save changes*.

### Send email notifications

*Send email notifications*, under *Email notifications*, turns all emails on or off, also those to departments. It is off
from the start. When it is on, the mail server's address and a sender address must be filled in. Turning it off keeps the
lists and the server, so you can turn it on again later.

### Who is told about what

*Who is told about what*, under *Email notifications*, holds the lists of recipients, at most 20. *Add list* adds an empty
one, and *Remove* takes one away. Neither counts until you save. No list is needed if only departments are to get emails.

The first email to a new list holds everything it is told about that needs attention already. Later ones hold only what is
new.

### Name

*Name*, on a list under *Email notifications*, says who the list is for, such as "Operations". It is also written at the end
of each email. It is required and can have at most 100 characters. Changing it does not send anything again.

### Email addresses

*Email addresses*, on a list under *Email notifications*, holds 1 to 50 addresses, one per line. Addresses separated by
commas or semicolons work too. Everyone on the list sees the others. Use a shared mailbox where you can: it keeps working
when someone leaves, and no person's address is stored.

### Tell them about

*Tell them about*, on a list under *Email notifications*, chooses what the list is told about. At least one is required. A
new list has the first four.

| Choice | An email is sent when |
|---|---|
| *Providers* | A provider rejects its credential, is out of credit or has an open circuit. |
| *Budgets* | A budget or token quota passes one of its alert levels. |
| *Routes and routing rules* | One fails, is ignored or needs an owner. |
| *Models* | A model is no longer offered, or retires within 60 days. |
| *Keys* | A key expires within 14 days. |
| *Prices* | A model has no price, so its cost is not counted. |

Lists here are told about every department.

### Server

*Server*, under *Mail server* in *Email notifications*, is the name or IP address of your organisation's own SMTP server or
relay, without a port or `https://`. The admin API connects to it, not your browser, so the firewall must let the admin API
through.

### Port

*Port*, under *Mail server* in *Email notifications*, is 587 from the start. It follows *Encryption* when you change that,
unless you have entered a port of your own. "Enter a port from 1 to 65535." means that it is not a number, or is too high.

### Encryption

*Encryption*, under *Mail server* in *Email notifications*, says how the connection is protected. Ask whoever runs the mail
server if you are not sure.

| Choice | Use |
|---|---|
| *STARTTLS (usually port 587)* | The usual choice, and the one from the start. If the server does not offer it, nothing is sent. |
| *TLS (usually port 465)* | For servers that expect encryption from the first moment. |
| *None, internal relay only (usually port 25)* | Only for a relay on your own network, and never with a user name. |

### User name

*User name*, under *Mail server* in *Email notifications*, is what Fors signs in to the mail server with. Leave it empty if
the server takes mail without signing in. Only a user name and a password are supported, not OAuth. For Microsoft 365, send
through an on-premises server or a relay instead.

### Password

*Password*, under *Mail server* in *Email notifications*, can be filled in when there is a user name. It is stored encrypted
and never shown again. An empty field keeps the stored one. The stored password is only sent to the server, port and user
name it was saved for, so if you change one of them you must enter it again.

### Sender address

*Sender address*, under *Mail server* in *Email notifications*, is the address the emails come from. The mail server must
allow Fors to send from it. The name "Fors" is shown with it.

### Address of this console

*Address of this console*, under *Mail server* in *Email notifications*, is used for the link in the emails. The first time,
it is filled in with the address you are using. If it is empty, the emails have no link.

### Send to

*Send to*, under *Send a test* in *Email notifications*, is the address that gets the test. *Send test email* uses the mail
server as it is on the page, saved or not, and says how the server answered. It does not use the lists.

## What you can do here

Under *Email notifications* you can set up the mail server, choose who is told about what, and test that emails arrive.

### Set up email notifications

To start sending emails when something needs attention:

1. Open [Email notifications](/settings/email) and fill in *Server*, *Encryption*, *Port* and *Sender address*. Fill in
   *User name* and *Password* if the server wants them.
2. Enter your own address under *Send to* and choose *Send test email*. Check that the email arrives.
3. Choose *Add list*, enter a *Name* and the *Email addresses*, and tick what to tell them about.
4. Tick *Send email notifications* and choose *Save changes*.

If something needs attention already, the first email comes within about 5 minutes. Otherwise it comes when something does.

### Take a person off a list

To stop emails to a person, delete the address under *Email addresses* on each list that has it, and choose *Save changes*.
A list must have at least one address, so use *Remove* if that was the only one. The person may also be among a department's
own recipients: look on the [Organisation](/organisation) page.

## When something looks wrong

Use *Send test email* first when emails do not work. The answer says whether the fault is in the mail server's settings.

### The mail server cannot be reached or refuses the email

If the test fails, or *Email notifications* says "The last email was not delivered to everyone", the message says why:

| Message | What to do |
|---|---|
| "The mail server could not be reached." or "The mail server did not answer in time." | Check *Server*, *Port* and *Encryption*. Then ask for the firewall to let the admin API through. |
| "No secure connection could be made." | Try the other kind of *Encryption*. If the certificate is from your own CA, those who run Fors must add the CA. |
| "The mail server refused the user name or password, or does not allow signing in this way." | Enter both again. Ask the server's owner if signing in with a password is allowed. |
| "The mail server does not let the sender address send." | Ask the server's owner to allow the address, or use another one. |
| "The mail server refused one or more recipients." | An address on a list is wrong or gone. Correct it. |
| "The mail server refused the message." | Send a test, and give the server's owner the number it shows. |
| "The stored password can no longer be read. Enter it again." | Enter the *Password* and save. |

A failed test can also show a number such as "(SMTP 550)". It is the mail server's own code, useful to its owner.

### What happens to an email that failed

An email that no recipient got is not lost. Fors tries again after 15 minutes, or within about 5 minutes when you have saved
*Email notifications*. If the server refused only some of the addresses, the others got the email and it is not sent again
to the refused ones. *Emails not delivered* is shown under *Needs attention* on *Overview* until a later email gets through
or you save the settings.

### No emails come although the test works

If the test arrives but no notifications come, check in this order:

1. *Send email notifications* is ticked and saved.
2. The list has the right choices under *Tell them about*.
3. There is something new. A list is not told twice about the same thing. "Last notification sent" at the bottom of
   *Email notifications* says when an email last went out.
4. The deployment has not turned the emails off with `Admin__EmailNotificationMinutes` set to 0.

If the server took the test but it did not arrive, look in the junk folder and then ask the mail server's owner.

### The settings cannot be saved

If *Email notifications* cannot be saved, the message stands at the field it is about:

- "Enter the password again when you change the server, port or user name.": the stored password is never sent to a new
  address.
- "Enter the password for this user name, or leave the user name empty.": no password is stored for it yet.
- "A user name and password are only sent over TLS.": choose another *Encryption*, or empty *User name*.
- "Enter 1 to 50 email addresses." or "Choose at least one thing to be told about.": fill in the list or remove it.
- "Nothing was saved." with the name of a colleague: they saved while you had the page open. Choose *Load the new values*,
  which replaces what you entered, and make your change again.

## Related

- [Overview](overview.md)
- [Organisation](organisation.md)
- [Settings, Alerts](settings-alerts.md)
- [Emails not delivered](../reference/attention.md#emails-not-delivered)
- [Email notifications in the documentation](../../docs/email-notifications.md)
- [Network and ports](../../docs/network-and-ports.md#admin-api)
