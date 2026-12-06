# Security Policy

## Supported versions

| Version | Target framework | Security fixes |
|---|---|---|
| 11.x | `net11.0` | Yes |
| 10.x and earlier | `net10.0` / older | No: upgrade to 11.x |

Only the latest 11.x release receives fixes, for every package in the family (`FS.AspNetCore.ResponseWrapper` and its
add-on packages). Runtime and framework vulnerabilities are fixed by updating .NET itself.

## Reporting a vulnerability

**Please do not open a public issue, discussion or pull request for a security problem.**

Report it privately through GitHub:
[Security > Report a vulnerability](https://github.com/furkansarikaya/FS.AspNetCore.ResponseWrapper/security/advisories/new).

Include what you can of:

- the affected package and version, and the .NET version,
- a description of the issue and its impact,
- steps or a minimal project that reproduces it,
- a suggested fix, if you have one.

## What to expect

- An acknowledgement within **5 working days**.
- An assessment (accepted / not a vulnerability / needs more information) within **14 days**.
- For accepted reports: a fix in a patch release, a GitHub security advisory, and credit in the advisory unless you
  prefer to stay anonymous.

Please give us a reasonable time to release a fix before disclosing the issue publicly.

## Scope

In scope: the NuGet packages built from this repository and the code in it. Examples: a response that leaks request
data the metadata options keep off by default (client IP, user agent, user name, echoed headers), exception details
exposed to clients, or log or header injection through values the wrapper echoes.

Out of scope: vulnerabilities in your own controllers, endpoints or configuration, in .NET itself, or in third-party
packages your application uses alongside this library (exporters, cache providers, OpenAPI UIs). Report those to their
maintainers.
