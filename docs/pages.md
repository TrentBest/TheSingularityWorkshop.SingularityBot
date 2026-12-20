# Documentation site

The documentation source lives in `docs/`. GitHub Pages is built from that Markdown source with Jekyll. `docs/_config.yml` enables relative Markdown links so links such as `architecture.md` resolve to their rendered pages. The workflow stages the docs together with the strategy examples, military plans and JSON schemas before building the site.

## Publishing boundary

- The Pages workflow publishes automatically from `development` when visitor-facing source changes (`docs/`, `strategies/`, `schemas/`, `assets/`, `README.md`, or the Pages build/stamping scripts). A manual `workflow_dispatch` remains available for an intentional rebuild.
- Runtime-only source and diagnostics changes do not trigger a Pages deployment unless they also change one of those visitor-facing paths.
- The workflow builds and uploads a Pages artifact, then deploys it through the `github-pages` environment.
- The build stage and deploy stage are separate. A successful artifact build is not a successful deployment.
- The workflow does not create or depend on a `gh-pages` branch; the repository retains the two-branch policy.

## Publish procedure

1. Commit visitor-facing changes to `development`; the path-filtered workflow starts automatically.
2. For a manual rebuild, run **Actions → Publish documentation → Run workflow** against the intended ref.
3. Confirm the GitHub repository's **Settings → Pages → Build and deployment → Source** is **GitHub Actions**.
4. Verify both the build and deploy jobs succeed, then open the deployment URL and check the rendered site.
5. Record the deployed commit and URL in the project change record.

Do not report the site as live based only on a successful build job. If deployment fails, retain the failure as an explicit blocker and keep the last known published site distinct from the current source.

## Coordinated Experience presentation

The shared direction is coordinated in StoryBuilder's [Cinematic Pages Experience Contract](https://github.com/TrentBest/StoryBuilder/blob/development/docs/CINEMATIC_PAGES_EXPERIENCE_CONTRACT.md), with the cross-repository work tracked in [StoryBuilder issue #26](https://github.com/TrentBest/StoryBuilder/issues/26). StoryBuilder owns the visitor grammar, continuity, and destination handoff; SingularityBot owns its domain narrative, technical claims, local interaction, and evidence.

The shared opening is a concise five-beat sequence:

1. **Arrival** — establish the place and instrument identity.
2. **Purpose** — explain the problem and the repository's actual responsibility.
3. **Composition** — show neighboring capabilities and ownership boundaries.
4. **Proof** — surface a source-backed capability and exact evidence.
5. **Handoff** — give the visitor immediate control and enter exploration.

The target opening is approximately 20–45 seconds, with immediate **Skip / Explore now** and replay controls. SingularityBot's appropriate interaction mode is a command-and-control instrument / operations cockpit, not a forced first-person game. It should make the observation → normalized world → strategic intent → arbitration → unit behavior → validated SC2 action → next observation loop inspectable, while keeping a live match, browser teaching model, static diagram, and test fixture clearly distinct.

### Shared Jazz Hands visual handshake

StoryBuilder's [Jazz Hands Visual Contract](https://github.com/TrentBest/StoryBuilder/blob/development/docs/JAZZ_HANDS_VISUAL_CONTRACT.md) is the authority for the shared signature. A conforming published destination must:

- Visibly render the open-hands mark (👐) beside **JAZZ HANDS** on every published HTML page or application route.
- Link the signature back to the StoryBuilder experience.
- Preserve the recognizable compact gold-on-dark treatment while adapting placement to the repository's own instrument.
- Keep the signature visible and usable with `prefers-reduced-motion`; animation is decorative, never required.
- Validate the marker in every assembled HTML document (or every route/state for a single-page application).
- Keep source/build provenance separate from the signature and identify the exact source revision represented by the artifact.

The mark is a shared design handshake, not evidence that domain capabilities work. A successful Pages artifact build is not a deployment and does not grant deployment authority.

### Evidence and ownership rules

- Claims are classified as **implemented**, **verified**, **illustrative**, **planned**, or **fictional framing**. A test, static diagram, browser fixture, Pages artifact, and live SC2 match are different evidence types.
- SingularityBot owns its domain narrative, source-derived diagrams, local interaction design, working demonstrations, and proof links. StoryBuilder owns shared narrative vocabulary, scene/beat grammar, continuity, and Workshop destination handoff semantics.
- Renderer, Visualize, GUI, Physics, CreatorNetwork, and StoryBuilder are represented as integrated only where the owning repository demonstrates the relevant contract. Shared links or visual language do not create runtime dependencies.
- Audio is optional, user-initiated, rights-declared, captioned where appropriate, and never required to understand the experience. Reduced-motion and silent paths preserve the information.
- StoryBuilder's development branch contains the shared cinematic contract and a static Pages experience. Its interactive WebDemo is a separate application surface, not a hosted service or a SingularityBot runtime dependency.

### Current SingularityBot status and next slice

The repository now has a candidate Operations Cockpit destination at `/experience/`, with a five-beat silent-first opening, skip/replay/pause/manual-step controls, a domain-specific instrument view, an illustrative decision timeline, a source-backed evidence ledger, and a machine-readable StoryBuilder destination declaration. The map and timeline are teaching projections, not live SC2 telemetry.

A shared artifact-preparation script stamps the open-hands **JAZZ HANDS** signature onto every generated HTML page, links it to StoryBuilder, respects reduced motion, and records the exact source SHA plus Pages workflow run/attempt in both page metadata and the destination declaration. A build-only CI path stages the same Pages source, runs Jekyll, stamps the artifact and validates every HTML document; it does not deploy. The manual Pages workflow uses the same staging and stamping scripts before uploading its artifact.

**Publication state remains separate:** the Pages workflow is still manual-only, no deployment has been triggered, and no public route is claimed. The candidate destination remains unverified as a published experience until the artifact and automatic deployment complete and the public route is checked. The cockpit explicitly labels the production coordinator as isolated and does not claim it is the live SC2 action path.

## Site contents

- Architecture, behavior model and implementation boundaries
- Terran economy, production, movement and engagement doctrine
- Strategy authoring, examples and machine-readable schemas
- Diagnostics, local match workflow and evidence acceptance
- ServerSC2 integration contract and roadmap
- Lineage, licensing and migration provenance
