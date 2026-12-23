# CLAUDE.md — UDP_Relay

Project context for Claude Code sessions in this repository. Read this before making changes.

## What this is

A bidirectional UDP relay. It listens for UDP broadcast/unicast packets on a local network, forwards them to a remote endpoint, and relays the remote endpoint's replies back — so request/response UDP protocols keep working across network boundaries (routers, VPNs, cloud). Primary use case: sensors/alarms/IoT/legacy gear that only speak LAN-local UDP, with the consuming application on a different network.

Public, marketing-facing project — it is the company's most-visited GitHub page (used to promote **Allegro IT**, https://allegroit.dk/). Keep the README polished and accurate; it doubles as a credibility surface. Company contact in any user-facing copy is `kontakt@allegroit.dk` (never the owner-login `jack@` address).

Repo: https://github.com/jackwjensen/UDP_Relay · License: MIT © 2023 Jack W. Jensen.

## Architecture

```
UDP_Relay_Core (netstandard2.0)  ← the engine; no host-specific or Windows-only APIs
   ├── UDP_Relay.cs        relay engine: StartRelaying / StopRelaying / Send / Receive (IDisposable)
   ├── XML_Wrapper.cs      thin XmlDocument wrapper; XPath get/set, typed helpers (int, IPAddress, IPEndPoint)
   ├── Logger.cs           static fan-out logger (Console + any registered ILogger)
   └── WithCancellation.cs Task<T>.WithCancellation(token) — adds cancellation to UdpClient.ReceiveAsync()

Hosts (consume Core):
   ├── UDP_Relay_Console (net10.0;net11.0)               cross-platform console host (multi-targeted)
   └── UDP_Relay_Service (net10.0 Worker Service)        Windows Service host (RelayWorker; Event Log + sc-based install .bat scripts)

Test harnesses (manual end-to-end, run by hand):
   ├── TestSender   (net10.0;net11.0)  simulates a broadcasting device; sends 100 packets, prints replies
   └── TestReceiver (net10.0;net11.0)  simulates the remote server; echoes whatever it receives

Automated tests:
   └── UDP_Relay_Core.Tests (net10.0;net11.0)  xUnit v3 suite for Core (XML_Wrapper, WithCancellation, loopback relay round-trip)
```

**Dependency direction:** hosts and harnesses → `UDP_Relay_Core`. Core depends on nothing host-specific. **Keep Core framework-agnostic** — it targets `netstandard2.0` so it stays consumable from any modern .NET host and (as a published NuGet package) from .NET Framework too. Don't add modern-only (net10/11) or Windows-only APIs to it.

### The relay model (important)

A relay is built from one-way forwarding tasks: `StartRelaying(localEndPoint, relayEndPoint)` spins up a task that listens on `localEndPoint` and forwards each datagram to `relayEndPoint`. The hosts call it **twice** to get bidirectional flow:

```
StartRelaying(ListeningClient, SendingServer);  // device → remote server
StartRelaying(ListeningServer, SendingClient);  // server reply → device
```

Default port layout (device side ↔ relay ↔ server side):
`device → :55530 (ListeningClient) → relay → server :55550 (SendingServer)`, then
`server → :55540 (ListeningServer) → relay → device :55520 (SendingClient)`.

## Configuration

