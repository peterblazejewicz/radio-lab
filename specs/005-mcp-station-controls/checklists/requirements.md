# Specification Quality Checklist: M4 MCP and station controls

**Purpose**: Validate specification completeness and quality before proceeding to planning
**Created**: 2026-12-22
**Feature**: [spec.md](../spec.md)

## Content Quality

- [x] No implementation details (languages, frameworks, APIs)
- [x] Focused on user value and business needs
- [x] Written for non-technical stakeholders
- [x] All mandatory sections completed

## Requirement Completeness

- [x] No [NEEDS CLARIFICATION] markers remain
- [x] Requirements are testable and unambiguous
- [x] Success criteria are measurable
- [x] Success criteria are technology-agnostic (no implementation details)
- [x] All acceptance scenarios are defined
- [x] Edge cases are identified
- [x] Scope is clearly bounded
- [x] Dependencies and assumptions identified

## Feature Readiness

- [x] All functional requirements have clear acceptance criteria
- [x] User scenarios cover primary flows
- [x] Feature meets measurable outcomes defined in Success Criteria
- [x] No implementation details leak into specification

## Notes

- Items marked incomplete require spec updates before `/speckit-clarify` or `/speckit-plan`.
- Project convention (M1–M3 specifications): the MAF concept of the milestone (MCP server tools
  on the director host, `ModelContextProtocol.AspNetCore` as lab-radio §7.1 pins it) and the
  contract terms that lab-radio §3.5 fixes ("LAN trust rule", "LAN page sign-in": bearer token,
  constant-time check, HttpOnly and SameSite=Strict cookie without `Secure`, same-origin `<audio>`,
  a strict Content Security Policy, exit 78 from the M0 configuration contract) stay in the
  specification, with the record names of lab-radio §5.4. No other implementation detail (package
  APIs, file layout, code structure) is named. On that basis the two "no implementation details"
  items pass.
- The carried refactors (FR-028) name components (fetch-etiquette registry, etiquette sender,
  number-words table) because a behaviour-preserving refactor has no other subject; SC-011 checks
  them by the unchanged test expectations.
- The two mute markers are resolved (Clarifications, session 2026-12-22): FR-011 mute ends with
  its programme or at `unmute`; FR-014 mute is kept in the state root across a restart. SC-003
  cases 12 and 13 follow them.
- The four design questions carried from M3 are in Assumptions, as the M3 behaviour kept until
  `/speckit-clarify` decides; they are not markers.
- Iteration 1 (2026-12-22): a programme-level `muted` record limited to a programme in which mute
  kept every entry from starting (M1 FR-032); the bind address treated as optional at start-up
  (SC-010 recounted); the skipped state shown also when a running order was written (FR-023,
  SC-008); counted cases added for the playout states, the mute state, logging, loopback binding
  and mute leaving the page unchanged (SC-003, SC-004, SC-005, SC-010).
- Iteration 2 (2026-12-22): the contingency cut lists every requirement and case it removes; all
  items except the marker item pass.
- Iteration 3 (2026-12-22): the two markers replaced by the decided answers; all items pass.
- Fact-check (2026-12-22): the bearer-header assumption for MCP clients names the check that
  verifies it (SC-001); three conflicts and one scope question are open for a decision.
- Iteration 4 (2026-12-22, after the fact-check): four decisions applied (Clarifications): mute with no programme in preparation or on air does nothing; an unparsable mute file counts as mute off; mute writes per-entry `muted` records only; `status` reports the writer's model server. SC-003 is 15 cases, SC-005 is 24 cases; all items pass.
- Iteration 5 (2026-12-23, after the plan): decisions applied (Clarifications 2026-12-23): the
  ident is not re-aired after a mute; segment results come from a segment summary file (FR-030);
  `muted` takes precedence over the M1 late-start reasons while mute is on (FR-012). SC-003 has
  16 cases, SC-005 27, SC-007 13. All items still pass.
- Iteration 6 (2026-12-23): everyday mute replaces the cut-and-skip model (Clarifications
  2026-12-23, FR-010 to FR-014, FR-031, SC-001); SC-003 has 22 cases. All items still pass.
- Iteration 7 (2026-12-23): `unmute` removes the mute file and retries a failed removal (FR-014);
  SC-003 has 23 cases.
- Iteration 8 (2026-12-23): mute is a speaker-output control (lab-radio 2.9.17), replacing the
  timeline model; SC-003 has 26 cases and SC-005 26. All items still pass.
- Iteration 9 (2026-12-23): the phase of an unheld running order with unrecorded entries is
  waiting to air (FR-005, R8). All items still pass.
- Iteration 10 (2026-12-23): the sign-in limit groups IPv6 addresses by their /64 prefix
  (FR-019). All items still pass.
- Iteration 11 (2026-12-23): only failed sign-in attempts count toward the limit (FR-019). All
  items still pass.
- Iteration 12 (2026-12-23): mute leaves the as-run log alone (FR-012, FR-031, SC-003). All items
  still pass.
