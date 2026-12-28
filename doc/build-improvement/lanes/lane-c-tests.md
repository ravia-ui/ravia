# DX2 C · Test and plugin ownership

[Schedule](README.md) · [Implementation](../dx2.plan.md) · [Checklist](../milestones/dx2.md)

Own test projects, fixtures and the division between portable logic, engine behavior and real platforms. Coordinate public contracts with the platform owners.

1. Inventory cases and theory rows before any move. Assign logical owners and distinguish unit, contract and integration cases even inside one assembly. Use separate projects for Maps and fake providers. Separate projection checks from dense stress. Keep real decoding, rendering, frame retirement and live integrations visible to routing.
2. Extract runtime and control-state tests. Keep pure projects free of the rendering harness. Preserve collection and allocation behavior.
3. Isolate real subprocesses and M2a and M4b outputs, then M6b bindgen. Separate SQLite generator, database and render requirements. Rank remaining groups by observed cost and dependencies.
4. Identify eligible jobs, hidden writers and sample fixtures for 1.5 and 1.6.
5. Supply a small managed engine consumer and preserve broad compatibility tests. Cover the Android source-only boundary, legacy package consumers and Web adapter behavior.
6. Demonstrate each new suite from a clean tree with unrelated inputs absent. Give B the full ownership mapping, including cases that stayed behind.

Hand off before/after discovery, required assets, changed dependencies, test outcomes and coverage by product assembly to [verification](lane-d-verification.md).
