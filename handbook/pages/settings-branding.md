---
title: Settings, Branding
kind: page
route: settings/branding
policy: admin
topics: [settings]
also: [logo, name, organisation, municipality, appearance, logotyp, logga, kommunens namn, kommunnamn, organisationsnamn, byta logotyp, ladda upp logotyp, utseende, profil, varumärke, fel logotyp, logotypen syns inte]
since: 0.18.0
generated: false
---

# Settings, Branding

*Branding*, on the *Settings* page, sets the organisation name and the logo that the admin console shows.

## What it is for

*Branding* lets people see whose console they are signing in to. The logo replaces the built-in icon at the top of the menu,
in the header on a phone and on the sign-in page. The organisation name stands under "Fors" in the menu and in the text on
the sign-in page. Integrations can show the same name and logo.

It changes nothing for the applications that call the gateway.

## Who sees it

*Branding* is changed by gateway admins only, like everything on the *Settings* page. The name and the logo themselves are
seen by everyone who opens the console's address, also before they sign in. Changes are recorded in the audit log: the name,
and the logo's type, size and checksum but not the image.

## What is on it

*Branding* has a field for the name, and the logo with its buttons. The name is saved with *Save changes*. The logo is saved
as soon as you have chosen a file.

### Organisation name

*Organisation name*, under *Branding*, is shown under "Fors" in the menu and on the sign-in page, as in "Admin console for
Example kommun." It can have at most 80 characters. It is empty from the start, and then no name is shown. The name is left
out when the menu is narrow and in the header on a phone.

### Logo

*Logo*, under *Branding*, shows the present image, or *The built-in icon (no logo set)*. *Upload logo…* chooses a file, and
is called *Replace logo…* when there is a logo already.

The file must be PNG, JPEG, WebP or SVG and at most 256 KB. It is shown at 36 × 36 pixels, so a small, square image without
fine text works best. An SVG file may not contain scripts, `javascript:` links, event handlers or embedded HTML.

### Remove logo

*Remove logo…*, under *Branding*, is shown when there is a logo. After the question *Remove the logo?* the console shows the
built-in icon again, for everyone. The image is not kept, so save the file elsewhere if you may want it back.

## What you can do here

Under *Branding* you can set the name and the logo of your organisation.

### Show your organisation's name and logo

To show your organisation's name and logo in the console:

1. Open [Branding](/settings/branding), enter the *Organisation name* and choose *Save changes*.
2. Choose *Upload logo…* and pick the file. It is saved at once.
3. Look at the top of the menu, where both are shown.

You see the change at once. Others see it when they open or reload the console, after at most 30 seconds.

## When something looks wrong

A file that cannot be used as a logo is refused with a message under the buttons, and the old logo stays.

### The logo is refused

If a logo is refused under *Branding*, the message says why:

- "Choose a PNG, JPEG, WebP or SVG image." or "The logo must be a PNG, JPEG, WebP or SVG image.": the file is of another
  type. The content counts, so giving the file another name does not help. Export the image again in one of these formats.
- "The image is … KB; the limit is 256 KB.": make the image smaller. 200 × 200 pixels is more than enough.
- "SVG logos may not contain scripts, event handlers or embedded HTML.": use a PNG instead, or ask for a plain SVG file.

### Others still see the old name or logo

If a colleague still sees the old name or logo, ask them to reload the page. A console that is already open does not change
by itself.

### The change is not saved

"Use at most 80 characters." under *Organisation name* means that the name is too long. "Someone else changed the branding
at the same time. Reload the page and try again." means that two gateway admins saved at the same moment.

## Related

- [Settings, Sign-in](settings-sign-in.md)
- [Integrations](../../docs/integrations.md)
