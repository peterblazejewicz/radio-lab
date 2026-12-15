# Specification Quality Checklist: M1 first bulletin

**Purpose**: Validate specification completeness and quality before proceeding to planning
**Created**: 2026-12-14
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

- Named technologies (`Workflow`, `ChatClientAgent`, `pw-play`, `TimeProvider`, the record
  names) are decided constraints of lab-radio, cited by section, and M1's subject is a MAF
  workflow. Design choices (projects, file layout, numbers for budgets and timeouts) are left to
  the plan.
- The Overview section is added to the template at the request of the feature description; the
  template's sections keep their order.
- FR-037 (the `programme_id` of an on-demand preparation run): decided 2026-12-14, recorded in
  the spec's Clarifications section.
- The 6 items of the specify fact-check were decided 2026-12-15 (spec Clarifications, lab-radio
  2.9.6). "All functional requirements have clear acceptance criteria" now rests on SC-015 to
  SC-018, which give the FRs without a scenario their own counted cases.
- Clarify 2026-12-15 (coherence review): 5 questions decided (development run, as-run records
  when part aired, whole units, `gap_after`, replay mode and key). Plain fixes from the review:
  closed skip-reason list and typed outcome (FR-048), air-start readiness and file per
  `programme_id` (FR-028), `programme_id` from `start_at` (FR-034), `preparation_failed`
  (FR-035), `item_id` canonical link (FR-001), gate details (FR-015), shutdown, start-up fetch and
  speech readiness (FR-045 to FR-047), and counted cases for them (SC-003, SC-006, SC-010,
  SC-018, SC-019). After the clarify fact-check: a bare "first" counts as 1 (FR-015), and the
  sign-off never airs after the ident alone (FR-029, lab-radio §5.4); both decided 2026-12-15.
