# Documentation site

The documentation source lives in `docs/`. GitHub Pages is built from that Markdown source with Jekyll. `docs/_config.yml` enables relative Markdown links so links such as `architecture.md` resolve to their rendered pages. The workflow stages the docs together with the strategy examples, military plans and JSON schemas before building the site.

## Publishing boundary

- The Pages workflow is **manual-only** (`workflow_dispatch`). A normal `development` commit does not deploy the public site.
- The workflow builds and uploads a Pages artifact, then deploys it through the `github-pages` environment.
- The build stage and deploy stage are separate. A successful artifact build is not a successful deployment.
- The workflow does not create or depend on a `gh-pages` branch; the repository retains the two-branch policy.

## Publish procedure

1. Confirm the exact `development` commit intended for publication.
2. Review the rendered home page, navigation links, diagrams, examples and schemas from that commit.
3. Confirm the GitHub repository's **Settings → Pages → Build and deployment → Source** is **GitHub Actions**.
4. Run **Actions → Publish documentation → Run workflow** against the reviewed ref.
5. Verify both the build and deploy jobs succeed, then open the deployment URL and check the rendered site.
6. Record the deployed commit and URL in the project change record.

Do not report the site as live based only on a successful build job. If deployment fails, retain the failure as an explicit blocker and keep the last known published site distinct from the current source.

## Coordinated Experience presentation

SingularityBot's Pages surface has two distinct jobs: provide trustworthy technical documentation and give the project a memorable, source-backed introduction. The current implementation is still the Jekyll documentation site plus the Forge browser workbench; it does not yet contain a cinematic landing sequence or a StoryBuilder-powered narrative runtime.

The intended handoff to [StoryBuilder](https://github.com/TrentBest/StoryBuilder) is content and experience composition, not runtime ownership:

- SingularityBot remains authoritative for its real implementation, build/test evidence, gameplay capability boundaries, and project-specific diagrams.
- StoryBuilder's build-record model can organize the Experience narrative and its design decisions. Its fictional-canon model must remain separate from claims about implemented bot behavior.
- The first StoryBuilder host is AnyApp and its browser host is explicitly later work. Therefore this Pages site must not pretend that StoryBuilder is already integrated or make publication depend on an unimplemented StoryBuilder web runtime.
- A future cinematic opening should be a presentation layer over verified project facts: identify the bot's purpose, reveal its decision/action loop, and transition into immediately useful proof/status surfaces. The documentation and Forge routes must remain directly reachable and accessible when motion, audio, or scripting is unavailable.
- Any cross-repository StoryBuilder handoff should use explicit, versioned content/evidence references. It must not introduce a dependency from the live SC2 bot runtime to StoryBuilder.

This is a coordination contract, not a claim that the cinematic experience exists. The current publication workflow remains manual-only, and no deployment is performed by a development commit.

## Site contents

- Architecture, behavior model and implementation boundaries
- Terran economy, production, movement and engagement doctrine
- Strategy authoring, examples and machine-readable schemas
- Diagnostics, local match workflow and evidence acceptance
- ServerSC2 integration contract and roadmap
- Lineage, licensing and migration provenance
