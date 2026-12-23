---

description: "Task list template for feature implementation"
---

# Tasks: [FEATURE NAME]

**Input**: Design documents from `/specs/[###-feature-name]/`

**Prerequisites**: plan.md (required), spec.md (required for user stories), research.md, data-model.md, contracts/

**Tests**: Tests are MANDATORY (constitution, test-first). Every user story has test tasks for its contracts, gates and failure paths; they are written first and fail before implementation. Test style follows the constitution ("Test style"): `public sealed` classes, `Subject_Condition_Expected` names, and `// Arrange`, `// Act`, `// Assert` comments.

**Organization**: Tasks are grouped by user story to enable independent implementation and testing of each story.

## Format: `[ID] [P?] [Story] Description`

- **[P]**: Can run in parallel (different files, no dependencies)
- **[Story]**: Which user story this task belongs to (e.g., US1, US2, US3)
- Include exact file paths in descriptions

## Path Conventions

- **Projects**: `src/LabRadio.[Project]/`; tests in `tests/LabRadio.Tests/` (the speech host: `tests/LabRadio.Speech.Host.Tests/`)
- Paths shown below assume single project - adjust based on plan.md structure

<!--
  ============================================================================
  IMPORTANT: The tasks below are SAMPLE TASKS for illustration purposes only.

  The /speckit-tasks command MUST replace these with actual tasks based on:
  - User stories from spec.md (with their priorities P1, P2, P3...)
  - Feature requirements from plan.md
  - Entities from data-model.md
  - Endpoints from contracts/

  Tasks MUST be organized by user story so each story can be:
  - Implemented independently
  - Tested independently
  - Delivered as an MVP increment

  DO NOT keep these sample tasks in the generated tasks.md file.
  ============================================================================
-->

## Phase 1: Setup (Shared Infrastructure)

**Purpose**: Project initialization and basic structure

- [ ] T001 Create project structure per implementation plan
- [ ] T002 Initialize [language] project with [framework] dependencies
- [ ] T003 [P] Configure linting and formatting tools

---

## Phase 2: Foundational (Blocking Prerequisites)

**Purpose**: Core infrastructure that MUST be complete before ANY user story can be implemented

**⚠️ CRITICAL**: No user story work can begin until this phase is complete

Examples of foundational tasks (adjust based on your project):

- [ ] T004 Setup database schema and migrations framework
- [ ] T005 [P] Implement authentication/authorization framework
- [ ] T006 [P] Setup API routing and middleware structure
- [ ] T007 Create base models/entities that all stories depend on
- [ ] T008 Configure error handling and logging infrastructure
- [ ] T009 Setup environment configuration management
- [ ] TXXX Delivery gate of Setup and Foundational: `scripts/verify.sh` passes (Release build with the format verify and 0 warnings, `dotnet test`, `reuse lint`; AGENTS.md A.4, A.7)
- [ ] TXXX Review gate of Setup and Foundational: the `phase-reviewer` agent reviews the Setup and Foundational diff once, against its tasks, the spec and contract sections they cite and the constitution; each finding is fixed, recorded as a task, or rejected with a one-line reason in the implement report; then the delivery gate runs again (constitution "Review gate for a phase")
- [ ] TXXX Commit of Setup and Foundational: `THIRD-PARTY-NOTICES.md` is complete (AGENTS.md L.7); stage by explicit path (`git status --short` shows nothing unexpected); message by AGENTS.md 8.7; the hook `.githooks/pre-commit` runs; never push (constitution "Delivery cadence", AGENTS.md A.1, rule 8)

**Checkpoint**: Foundation ready - user story implementation can now begin in parallel

---

## Phase 3: User Story 1 - [Title] (Priority: P1) 🎯 MVP

**Goal**: [Brief description of what this story delivers]

**Independent Test**: [How to verify this story works on its own]

### Tests for User Story 1 (MANDATORY - write first) ⚠️

> **NOTE: Write these tests FIRST, ensure they FAIL before implementation**

- [ ] T010 [P] [US1] Contract test for [endpoint] in tests/LabRadio.Tests/[Area]/[Type]ContractTests.cs
- [ ] T011 [P] [US1] Integration test for [user journey] in tests/LabRadio.Tests/[Area]/[Type]IntegrationTests.cs

### Implementation for User Story 1

