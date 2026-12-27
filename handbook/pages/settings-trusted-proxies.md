---
title: Settings, Trusted proxies
kind: page
route: settings/trusted-proxies
policy: admin
topics: [settings]
also: [proxy, omvänd proxy, reverse proxy, lastbalanserare, load balancer, nginx, betrodda proxyservrar, betrodd proxy, x-forwarded-for, ip-adress, klientadress, fel ip-adress, avsändaradress, address_not_allowed, adressen är inte tillåten, nyckeln fungerar inte från vår server, alla anrop kommer från samma adress]
since: 0.18.0
generated: false
---

# Settings, Trusted proxies

*Trusted proxies*, under *Settings*, tells the gateway which reverse proxies and load balancers stand in front of it, so that
it can see where a request really comes from.

## What it is for

*Trusted proxies* is needed when requests reach the gateway through a reverse proxy or load balancer. Every request then
seems to come from the proxy. The proxy adds the application's own address in the header `X-Forwarded-For`, but the gateway
only believes that header from the proxies listed here.

The list decides which address is used in four places:

- *Allowed client addresses* on a key. Without the list, a key with such addresses is refused.
- The address recorded when a key is refused.
- The limit on wrong keys from one address. Without the list, everyone behind the proxy shares it.
- The address of the administrator in the audit log.

Leave the list empty when applications connect to the gateway directly. That is how it is from the start.

## Who sees it

*Trusted proxies*, like all of *Settings*, opens only for a *Gateway admin*. Everyone else sees neither the list nor the menu
item. A key manager whose key is refused because a proxy is missing has to ask a gateway admin.

## What is on it

*Trusted proxies* has a box about your own connection, the field *Proxy addresses*, a list of advice under *Before you change
this* and the date of the last change.

### Your own connection

The box at the top of *Trusted proxies* shows the address your browser's request to the admin console came from, and what
`X-Forwarded-For` said. If the header was there, the address is probably your proxy's. It is the one to list, if the gateway
is behind the same proxy.

*Add*, with that address on the button, puts it in *Proxy addresses*. Nothing is saved until you save the list. The button is
there when the request had the header and the list does not have exactly that address, also when a network in the list
already covers it.

### Proxy addresses

*Proxy addresses*, under *Trusted proxies*, holds the proxies the gateway believes. Enter an IP address such as `10.0.0.5` or
a network such as `10.0.1.0/28`, and press Enter. You can paste several at once. At most 100 are allowed.

List only the addresses of proxies you run yourselves. A trusted address can claim to be any client, so a network where
applications or people also sit lets them past the addresses set on keys. A network that covers every address, such as
`0.0.0.0/0`, is refused.

If requests pass several proxies in a row, list all of them. The gateway reads the header from the right and takes the first
address that is not a trusted proxy.

## What you can do here

Under *Trusted proxies* you list a proxy, or remove one that is no longer used. Every change is recorded in the audit log.

### List your proxy

To let the gateway see the applications' own addresses, list the proxy in front of it:

1. Check that the proxy adds the client's address to `X-Forwarded-For`. For nginx the value is `$proxy_add_x_forwarded_for`.
2. Open [Trusted proxies](/settings/trusted-proxies).
3. Choose *Add* in the box about your own connection, if the gateway is behind the same proxy as the admin console. Otherwise
   enter the proxy's address in *Proxy addresses*.
4. Choose *Save changes*. The dialog *Change trusted proxies?* says what will happen.
5. Read the addresses in it and choose *Save proxies*.

The gateway uses the new list within seconds, without a restart. Then let an application with *Allowed client addresses* on
its key send a request, to see that it is accepted.

### Remove a proxy

To remove a proxy from *Trusted proxies*, choose × beside its address, *Save changes* and then *Save proxies*. If requests
still come through that proxy, keys with *Allowed client addresses* are refused from then on.

## When something looks wrong

A wrong list under *Trusted proxies* mostly affects keys that have *Allowed client addresses*. Other keys keep working.

### A key is refused with address_not_allowed

The error code `address_not_allowed` means that the gateway saw an address that is not among the key's *Allowed client
addresses*. When the application is on the right server, the gateway probably sees the proxy's address instead:

1. Check that the proxy is in *Proxy addresses*. If there are several in a row, all must be there.
2. Check that the proxy adds the client's address to `X-Forwarded-For`.
3. In Docker, a proxy reaches the gateway from an address on the Docker network, not from the server's own. List that one.
4. If the application uses IPv6, the key must have its IPv6 address too.

### Applications get 429 because of someone else's wrong key

The message "Too many requests with a missing or invalid API key from this address." means that one address has sent too many
wrong keys in a minute, 60 unless whoever runs Fors has changed it. If the proxy is not under *Trusted proxies*, everyone
behind it counts as one address. Keys the gateway has used recently still work, but others are refused until the minute is
over. List the proxy, and the limit counts each client by itself.

### An address is not accepted

When *Proxy addresses* refuses what you entered, the message says which entry is wrong:

- "… is not an IP address or network.": enter an address and not a host name.
- "… is not a network address. Did you mean …?": the address is inside a network. Use the suggested one if you mean the whole
  network, or leave out the part from the slash if you mean one address.
- "… would trust every caller. List the proxy’s own addresses.": the entry ends with `/0`, which means every address.

### Load the new values

*Load the new values* is shown when someone else changed *Trusted proxies* after you opened it. Nothing of yours was saved.
Choose it to see their list, and make your change again. What you had entered is replaced, so note it first.

## Related

- [Restricting a key to client addresses](../../docs/client-addresses.md)
- [Allowed client addresses on a key](keys.md#allowed-client-addresses)
- [What the reverse proxy must allow](../../docs/network-and-ports.md#what-the-reverse-proxy-must-allow)
- [Client addresses and trusted proxies in the runbook](../../docs/runbook.md#client-addresses-and-trusted-proxies)
- [Settings by section](../reference/settings.md#trusted-proxies)
