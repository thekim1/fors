---
title: Settings, Request logging
kind: page
route: settings/request-logging
policy: admin
topics: [settings]
also: [log, logging, gateway log, container log, troubleshooting, debug, logg, loggning, loggar, logga alla anrop, anropslogg, felsökning, felsöka, anrop syns inte i loggen, loggen är tom, loggas prompter, sparas frågorna, slå på loggning]
since: 0.18.0
generated: false
---

# Settings, Request logging

*Request logging*, on the *Settings* page, decides whether the gateway's own log has a line for every request or only for
those with a problem.

## What it is for

*Request logging* is for troubleshooting. The gateway log normally has one line for each refused, failed or cancelled
request. Turn on logging of every request when you need to follow successful ones there too, for example to watch an
application's traffic live in the container or in your log system.

You do not need it to see that a request was made. Every request with a valid key is recorded either way, with its time,
key, model, tokens, cost and outcome, and is shown under [Usage](/usage?tab=requests). What people write and what the models
answer is never logged or stored, whatever you choose here.

## Who sees it

*Request logging* is seen and changed by gateway admins only, like everything on the *Settings* page. Other roles do not
have the page in their menu. Turning it on or off is recorded in the audit log.

## What is on it

*Request logging* shows the present state, an explanation of what is recorded, the folded text *What it costs*, and the
controls to turn logging on or off. The state is *Off: problem requests only* from the start, or says until when it is on.

### How long

*How long*, under *Request logging*, is shown while logging of every request is off. *For 24 hours* is chosen from the
start, and then the gateway goes back to normal by itself. With *No time limit* it goes on until someone turns it off.

### Log every request

*Log every request…*, under *Request logging*, turns the logging on after a question. It reaches every gateway instance
within seconds, without a restart. At ordinary traffic it adds a few microseconds to a request.

Each line has the request's ID, the key's prefix, the model, the provider, the status, the time it took and the number of
fallbacks. In load tests the highest traffic the gateway could handle fell by 6 to 14 percent. The log grows by about 200
bytes per request, some 200 MB for a million requests.

### Turn off

*Turn off…*, under *Request logging*, is shown while every request is logged. After a question, the gateway goes back to
logging only refused, failed and cancelled requests. Lines already written stay in the log.

## What you can do here

Under *Request logging* you can turn the logging of every request on for a while, and off again.

### Follow an application's requests in the log

To see successful requests in the gateway log while you troubleshoot:

1. Open [Request logging](/settings/request-logging) and choose *For 24 hours*.
2. Choose *Log every request…*, and then *Turn on*.
3. Let the application send its requests, and look for the prefix of its key in the gateway's log.
4. Choose *Turn off…* and then *Turn off* when you are done, or let the 24 hours pass.

To get 24 new hours, or to change to *No time limit*, turn the logging off and on again.

## When something looks wrong

If a request seems to be missing, look under [Usage](/usage?tab=requests) before you change *Request logging*.

### A successful request is not in the log

A successful request is only in the gateway log if logging of every request was on when it was made. Turning it on does not
add earlier ones: find those on the *Usage* page. If logging is on and there are still no lines, the deployment may have set
the gateway's log level higher than `Information`. Ask those who run the installation.

### The logging stopped by itself

If the lines for successful requests have stopped, the 24 hours have probably passed. The state under *Request logging* is
then *Off: problem requests only*. Turn it on again if you still need it.

### The log grows too fast

If the gateway log has grown a lot, check that logging of every request was not left on with *No time limit*. The state then
says *On, no time limit*. Choose *Turn off…*. How long old lines are kept is decided in your log system, not in Fors.

## Related

- [Usage, requests and costs](usage-requests.md)
- [Settings, Data retention](settings-retention.md)
- [Request logging in the documentation](../../docs/data-retention.md#request-logging)
- [Health and troubleshooting](../../docs/runbook.md#health-and-troubleshooting)
