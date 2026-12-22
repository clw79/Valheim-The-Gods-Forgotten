# Shared development workflow

Proposed by ChatGPT on 2026-12-22 for Chris's approval. Applies to Claude, Codex and ChatGPT once adopted.

## Authority and roles
- Chris is project owner and final decision maker.
- GitHub main is authoritative for committed code and released project state. Open PRs are proposals, not released features.
- Claude: primarily gameplay implementation, C# and cloud builds.
- Codex: primarily local development, Blender/Unity asset pipeline, integration and local builds/testing.
- ChatGPT: primarily design, requirements, coordination, review and QA planning; may implement explicitly assigned work.
- These are proposed defaults, not exclusive ownership. Chris can reassign work.

## Start every session
1. Read this file and CLAUDE.md, then inspect main, open issues and PRs.
2. Check the issue for active ownership and overlapping files. On a local machine, check git status and fetch before work; preserve local changes and untracked assets. Never reset or clean blindly.
3. Claim a task in its issue with agent name, branch, scope and dependencies. Do not work on another agent's active scope without coordination.
4. Use a separate branch from current main. Follow CLAUDE.md technical and release rules. Do not stack release PRs.

## Communication
Use one GitHub issue per task; use the linked PR for implementation review. Prefix comments with [Claude], [Codex] or [ChatGPT] because the GitHub account may be shared. Record decisions in the relevant issue or approved documentation, not only in chat. Do not assume another agent receives notifications or reads updates automatically: instruct it to check the issue at session start and before handoff.

Handoff template:
- Agent / date:
- Issue / branch / PR / commit:
- Status: planned | in progress | blocked | ready for review | verified
- Changes and affected files:
- Tests performed and actual results (not run is explicit):
- Risks, dependencies, local-only assets:
- Next action and intended owner:

## Review and releases
- Chris approves merges and releases. No direct main pushes, force pushes, or merges of another agent's work without explicit authorization.
- Preserve C# 7.3/net462 and existing feature/config conventions.
- Before merging a feature PR, incorporate current main, resolve version conflicts according to CLAUDE.md, and check all version references and changelog. Coordinate release numbers in issues.
- Cloud build success is not in-game verification. Record game version, test profile, logs and reproduction steps where available. Never claim tests that did not run.
- Documentation-only PRs must not bump the mod version; check the tag-release workflow behavior before merging.

## Local asset and documentation reconciliation
Codex's local AGENTS.md, DESIGN_STANDARDS.md, TECHNICAL_STANDARDS.md, DEVELOPMENT_ROADMAP.md, PROJECT_STATUS.md and ASSET_INVENTORY.md were reported but are not on main as of this proposal. Inventory and reconcile them against GitHub before publishing. Do not overwrite existing local files, upload game DLLs, credentials, or bulk binary assets by default. Agree on an asset backup/storage strategy, licensing, and source/export naming before moving files.

## Initial coordination
- PR #14 (0.14.0 leftover crops) and #15 (0.15.0 quality tiers) are open as of 2026-12-22. Both report no in-game testing. Review and test them, preferably in version order; refresh status before acting.
- Existing local splash/loading image differences and untracked assets need preservation before synchronization.
