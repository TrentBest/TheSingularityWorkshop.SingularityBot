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

The shared direction is now documented in StoryBuilder's [Cinematic Pages Experience Contract](https://github.com/TrentBest/StoryBuilder/blob/development/docs/CINEMATIC_PAGES_EXPERIENCE_CONTRACT.md), coordinated through [StoryBuilder issue #26](https://github.com/TrentBest/StoryBuilder/issues/26). The contract defines shared narrative beats and visitor handoff semantics while keeping each repository responsible for its own domain explanation, authored scenes/assets, interaction mode, working demonstration, and evidence links.

For SingularityBot, the appropriate destination is a command-and-control instrument rather than a generic FPS/RPG template. Its opening should explain the SC2 decision/action loop, identify the runtime's ownership boundaries, show one source-backed capability and exact CI evidence, then hand the visitor into an explorable operational picture. The shared opening target is approximately 20–45 seconds, with immediate **Skip / Explore now** and replay controls; the beats are Arrival, Purpose, Composition, Proof, and Handoff.

The implementation boundary remains explicit:

- SingularityBot owns its domain narrative, technical claims, source-derived diagrams, local interaction design, and proof links. StoryBuilder owns shared narrative vocabulary, scene/beat grammar, continuity, and Workshop destination handoff semantics.
- A destination's claims must be labelled as implemented, verified, illustrative, planned, or fictional framing. A test, static diagram, browser fixture, Pages artifact, and live SC2 match are different kinds of evidence.
- A cockpit/instrument-panel interaction is a valid domain-specific mode. Do not force a first-person or point-and-click controller where it misrepresents the bot.
- Audio is optional, user-initiated, rights-declared, captioned where appropriate, and never required to understand the experience. Reduced-motion and silent paths must preserve the information.
- Renderer, Visualize, GUI, Physics, CreatorNetwork, and StoryBuilder must only be represented as integrated where the owning repository has demonstrated the relevant contract. Shared links or visual language do not create runtime dependencies.
- StoryBuilder's development branch now contains the shared cinematic contract and a static Pages experience. Its interactive WebDemo remains a separate application surface; this does not make it a hosted StoryBuilder service or a dependency of the SingularityBot runtime.
- The current SingularityBot Pages site remains Jekyll documentation plus Forge. It does not yet implement the cinematic opening or the shared destination declaration. The Pages workflow remains manual-only; development commits do not deploy.

The next concrete Pages slice is to author SingularityBot's own destination declaration and scene sequence against the shared contract, with the current source revision and evidence links supplied by the repository build rather than hand-maintained claims. Only after the artifact is built, inspected, and explicitly authorized should deployment be considered.

## Site contents

- Architecture, behavior model and implementation boundaries
- Terran economy, production, movement and engagement doctrine
- Strategy authoring, examples and machine-readable schemas
- Diagnostics, local match workflow and evidence acceptance
- ServerSC2 integration contract and roadmap
- Lineage, licensing and migration provenance
