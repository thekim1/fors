---
title: Security events by number
kind: reference
policy: admin
topics: [security, siem]
also: [säkerhetshändelser, säkerhetslogg, loggning, övervakning]
since: 0.18.0
generated: true
sources: [src/Fors.Infrastructure/Security/SecurityEvents.cs]
---

# Security events by number

The security events the services log for security monitoring, by number and name.

## What is a security event?

A security event is a log record that the services write for the organisation's security monitoring (a SIEM), under the log category `Fors.Security`, with a number and a name that never change. [Security events and data for other teams](../../docs/security-events.md) says how to collect them and which alerts to set up, and [data access](../../docs/data-access.md) what each one carries.

## 1001 gateway.auth.failed

The security event 1001, `gateway.auth.failed`, has the level Warning. Its log line reads “Authentication failed: {Reason} on {Endpoint} x{Count} from {SourceAddress} (key {KeyId} {KeyPrefix}, team {TeamId}, department {DepartmentId}) between {FirstSeen} and {LastSeen}”, where each word in braces is a field of the record.

## 1002 gateway.pii.action

The security event 1002, `gateway.pii.action`, has the level Information. Its log line reads “Personal data {Action} in request {RequestId} on {Endpoint} ({Categories}); key {KeyId} {KeyPrefix}, team {TeamId}, department {DepartmentId}”, where each word in braces is a field of the record.

## 1003 gateway.request.refused

The security event 1003, `gateway.request.refused`, has the level Information. Its log line reads “Request {RequestId} on {Endpoint} refused by policy: {ErrorCode}; key {KeyId} {KeyPrefix}, team {TeamId}, department {DepartmentId}”, where each word in braces is a field of the record.

## 1005 gateway.content.flagged

The security event 1005, `gateway.content.flagged`, has the level Information. Its log line reads “Content guard {Action} {Part} of request {RequestId} on {Endpoint} ({Flags}); key {KeyId} {KeyPrefix}, team {TeamId}, department {DepartmentId}”, where each word in braces is a field of the record.

## 1006 gateway.delegation.refused

The security event 1006, `gateway.delegation.refused`, has the level Warning. Its log line reads “Key {KeyId} {KeyPrefix} (team {TeamId}, department {DepartmentId}) may not act as {OnBehalfOf} on {Endpoint}: {Reason}; request {RequestId}”, where each word in braces is a field of the record.

## 2001 admin.change

The security event 2001, `admin.change`, has the level Information. Its log line reads “Admin {Actor}: {Action} {EntityType} {EntityId}”, where each word in braces is a field of the record.

## 2002 admin.signin

The security event 2002, `admin.signin`, has the level Information. Its log line reads “Admin {Actor} signed in from {SourceAddress} with roles {Roles}, departments {Departments}; session {SessionId}”, where each word in braces is a field of the record.

## 2003 admin.signout

The security event 2003, `admin.signout`, has the level Information. Its log line reads “Admin {Actor} signed out from {SourceAddress}; session {SessionId}”, where each word in braces is a field of the record.

## 2004 admin.session.extended

The security event 2004, `admin.session.extended`, has the level Information. Its log line reads “Admin {Actor} extended session {SessionId} until {ExpiresAt} from {SourceAddress}”, where each word in braces is a field of the record.

## 2005 admin.access.denied

The security event 2005, `admin.access.denied`, has the level Warning. Its log line reads “Admin {Actor} was refused {Method} {Path} x{Count} from {SourceAddress} (roles {Roles})”, where each word in braces is a field of the record.

## 2006 admin.data.read

The security event 2006, `admin.data.read`, has the level Information. Its log line reads “Admin {Actor} read {Path}{Query} from {SourceAddress}”, where each word in braces is a field of the record.

## 2007 admin.signin.failed

The security event 2007, `admin.signin.failed`, has the level Warning. Its log line reads “Admin sign-in failed: {Reason} from {SourceAddress}”, where each word in braces is a field of the record.

## 2008 admin.setup.opened

The security event 2008, `admin.setup.opened`, has the level Warning. Setup mode opened at the admin API's start: `first_run` or `reopen`. Never the setup code. Its log line reads “Setup mode opened ({Kind}) until {EndsAt}”, where each word in braces is a field of the record.

## 2009 admin.setup.code_refused

The security event 2009, `admin.setup.code_refused`, has the level Warning. Wrong setup codes, sampled: at most one event per 10 seconds per instance, `Count` the wrong codes since the last one. Its log line reads “Setup code refused from {SourceAddress}: {Count} wrong codes since the last event”, where each word in braces is a field of the record.

## 2010 admin.setup.session

The security event 2010, `admin.setup.session`, has the level Warning. A setup session started for a correct setup code; `SessionId` is `setup-` and the session's row id, never its cookie. Its log line reads “Setup session {SessionId} started from {SourceAddress} until {ExpiresAt}”, where each word in braces is a field of the record.

## 2011 admin.setup.test

The security event 2011, `admin.setup.test`, has the level Warning. A setup test sign-in finished: `Result` `passed` or `failed` with the step that failed, the tested person's subject. Callbacks of an unknown test are sampled like 2009, `Count` the number since the last event (1 otherwise). Its log line reads “Setup test sign-in {Result} ({Reason}) for {Subject} as gateway admin {GatewayAdmin}; setup session {SessionId} from {SourceAddress}, x{Count}”, where each word in braces is a field of the record.

## 2012 admin.setup.completed

The security event 2012, `admin.setup.completed`, has the level Warning. Setup completed: the values the tested person signed in with are saved and setup is closed. Its log line reads “Setup completed by {Actor} in setup session {SessionId} from {SourceAddress}”, where each word in braces is a field of the record.

## 3001 data.read

The security event 3001, `data.read`, has the level Information. Its log line reads “Data API client {Client} read {Path}: status {Status}, next cursor {Cursor}”, where each word in braces is a field of the record.

## 3002 data.auth.failed

The security event 3002, `data.auth.failed`, has the level Warning. Its log line reads “Data API key refused: {Reason} (key {KeyId} {KeyPrefix})”, where each word in braces is a field of the record.
