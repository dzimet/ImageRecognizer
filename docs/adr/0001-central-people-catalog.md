# ADR-0001: Central people catalog, album-local vectors

Date: 2026-12 — Status: **accepted** (P1-5 decision)

## Context

People/identity data today lives per album in `<album>/faces.db`
(`SqliteFaceRepository`: detected faces, enrolled person templates, match state).
The unit of trust — where a person label is authoritative — has never been decided.
Phase 3 (cross-album identities: "label once, everywhere") forces the question,
and the hackathon review recommended deciding before corpora and labels grow.

Options considered:

1. **Album-local `faces.db` stays the unit of trust** (status quo). Cross-album
   identity becomes an export/merge ritual: labels for the same person must be
   re-confirmed per album; nothing about "mom" survives leaving one folder.
2. **Central catalog holds everything** (vectors too): one giant DB joined by
   path. Breaks the album-as-directory model — albums stop being copyable,
   deletable, USB-driveable units; a lost catalog corrupts every album's state.
3. **Central catalog for identity, album-local for pixels' derivatives**
   (review recommendation): the catalog owns `people` (canonical person ids,
   display names, aliases, portraits-of-record: enrolled embedding + source
   album + face id). Albums keep detections and per-photo match state locally,
   joined to the catalog through the canonical photo key
   (`PhotoKeys.Normalize`, made universal in P1-6).

## Decision

Adopt **option 3**. The central catalog is small, text-and-vector, and the only
place person labels are written. It is:

- **Authoritative for identity**: `people(id, name, aliases)`, plus each person's
  template embeddings *with provenance* (album + face ref) — not raw per-album
  detections.
- **Replaceable-ish**: losing it loses label convenience, not photo analysis;
  every album still self-contains its faces + embeddings and can re-match against
  a restored catalog.
- **The sync surface** for Phase 3: catalog = the unit of trust and, later, the
  unit of (manual, file-based) sync between machines.

Practical constraints for the implementation story:

- Join key is the canonical absolute path (P1-6). That is also the known weak
  point — moving/renaming albums breaks joins; mitigations (sidecar identity
  markers, fuzzy re-paths) are deferred to the P1-5 implementation story.
- Location (default): a per-user app-directory SQLite DB (e.g.
  `~/.local/share/photoanalyzer/people.db`); an album opt-out for fully-local use.
- `label`/`enroll` verbs gain `--people-db <path>`; default stays
  album-local **until the catalog lands** (no behavior change from this ADR
  alone).

## Consequences

- Cross-album identity becomes a read of one catalog, not an N-album merge.
- The review's "shared-people-DB" question gets an answer: yes, for identity;
  no, for vectors-of-photo-state — those stay album-local on purpose.
- One implementation story follows (catalog schema, verb rewiring, migration
  from the first album's people out of their `faces.db`).
- Album portability (copy/move) remains intact; only label convenience depends
  on the catalog.