Per-app XML files (`Settings_*.xml`) next to each executable, loaded via `XML_Wrapper` using XPath. They are marked `CopyToOutputDirectory` in the csproj — **if you add a setting, update the XML in the project root, not just the bin copy.** IPs/ports change without recompiling. `IP = 0.0.0.0` means listen on all interfaces; the sample send IP `192.168.1.255` is a subnet broadcast (set to the server's routable IP for real cross-network use). `TimeOut` is a socket timeout in ms (`0` = block forever) used only by the test harnesses; the relay hosts ignore it. Both relay hosts read their settings through `RelaySettings.Load(path, rootElement)` in Core (one loader, not two copies), which also reads the optional `AllowedClientSources` / `AllowedServerSources` allow-lists (IPs or CIDR ranges → `RelayOptions.AllowedSources`, parsed by `IPAddressRange`; empty = any sender plus a startup warning in `RelaySettings.Warnings`). `UDP_Relay.StartRelaying(local, relay, RelayOptions)` drops datagrams from senders outside the list, and every `StartRelaying` call runs `RelayLoopGuard` across all routes and throws `InvalidOperationException` if a destination would feed one of the relay's own listeners (loopback, a local address on a wildcard listener, or a broadcast onto a listening port). The two-argument `StartRelaying` overload keeps the old accept-any behaviour for NuGet callers.

## Build / run / test

Every project is SDK-style and uses the `dotnet` CLI — `dotnet build UDP_Relay.sln` builds them all. The console, harnesses and test project **multi-target `net10.0;net11.0`** (building needs the .NET 11 SDK), so `dotnet run` needs `-f` to pick a runtime (the Service is single-target `net10.0`):

```bash
dotnet build UDP_Relay.sln -c Release
dotnet run  --project UDP_Relay_Console -f net10.0
dotnet run  --project TestReceiver -f net10.0     # start first
dotnet run  --project TestSender   -f net10.0     # then this; watch the echoes
dotnet run  --project UDP_Relay_Service           # runs the service as a console (Ctrl+C to stop)
dotnet test --project UDP_Relay_Core.Tests/UDP_Relay_Core.Tests.csproj   # runs on both TFMs
```

The **Windows Service** is a standard **.NET 10 Worker Service** (`Microsoft.Extensions.Hosting` + `AddWindowsService`, with `RelayWorker : BackgroundService`); it builds with `dotnet` like everything else and runs as a plain console for testing. Service lifecycle (run elevated, from the published/output folder): `ServiceInstall.bat` (`sc create` with a quoted `binPath` and the virtual account `NT SERVICE\UDP_Relay_Service` — never LocalSystem; it also sets `sc failure` restart actions, grants that account Modify on `Logs\` only, and registers the Event Log source, which the virtual account cannot create itself) → `ServiceStart.bat` → `ServiceStop.bat` → `ServiceUninstall.bat` (`sc delete`).

Automated tests live in `UDP_Relay_Core.Tests` (`xunit.v3`, so the test project is an `Exe`; run with `dotnet test`, which `global.json` switches to Microsoft.Testing.Platform — xunit.v3 fails under the old VSTest mode, and the project path must be given with `--project`); end-to-end checks can also be done by hand via the two harnesses. All workflow actions are pinned to a full commit SHA with the version in a trailing comment (Dependabot is deliberately not used in this repo: NuGet packages and these action pins are bumped by hand with each release); workflows declare least-privilege `permissions:`. CI: `.github/workflows/build.yml` builds the whole solution and runs the tests on `windows-latest` for each push/PR — every project is SDK-style, so plain `dotnet build UDP_Relay.sln` covers all of them. `.github/workflows/codeql.yml` runs CodeQL (C#, buildless `build-mode: none`) on each push/PR to `main` plus a weekly schedule — this exists to satisfy the **`MainBranch` repository ruleset**, which requires CodeQL code-scanning results before a PR can merge. Without that workflow every PR is blocked with "code scanning may not be configured for the target branch"; if you fork/re-home the repo, keep the CodeQL workflow (or drop the ruleset's code-scanning rule) so PRs stay mergeable. The same ruleset also requires 1 approving review, signed commits, linear history, GitHub-native code-quality checks and a Copilot review.

`UDP_Relay_Core` carries NuGet package metadata (id `UDP_Relay_Core`) and packs with `dotnet pack` — the package bundles the repo README and a symbol package. `.github/workflows/release.yml` (on a `v*` tag, or manual dispatch) validates the version (a manual run must come from `main`, and the input reaches the script only via an env var — never `${{ }}` interpolation, which would allow shell injection), builds and runs the tests, then publishes self-contained Console binaries (win-x64/linux-x64) + the Service zip as GitHub Release assets and pushes the NuGet package via **Trusted Publishing** — the `NuGet/login` action exchanges the GitHub OIDC token (`id-token: write`) for a short-lived key, so there's no stored API key. This needs a Trusted Publishing policy on nuget.org (owner `JackWJensen`, repo `UDP_Relay`, workflow `release.yml`, no environment). Published as of `v1.0.2` (Jul 2026): `UDP_Relay_Core` is live on nuget.org and the Releases page carries the self-contained Console (win-x64/linux-x64) + Service (win-x64) zips. Cutting a new `v*` tag publishes the next version. `v1.1.0` (23 Dec 2026) is the security-hardening release (sender allow-lists, loop guard, no payload logging, fault watchdog, virtual-account install), and the first with .NET 10/11 targets. The workflow takes the version from the tag, so keep `<Version>` in `UDP_Relay_Core.csproj` in step with it. Cutting a release is Jack's call.

## Logging

`UDP_Relay_Core.Logger` is a static class: every `Log*` call fans out to each `ILogger` registered with `Logger.AddLogger(...)`, and also mirrors to `Console` when `Logger.WriteToConsole` is true (the console host and test harnesses set it; the Service leaves it off). Hosts wire up sinks at startup via `Microsoft.Extensions.Logging` (Debug everywhere; rolling `.log` files in a `Logs/` subfolder via `NetEscapades.Extensions.Logging.RollingFile` (configured with `options.Extension = "log"`); Windows Event Log in the Service). Use message templates and the existing `Log` / `LogDebug` / `LogTrace` / `Log(ex)` overloads.

## Conventions & gotchas

- **Naming:** types and projects use underscores (`UDP_Relay`, `XML_Wrapper`, `UDP_Relay_Core`). This is non-idiomatic C# but it is the established style here — **match it; don't rename to PascalCase.** Private fields are `_camelCase`.
- **Nullable:** enabled repo-wide for every project via `Directory.Build.props` (Core, Console, harnesses, tests, Service). Don't introduce new nullable warnings.
- **Async:** methods that await carry the `Async` suffix (`RelayAsync`). `WithCancellation` is an extension method (suffix not expected).
- **Target frameworks are mixed on purpose** (Core `netstandard2.0`; Console/harnesses/tests multi-target `net10.0;net11.0`; Service `net10.0`). .NET 10 is the primary LTS target and what the release binaries are built on; 11 is the current non-LTS release. `Microsoft.Extensions.*` stays on the 10.x LTS line, which also serves .NET 11, so the NuGet package does not push its consumers onto 11. The multi-target list lives once in `Directory.Build.props` as `$(UdpRelayAppTargetFrameworks)`; the four multi-targeted projects reference it, so change it in one place. `Directory.Build.props` also holds shared assembly/package metadata (Company = Allegro IT, repo URL, etc.) plus shared `LangVersion`/`Nullable`, and is imported by every project.
- **`Logger` console output is opt-in.** `Logger.WriteToConsole` defaults to false so Core stays quiet when embedded as a library; the console host and test harnesses set it `true`. Registered `ILogger`s always receive output regardless.
- **The relay tolerates destination-unreachable resets — keep it that way.** `RelayAsync` catches `SocketError.ConnectionReset` (Windows `WSAECONNRESET`) / `ConnectionRefused` (Linux) and keeps relaying. Without it, a momentarily-down endpoint permanently kills that relay direction until the process restarts (regression-tested by `Relay_survives_send_to_unreachable_destination` in `UDP_Relay_Core.Tests`). The tolerated set (`IsDestinationUnreachable`) also covers `NetworkReset` (Windows WSAENETRESET 10052 from an ICMP "TTL expired", which a remote party can provoke) and host/network unreachable. Any other error ends the direction and raises `UDP_Relay.RelayFaulted`; the Service handles it with `Environment.Exit(1)` so the SCM recovery actions restart it.
- **Don't pass the cancellation token to `Task.Run` in `StartRelaying`.** `RelayAsync` handles cancellation itself; a token on `Task.Run` lets a `StopRelaying` that cancels before the task is scheduled leave it Canceled without running, and `StopRelaying`'s `Wait()` then throws (regression-tested by `StopRelaying_right_after_StartRelaying_does_not_throw`; it failed CI on PR #23).
- **Never log payload contents by default.** `RelayAsync` logs length, sender and route at Debug; contents only when `RelayOptions.LogPayloads` (setting `LogPayloads`) is on, at Trace, through `EscapePayload` (printable ASCII kept, everything else as `\xNN`, so CR/LF cannot forge log lines).

## Working agreements

- Follow the global commit/documentation rules in the user's `~/.claude/CLAUDE.md`: never commit/push without an explicit instruction (each is a separate gate), and update docs (this file + `README.md`) in the **same** commit as the code they describe.
- Prefer the correct fix over the quick one; keep Core dependency-light and host-agnostic.
