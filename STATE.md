# belt-ramps (gemini-neon/belt-ramps) state
- 04:43 branch ee93c0d5 already on origin/main 4a50907 (#115 merged). PROGRESS §24, choices 228-230.
- full CI (ci8.log) running pid 1226350/1231642 — do not start another.
- Solve perf fix (single Tarjan pass) in afe3b097; probe showed solve 6.4ms -> 1.15ms at 1500 belts.
- shots (two-client host+bot guest) at /workspace/repos/logs/neon9/shots2/.
- TODO: CI green, 2-client test re-check, push, draft PR.
- 05:0x side-view standing shot added (uncommitted? committed). ci8: tests 861/414, smoke ok, loadtest p99 61ms (box busy; sim-only tick bench mine vs base identical 0.67ms mean). Rerunning shots + CI
- 05:13 ci9: sim 861 net 414 smoke ok, loadtest p99 25.5ms; cmp3 interleaved base/mine queued
- 05:2x shot driver fix committed; cmp3 running
05:13 rebased on latest main 32ba9c9f
