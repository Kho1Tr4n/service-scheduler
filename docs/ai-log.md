# AI Collaboration Log

Running log of how AI (Claude Code) was directed, and where its output was corrected or rejected.

| Date | Task | What AI proposed | What I verified / changed | Why |
|------|------|------------------|---------------------------|-----|
| 2026-12-19 | Requirement analysis | Summary of the brief that left domain terms unexplained | Re-read the original brief; corrected domain from rental to service workshop | Summaries can distort meaning; the source brief is the reference |
| 2026-12-20 | Data model review | Asked AI to document my data model and flag inconsistencies instead of fixing them | It found 3 real gaps: no way to obtain vehicle_id, bay/technician could belong to different dealerships, skill/vehicle-type rules not stated. I decided each one | AI as a reviewer of my design, not its author |
