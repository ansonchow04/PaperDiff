# Security Policy

## Supported versions

| Version | Supported |
|---|---|
| 0.1.x | Yes (MVP) |
| Older / unreleased builds | No |

PaperDiff is a local-only desktop application. It does not contain network clients, telemetry,
automatic updates, accounts, or a background service. It opens DOCX files read-only and writes only
to paths the user explicitly selects (plus a local crash log).

## Reporting a vulnerability

Please report security issues **privately** through GitHub's **Security → Advisories → Report a
vulnerability** flow for this repository. Do not open a public issue containing an exploit, a
sensitive document, or personal data.

Include, where possible:

- PaperDiff version and build artifact (portable exe / source commit).
- Windows version.
- A minimal, sanitized reproduction file or the steps to produce one.
- The security impact and any crash log from `%LocalAppData%\PaperDiff\crash.log`.

Please do not attach real unpublished papers. A minimal synthetic `.docx` is much more useful.

## Scope

In scope:

- Crashes or memory exhaustion caused by malformed/crafted DOCX ZIP/OOXML input.
- Path traversal or unintended file writes triggered by document content.
- Creation of Track Changes output that silently corrupts source documents.
- Unexpected network activity, telemetry, or persistence.
- Code execution / command injection through document fields or filenames.

Out of scope / known limitations:

- Visual differences in Word rendering, fonts, layout, charts, OMML rendering.
- Header/footer/comment coverage limitations and other items documented in
  [README.md](README.md) and [docs/TESTING.md](docs/TESTING.md).
- Missing code signing / SmartScreen reputation warnings.
- Denial of service from extremely large but valid documents (still welcome as a bug report).

## Disclosure and response

This is a small, best-effort open-source project. We will acknowledge a private report as soon as
practical, investigate, and coordinate a fix and disclosure timeline with the reporter. No response
SLA is promised. Please allow time for a fix before public disclosure.