- [ ] T012 [P] [US1] Create [Entity1] model in src/LabRadio.[Project]/[Area]/[Entity1].cs
- [ ] T013 [P] [US1] Create [Entity2] model in src/LabRadio.[Project]/[Area]/[Entity2].cs
- [ ] T014 [US1] Implement [Service] in src/LabRadio.[Project]/[Area]/[Service].cs (depends on T012, T013)
- [ ] T015 [US1] Implement [endpoint/feature] in src/LabRadio.[Project]/[Area]/[Type].cs
- [ ] T016 [US1] Add validation and error handling
- [ ] T017 [US1] Add logging for user story 1 operations
- [ ] TXXX [US1] Delivery gate of User Story 1: `scripts/verify.sh` passes (Release build with the format verify and 0 warnings, `dotnet test`, `reuse lint`; AGENTS.md A.4, A.7)
- [ ] TXXX [US1] Review gate of User Story 1: the `phase-reviewer` agent reviews the User Story 1 diff once, against its tasks, the spec and contract sections they cite and the constitution; each finding is fixed, recorded as a task, or rejected with a one-line reason in the implement report; then the delivery gate runs again (constitution "Review gate for a phase")
- [ ] TXXX [US1] Commit of User Story 1: `THIRD-PARTY-NOTICES.md` is complete (AGENTS.md L.7); stage by explicit path (`git status --short` shows nothing unexpected); message by AGENTS.md 8.7; the hook `.githooks/pre-commit` runs; never push (constitution "Delivery cadence", AGENTS.md A.1, rule 8)

**Checkpoint**: At this point, User Story 1 should be fully functional and testable independently

---

## Phase 4: User Story 2 - [Title] (Priority: P2)

**Goal**: [Brief description of what this story delivers]

**Independent Test**: [How to verify this story works on its own]

### Tests for User Story 2 (MANDATORY - write first) ⚠️

- [ ] T018 [P] [US2] Contract test for [endpoint] in tests/LabRadio.Tests/[Area]/[Type]ContractTests.cs
- [ ] T019 [P] [US2] Integration test for [user journey] in tests/LabRadio.Tests/[Area]/[Type]IntegrationTests.cs

### Implementation for User Story 2

- [ ] T020 [P] [US2] Create [Entity] model in src/LabRadio.[Project]/[Area]/[Entity].cs
- [ ] T021 [US2] Implement [Service] in src/LabRadio.[Project]/[Area]/[Service].cs
- [ ] T022 [US2] Implement [endpoint/feature] in src/LabRadio.[Project]/[Area]/[Type].cs
- [ ] T023 [US2] Integrate with User Story 1 components (if needed)
- [ ] TXXX [US2] Delivery gate of User Story 2: `scripts/verify.sh` passes (Release build with the format verify and 0 warnings, `dotnet test`, `reuse lint`; AGENTS.md A.4, A.7)
- [ ] TXXX [US2] Review gate of User Story 2: the `phase-reviewer` agent reviews the User Story 2 diff once, against its tasks, the spec and contract sections they cite and the constitution; each finding is fixed, recorded as a task, or rejected with a one-line reason in the implement report; then the delivery gate runs again (constitution "Review gate for a phase")
- [ ] TXXX [US2] Commit of User Story 2: `THIRD-PARTY-NOTICES.md` is complete (AGENTS.md L.7); stage by explicit path (`git status --short` shows nothing unexpected); message by AGENTS.md 8.7; the hook `.githooks/pre-commit` runs; never push (constitution "Delivery cadence", AGENTS.md A.1, rule 8)

**Checkpoint**: At this point, User Stories 1 AND 2 should both work independently

---

## Phase 5: User Story 3 - [Title] (Priority: P3)

**Goal**: [Brief description of what this story delivers]

**Independent Test**: [How to verify this story works on its own]

### Tests for User Story 3 (MANDATORY - write first) ⚠️

- [ ] T024 [P] [US3] Contract test for [endpoint] in tests/LabRadio.Tests/[Area]/[Type]ContractTests.cs
- [ ] T025 [P] [US3] Integration test for [user journey] in tests/LabRadio.Tests/[Area]/[Type]IntegrationTests.cs

### Implementation for User Story 3

- [ ] T026 [P] [US3] Create [Entity] model in src/LabRadio.[Project]/[Area]/[Entity].cs
- [ ] T027 [US3] Implement [Service] in src/LabRadio.[Project]/[Area]/[Service].cs
- [ ] T028 [US3] Implement [endpoint/feature] in src/LabRadio.[Project]/[Area]/[Type].cs
- [ ] TXXX [US3] Delivery gate of User Story 3: `scripts/verify.sh` passes (Release build with the format verify and 0 warnings, `dotnet test`, `reuse lint`; AGENTS.md A.4, A.7)
- [ ] TXXX [US3] Review gate of User Story 3: the `phase-reviewer` agent reviews the User Story 3 diff once, against its tasks, the spec and contract sections they cite and the constitution; each finding is fixed, recorded as a task, or rejected with a one-line reason in the implement report; then the delivery gate runs again (constitution "Review gate for a phase")
- [ ] TXXX [US3] Commit of User Story 3: `THIRD-PARTY-NOTICES.md` is complete (AGENTS.md L.7); stage by explicit path (`git status --short` shows nothing unexpected); message by AGENTS.md 8.7; the hook `.githooks/pre-commit` runs; never push (constitution "Delivery cadence", AGENTS.md A.1, rule 8)

**Checkpoint**: All user stories should now be independently functional

---

[Add more user story phases as needed, following the same pattern]

---

