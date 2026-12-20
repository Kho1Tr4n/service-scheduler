# AI Collaboration Log

Running log of how AI (Claude Code) was directed, and where its output was corrected or rejected.

| Date | Task | What AI proposed | What I verified / changed | Why |
|------|------|------------------|---------------------------|-----|
| 2026-12-19 | Requirement analysis | Summary of the brief that left domain terms unexplained | Re-read the original brief; corrected domain from rental to service workshop | Summaries can distort meaning; the source brief is the reference |
| 2026-12-20 | Data model review | Asked AI to document my data model and flag inconsistencies instead of fixing them | It found 3 real gaps: no way to obtain vehicle_id, bay/technician could belong to different dealerships, skill/vehicle-type rules not stated. I decided each one | AI as a reviewer of my design, not its author |
| 2026-12-20 | Feature 01 spec | AC-3 used the same technician for the bay-overlap test (either constraint could fire); seed data in the migration, shared with tests; noted the ADR's `appointments` table name instead of fixing it | AC-3 now uses different technicians and AC-3/AC-4 assert the constraint name; added a different-bay-and-technician AC; migration is schema-only, seed runs on startup in Development, tests create their own data; ADR 0001 fixed | A test must prove the specific constraint fires; tests must not depend on demo data; fix the source of an inconsistency instead of documenting it |
| 2026-12-20 | T1 architecture test | Test that Domain references no framework assemblies; it passed on an empty Domain | Added EF Core to Domain: test stayed green with the package unused, turned red once a type was used. Reverted. | A green test proves nothing until I've seen it fail |
| 2026-12-20 | T2 review | Summary listed 4 schema checks; did not mention the constraint test was marked Skip instead of failing | Found it by reading the test code; made T3 remove the Skip and required skipped tests to be reported | A skipped test is silent; summaries can hide what code shows |

