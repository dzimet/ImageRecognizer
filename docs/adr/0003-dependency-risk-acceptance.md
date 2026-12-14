# ADR-0003: Dependency risk acceptance (ImageSharp advisories)

Date: 2026-12-13
Status: Accepted (re-check quarterly)

## Context

`SixLabors.ImageSharp` is pinned at **3.1.12** — the last version under the
Apache-2.0 license. `dotnet restore` reports six open advisories against it
(NU1902/NU1903 build warnings):

- GHSA-gwg2-r3hj-4w44 (moderate)
- GHSA-wmxv-xphr-5c9g (moderate)
- GHSA-j3p4-wp97-rph4 (high)
- GHSA-j9gm-c75j-xc9q (high)
- GHSA-jjfr-hcj7-qf5w (high)
- GHSA-v76p-62qx-wwq2 (high)

All known fixed versions are ImageSharp **4.x**, which is commercial-license
required at build time (see ADR-0002 spike notes). Remaining alternatives are
a decoder swap (Skia/native interop) — a real but out-of-scope migration —
or accepting the advisories.

## Decision

**Accept the risk, pinned, with an explicit threat model:**

1. **Desktop-only, local-trusted-files tool.** The decode path processes
   photos in libraries the user owns and chose to analyze — not
   attacker-supplied uploads, no network-facing decode surface. The
   advisories' primary threat class (hostile image as remote attack vector)
   does not apply to the core loop.
2. **Known semi-trusted paths are in-scope and still accepted:** dataset
   fetch tooling (maintained outside this repo, in the separate `refphoto-fetch`
   companion) decodes third-party reference-photograph JPEGs locally. Blast
   radius on successful exploit = same user privileges those tools already
   have; they are dev-machine utilities, never shipped.
3. **No server/web exposure is implied by future features without revisiting
   this ADR.** If any surface ever decodes untrusted uploads (share/export
   review, web UI, remote ingest), this acceptance is void — fix by licensing
   4.x or the decoder migration, before that feature ships.
4. **Warnings stay visible** (no `NoWarn` suppression): restore prints them
   every build; the quarterly re-check below is the human tripwire.

## Consequences / audit expectations

- **Quarterly re-check** (first: 2027-03): re-run `dotnet restore` and diff
  the NU190x list; check whether ImageSharp's licensing or a free HEIF-capable
  fork changed; confirm no new high-severity advisory affects a *decode*
  path we actually use (several advisories touch codepaths like SVG/2D
  drawing we never invoke).
- Any change in the threat model (point 3) or an exploit affecting our exact
  decode usage flips this ADR to "Superseded" and makes the paid license or
  Skia migration a P1 before shipping the offending surface.
- Other pinned dependencies (`Microsoft.ML.OnnxRuntime` 1.27.0,
  `Microsoft.Data.Sqlite` 11.0.1, .NET 10) are first-party-Microsoft,
  currently advisory-clean at restore time, and move with normal `dotnet`
  updates — no separate acceptance needed while the list stays empty.
