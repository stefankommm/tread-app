# Security policy

## Supported versions

Only the latest release gets security fixes.

## Reporting a vulnerability

Please do not open a public issue for a security problem. Report it privately through GitHub: open the repository's
**Security** tab and choose **Report a vulnerability**. I aim to reply within a week.

## Scope

- **The local server.** The app serves its page and API on 127.0.0.1 only, and answers the API only to requests that carry
  the access token (new at every start). One route needs none: `GET /api/v1/today`, today's totals, which any program on the
  Mac can read.
- **Receiving steps from the network** is off until you switch it on. It then listens on port 5742 on every interface, over
  plain HTTP, and accepts only step data, and a Tread Bridge's connection, with its own token. Use it on a network you trust.
- **Drivers** in the drivers folder are programs: they run as you, with Tread's Bluetooth permission. That a driver you
  installed can do such things is not a vulnerability; that something else can put one there would be.
- **Your data** is in `~/Library/Application Support/Tread`, not encrypted, readable by your user account.

Releases are signed ad hoc and not notarised by Apple. To avoid trusting a downloaded build,
[build it from source](docs/development.md).
