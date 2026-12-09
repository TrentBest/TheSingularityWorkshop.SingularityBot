(() => {
  "use strict";

  const $ = (id) => document.getElementById(id);
  const reducedMotion = window.matchMedia("(prefers-reduced-motion: reduce)").matches;

  const beats = [
    {
      phase: "ARRIVAL",
      title: "The Match Signal",
      description: "An authored battlefield projection resolves from fog. This is the Operations Deck — not a live match feed."
    },
    {
      phase: "PURPOSE",
      title: "Command the Decision",
      description: "SingularityBot turns authoritative SC2 observations into strategic decisions, coordinated unit behavior, and evidence-gated action requests."
    },
    {
      phase: "COMPOSITION",
      title: "The Executive Cycle",
      description: "The live observation path enforces stage order. TerranCommander owns Economy, Intelligence and Scouting advisors; opening, macro, production and tactical policies remain in shared controllers."
    },
    {
      phase: "PROOF",
      title: "Intent Under Evidence",
      description: "Production reservations and reconciliation are implemented in an isolated coordinator. The live host action path remains a separate integration gate."
    },
    {
      phase: "HANDOFF",
      title: "Take the Operations Chair",
      description: "Explore the decision timeline, inspect source evidence, and enter Forge. The static page does not connect to a live SC2 session."
    }
  ];

  const timeline = [
    {
      label: "OBSERVE",
      title: "A new observation arrives",
      description: "The host provides the current observation. The bot reasons from visible facts, current resources and authoritative game data."
    },
    {
      label: "NORMALIZE",
      title: "Facts become a stable world model",
      description: "Protocol data is normalized into domain facts. Fog, missing units and inferred information remain distinct from authoritative destruction."
    },
    {
      label: "ASSESS",
      title: "The executive updates match context",
      description: "The executive reaction stage updates match and spatial context before policy specialists evaluate their domains."
    },
    {
      label: "PROPOSE",
      title: "Policy produces intents and jobs",
      description: "TerranCommander owns the Terran advisor roster. The broader opening, macro, production and tactical policy remains in shared controllers."
    },
    {
      label: "VALIDATE",
      title: "One action authority decides",
      description: "The action pipeline checks current evidence, ownership, affordability, prerequisites, ability identity and target legality before translation."
    },
    {
      label: "RECONCILE",
      title: "The next observation is the proof",
      description: "A submitted command is not proof of execution. Outcomes are reconciled from correlated results and authoritative observations."
    }
  ];

  let beatIndex = 0;
  let beatTimer = null;
  let paused = false;

  function renderBeat(index) {
    beatIndex = Math.max(0, Math.min(beats.length - 1, index));
    const beat = beats[beatIndex];
    $("beat-number").textContent = String(beatIndex + 1).padStart(2, "0") + " / 05";
    $("beat-phase").textContent = beat.phase;
    $("beat-title").textContent = beat.title;
    $("beat-description").textContent = beat.description;
    $("beat-progress-fill").style.width = ((beatIndex + 1) / beats.length * 100) + "%";
    const progress = $("beat-progress-fill").parentElement;
    progress.setAttribute("aria-valuenow", String(beatIndex + 1));
  }

  function stopBeatTimer() {
    if (beatTimer !== null) {
      window.clearTimeout(beatTimer);
      beatTimer = null;
    }
  }

  function scheduleNextBeat() {
    stopBeatTimer();
    if (paused || reducedMotion || beatIndex >= beats.length - 1) return;
    beatTimer = window.setTimeout(() => {
      renderBeat(beatIndex + 1);
      scheduleNextBeat();
    }, 4200);
  }

  function startOpening() {
    stopBeatTimer();
    paused = false;
    $("pause-opening").textContent = "Pause sequence";
    $("pause-opening").setAttribute("aria-pressed", "false");
    renderBeat(0);
    scheduleNextBeat();
  }

  function enterOperations() {
    stopBeatTimer();
    $("opening").classList.add("opening-complete");
    $("operations").scrollIntoView({ behavior: reducedMotion ? "auto" : "smooth", block: "start" });
    $("operations-title").setAttribute("tabindex", "-1");
    $("operations-title").focus({ preventScroll: true });
  }

  $("skip-opening").addEventListener("click", enterOperations);
  $("replay-opening").addEventListener("click", () => {
    $("opening").classList.remove("opening-complete");
    startOpening();
    $("opening-title").focus({ preventScroll: true });
  });
  $("next-beat").addEventListener("click", () => {
    if (beatIndex >= beats.length - 1) {
      enterOperations();
      return;
    }
    renderBeat(beatIndex + 1);
    scheduleNextBeat();
  });
  $("pause-opening").addEventListener("click", () => {
    paused = !paused;
    $("pause-opening").textContent = paused ? "Resume sequence" : "Pause sequence";
    $("pause-opening").setAttribute("aria-pressed", String(paused));
    if (paused) stopBeatTimer();
    else scheduleNextBeat();
  });

  function renderTimeline(index) {
    const selected = Math.max(0, Math.min(timeline.length - 1, index));
    const item = timeline[selected];
    $("timeline-slider").value = String(selected);
    $("timeline-index").textContent = String(selected + 1).padStart(2, "0");
    $("timeline-stage-label").textContent = item.label;
    $("timeline-title").textContent = item.title;
    $("timeline-description").textContent = item.description;
    document.querySelectorAll(".timeline-step").forEach(button => {
      const active = Number(button.dataset.step) === selected;
      button.classList.toggle("is-active", active);
      button.setAttribute("aria-current", active ? "step" : "false");
    });
  }

  $("timeline-slider").addEventListener("input", event => renderTimeline(Number(event.target.value)));
  $("timeline-prev").addEventListener("click", () => renderTimeline(Number($("timeline-slider").value) - 1));
  $("timeline-next").addEventListener("click", () => renderTimeline(Number($("timeline-slider").value) + 1));
  document.querySelectorAll(".timeline-step").forEach(button => {
    button.addEventListener("click", () => renderTimeline(Number(button.dataset.step)));
  });

  async function loadProvenance() {
    const sourceLink = $("source-revision");
    try {
      const response = await fetch("destination.json", { cache: "no-store" });
      if (!response.ok) throw new Error("Destination declaration unavailable.");
      const declaration = await response.json();
      const revision = declaration.sourceRevision;
      const build = declaration.pagesBuild || {};
      if (typeof revision === "string" && /^[0-9a-f]{40}$/i.test(revision)) {
        sourceLink.textContent = revision.slice(0, 12);
        sourceLink.href = "https://github.com/TrentBest/TheSingularityWorkshop.SingularityBot/commit/" + revision;
        document.querySelectorAll("[data-source-path]").forEach(link => {
          const path = link.dataset.sourcePath;
          link.href = "https://github.com/TrentBest/TheSingularityWorkshop.SingularityBot/blob/" +
            revision + "/" + path;
        });
      } else {
        sourceLink.textContent = "UNSTAMPED PREVIEW";
      }
      $("pages-run").textContent = build.runId
        ? String(build.runId) + "/" + String(build.runAttempt || "1")
        : "NOT BUILT";
    } catch {
      sourceLink.textContent = "UNSTAMPED PREVIEW";
      $("pages-run").textContent = "PROVENANCE UNAVAILABLE";
    }
  }

  renderTimeline(0);
  loadProvenance();
  if (!reducedMotion) scheduleNextBeat();
})();
