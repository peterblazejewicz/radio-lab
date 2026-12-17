# Specification Quality Checklist: M2 Japanese pairs

**Purpose**: Validate specification completeness and quality before proceeding to planning
**Created**: 2026-12-17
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

- Items marked incomplete require spec updates before `/speckit-clarify` or `/speckit-plan`
- No marker remains. Decided 2026-12-17: FR-009 (seeded mix of the least-aired pairs, shortest
  Japanese first on air), FR-022 (the M2 build reads an M1 `RunningOrder`), FR-003 (full fetch
  etiquette for the clip download), FR-018 (no news and pairs ready: the programme airs; reason
  `content_omitted` replaces `news_omitted`), SC-004 and SC-013 (explicit case lists with totals).
- Implementation details, judged as for M1: the named technologies (`StatefulExecutor<Slots>`,
  `RunningOrderExecutor`, `SegmentResult`, `speak`, `pw-play`, FFmpeg, EBU R128, the record
  names and as-run reasons) are decided constraints of lab-radio, cited by section, and M2's
  subject is a MAF concept (workflow state). The same reason covers "written for non-technical
  stakeholders" and the technology-agnostic success criteria: the criteria count outcomes
  (pairs played, requests spaced, records written), not code structure. Design choices (project
  layout, the pool file format, the tie-order function, numbers for budgets, pause, gain, floor
  and tolerance) are left to the plan.
- Each FR maps to a scenario or a counted case: FR-001 to FR-007 to US2 and SC-010, SC-011,
  SC-012, SC-015; FR-008 to SC-007; FR-009 to FR-011 and FR-021 to US3, SC-004, SC-005; FR-012
  to SC-012; FR-013, FR-014 and FR-018 to US4 and SC-008; FR-015, FR-019 and FR-020 to SC-009;
  FR-016 and FR-017 to US1 and SC-006; FR-022 to US1 scenario 5 and SC-013 case 9; FR-023 to
  FR-025 to SC-013; FR-026 to SC-014. FR-003 maps to US2 scenarios 2, 3 and 4 and the 27 cases
  of SC-010; FR-009 to FR-011 to the 15 cases of SC-004; FR-018 to US4 scenarios 4 and 5 and
  cases 7 to 9 of SC-008.
- Validation: 2 passes. Pass 1 found FR-004 (loudness floor), FR-005 (clip name), FR-007 (copy
  step) and FR-025 (telemetry) without a counted case, and the short-clip measurement as an
  unmarked runtime fact; all fixed in pass 2.