## Phase N: Polish & Cross-Cutting Concerns

**Purpose**: Improvements that affect multiple user stories

- [ ] TXXX [P] Documentation updates in docs/
- [ ] TXXX Code cleanup and refactoring
- [ ] TXXX Performance optimization across all stories
- [ ] TXXX [P] Additional unit tests in tests/LabRadio.Tests/
- [ ] TXXX Security hardening
- [ ] TXXX Run quickstart.md validation
- [ ] TXXX Third-party notices list every dependency, asset and content source added (AGENTS.md rule L.7)
- [ ] TXXX Delivery gate of the Polish phase: `scripts/verify.sh` passes (Release build with the format verify and 0 warnings, `dotnet test`, `reuse lint`; AGENTS.md A.4, A.7)
- [ ] TXXX Review gate of the Polish phase: the `phase-reviewer` agent reviews the Polish phase diff once, against its tasks, the spec and contract sections they cite and the constitution; each finding is fixed, recorded as a task, or rejected with a one-line reason in the implement report; then the delivery gate runs again (constitution "Review gate for a phase")
- [ ] TXXX Commit of the Polish phase: `THIRD-PARTY-NOTICES.md` is complete (AGENTS.md L.7); stage by explicit path (`git status --short` shows nothing unexpected); message by AGENTS.md 8.7; the hook `.githooks/pre-commit` runs; never push (constitution "Delivery cadence", AGENTS.md A.1, rule 8)

---

## Dependencies & Execution Order

### Phase Dependencies

- **Setup (Phase 1)**: No dependencies - can start immediately
- **Foundational (Phase 2)**: Depends on Setup completion - BLOCKS all user stories
- **User Stories (Phase 3+)**: All depend on Foundational phase completion
  - User stories can then proceed in parallel (if staffed)
  - Or sequentially in priority order (P1 → P2 → P3)
- **Polish (Final Phase)**: Depends on all desired user stories being complete

### User Story Dependencies

- **User Story 1 (P1)**: Can start after Foundational (Phase 2) - No dependencies on other stories
- **User Story 2 (P2)**: Can start after Foundational (Phase 2) - May integrate with US1 but should be independently testable
- **User Story 3 (P3)**: Can start after Foundational (Phase 2) - May integrate with US1/US2 but should be independently testable

### Within Each User Story

- Tests MUST be written and FAIL before implementation
- Models before services
- Services before endpoints
- Core implementation before integration
- Story complete before moving to next priority

### Parallel Opportunities

- All Setup tasks marked [P] can run in parallel
- All Foundational tasks marked [P] can run in parallel (within Phase 2)
- Once Foundational phase completes, all user stories can start in parallel (if team capacity allows)
- All tests for a user story marked [P] can run in parallel
- Models within a story marked [P] can run in parallel
- Different user stories can be worked on in parallel by different team members

---

## Parallel Example: User Story 1

```bash
# Launch all tests for User Story 1 together:
Task: "Contract test for [endpoint] in tests/LabRadio.Tests/[Area]/[Type]ContractTests.cs"
Task: "Integration test for [user journey] in tests/LabRadio.Tests/[Area]/[Type]IntegrationTests.cs"

# Launch all models for User Story 1 together:
Task: "Create [Entity1] model in src/LabRadio.[Project]/[Area]/[Entity1].cs"
Task: "Create [Entity2] model in src/LabRadio.[Project]/[Area]/[Entity2].cs"
```

---

## Implementation Strategy

### MVP First (User Story 1 Only)

1. Complete Phase 1: Setup
2. Complete Phase 2: Foundational (CRITICAL - blocks all stories)
3. Complete Phase 3: User Story 1
4. **STOP and VALIDATE**: Test User Story 1 independently
5. Deploy/demo if ready

### Incremental Delivery

1. Complete Setup + Foundational → Foundation ready
2. Add User Story 1 → Test independently → Deploy/Demo (MVP!)
3. Add User Story 2 → Test independently → Deploy/Demo
4. Add User Story 3 → Test independently → Deploy/Demo
5. Each story adds value without breaking previous stories

### Parallel Team Strategy

With multiple developers:

1. Team completes Setup + Foundational together
2. Once Foundational is done:
   - Developer A: User Story 1
   - Developer B: User Story 2
   - Developer C: User Story 3
3. Stories complete and integrate independently

---

## Notes

- [P] tasks = different files, no dependencies
- [Story] label maps task to specific user story for traceability
- Each user story should be independently completable and testable
- Verify tests fail before implementing
- Each contract value, format or check that a task names is marked `new` or `exists: Type.Member`, after a search of `src/`
- One commit per phase that stands alone, made by its commit task (AGENTS.md A.1, rule 8): staged by explicit path, never pushed; no commit when the plan, the tasks or the implement input says so
- A shared file (solution, central packages, notices) goes into the first phase commit that needs it
- Stop at any checkpoint to validate story independently
- Avoid: vague tasks, same file conflicts, cross-story dependencies that break independence
