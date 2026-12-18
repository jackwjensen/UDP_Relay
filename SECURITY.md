# Security Policy

## Supported versions

UDP Relay is maintained on the `main` branch; fixes are applied there and flow into
the next tagged release. Please test against the latest `main` before reporting.

## Reporting a vulnerability

**Please do not open a public GitHub issue for security vulnerabilities.**

Instead, report them privately to **[kontakt@allegroit.dk](mailto:kontakt@allegroit.dk)**
(or use GitHub's [private vulnerability reporting](https://docs.github.com/en/code-security/security-advisories/guidance-on-reporting-and-writing-information-about-vulnerabilities/privately-reporting-a-security-vulnerability)
on this repository).

Please include:

- A description of the issue and its impact.
- Steps to reproduce (or a proof of concept).
- The affected host (Console or Windows Service) and OS / .NET version.

We aim to acknowledge reports within a few business days and will keep you updated
as we work on a fix. Thank you for helping keep the project and its users safe.

## Scope notes

UDP Relay forwards UDP datagrams between endpoints you configure. Destinations are fixed in
the settings file; nothing on the network can change them, and each datagram is forwarded
once (no amplification). Who may *send* to the relay is up to you:

- **Set the allow-lists.** `AllowedServerSources` (and `AllowedClientSources`) in the
  `Settings_*.xml` restrict each listener to the addresses or CIDR ranges you list; other
  senders' datagrams are dropped. Left empty, a listener accepts anyone and the relay logs a
  warning at startup. Set `AllowedServerSources` whenever the server-side port is reachable
  from another network — otherwise anyone who can reach it can send packets onto your device LAN.
- **Keep a firewall in front.** UDP source addresses can be spoofed, so the allow-lists narrow
  who can use the relay but do not replace a firewall. Bind listeners to specific interfaces
  (a specific address instead of `0.0.0.0`) where you can.
- **Keep the install folder admin-only.** Whoever can edit the settings file decides where
  traffic goes. `ServiceInstall.bat` runs the service as the low-privilege virtual account
  `NT SERVICE\UDP_Relay_Service` and warns when the folder is not under Program Files.
- **Payloads are not logged** unless you turn on `LogPayloads` for troubleshooting.

---

Maintained by [Allegro IT ApS](https://allegroit.dk/).
