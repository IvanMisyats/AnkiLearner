# Architecture Decision Records

> One record per significant decision or feature: the context, what was chosen, and what it costs.
> Lives in `docs/decisions/` next to the long-form design records (see its README).
> Append new records at the bottom with the next number. Never rewrite an accepted record. Supersede
> it with a new one and set the old one's status to "Superseded by ADR-NNNN". Defects to fix later go
> in [`BACKLOG.md`](../BACKLOG.md), not here. Records 0001–0005 were written retroactively (2026-11-16)
> from the project history.

| # | Date | Title | Status |
|---|------|-------|--------|
| [0001](#adr-0001--v1-foundation) | 2026-07-02 | v1 foundation | Accepted |
| [0002](#adr-0002--production-hosting) | 2026-07-25 | Production hosting | Accepted |
| [0003](#adr-0003--personal-access-tokens) | 2026-07-28 | Personal access tokens | Accepted |
| [0004](#adr-0004--grade-aware-intervals) | 2026-09-06 | Grade-aware intervals | Superseded by 0013 |
| [0005](#adr-0005--reset-progress-and-reviewed-today) | 2026-09-06 | Reset progress and reviewed-today | Accepted |
| [0006](#adr-0006--translate-mode) | 2026-11-16 | Translate mode | Accepted |
| [0007](#adr-0007--citation-form-and-article-insensitive-matching) | 2026-11-16 | Citation form and article-insensitive matching | Accepted |
| [0008](#adr-0008--newest-first-new-cards-and-study-again) | 2026-11-16 | Newest-first new cards and Study again | Accepted |
| [0009](#adr-0009--installable-app-without-a-service-worker) | 2026-11-16 | Installable app without a service worker | Accepted |
| [0010](#adr-0010--claude-haiku-55-model-and-effort-in-config) | 2026-11-16 | Claude Haiku 5.5; model and effort in config | Accepted |
| [0011](#adr-0011--appenv-edits-apply-without-a-redeploy) | 2026-11-16 | `app.env` edits apply without a redeploy | Accepted |
| [0012](#adr-0012--review-log) | 2026-11-24 | Review log | Accepted |
| [0013](#adr-0013--fsrs-6-scheduler) | 2026-11-24 | FSRS-6 scheduler | Accepted |
| [0014](#adr-0014--one-learning-step-for-new-cards) | 2026-11-24 | One learning step for new cards | Accepted |
| [0015](#adr-0015--improve-existing-words-with-ai) | 2026-11-29 | Improve existing words with AI | Accepted |
| [0016](#adr-0016--sibling-rule-a-words-directions-dont-share-a-session-day) | 2026-11-29 | Sibling rule: a word's directions don't share a session day | Accepted |
| [0017](#adr-0017--one-srs-score-per-skill-in-context-fill-the-gap) | 2026-12-08 | One SRS score per skill; In context (fill the gap) | Accepted |
| [0018](#adr-0018--several-learning-languages-per-account-courses) | 2026-12-09 | Several learning languages per account (courses) | Accepted |
| [0019](#adr-0019--default-fsrs-weights-for-everyone-every-card-recalculated) | 2026-12-09 | Default FSRS weights for everyone; every card recalculated | Accepted |

---

## ADR-0001 — v1 foundation
- **Status:** Accepted (2026-07-02). "1 learning language" is superseded by ADR-0018.
- **Context:** the DanishLearner POC (Razor Pages, SQLite, single user) proved the idea. A hosted, multi-user, language-generic rewrite was needed.
- **Decision:** the 17 locked decisions in `CLAUDE.md` → "Confirmed decisions":
  - multi-user accounts
  - 1 learning language + N known languages
  - `.apkg` import with progress
  - Claude Haiku lookup behind `IWordLookupProvider`, with a server-level key
  - sanitized HTML content
  - tags + study-all
  - SM-2
  - .NET 10 Web API + EF Core + PostgreSQL
  - Angular + Material
  - Docker
  - minimal auth
- **Consequences:**
  - The owner is a .NET developer new to Angular, so frontend code must stay plain and commented.
  - The DB is the source of truth; Anki is only an import target.
- **Links:** `docs/SPECIFICATION.md`, `docs/IMPLEMENTATION_PLAN.md`.

## ADR-0002 — Production hosting
- **Status:** Accepted (2026-07-25). Resolves `CLAUDE.md` decision #13 ("CI/CD + reverse proxy deferred").
- **Context:** v1 had to run on the owner's shared VPS next to another application.
- **Decision:**
  - **One image.** The Angular build is baked into the API's `wwwroot`, built by GitHub Actions and pushed to GHCR.
  - **Deploy.** CD deploys over SSH to a forced-command script that runs `docker compose pull/up` under a rootless Docker user and waits for `/api/health`.
  - **Proxy.** Host nginx is a pure reverse proxy; TLS uses a Cloudflare Origin CA certificate, with Cloudflare in front.
  - **Backups.** restic backups.
- **Consequences:**
  - Static files are served by ASP.NET, so their cache headers are the app's job (see ADR-0009).
  - Host bootstrap lives in the private ops repo.
- **Links:** `infra/README.md`.

## ADR-0003 — Personal access tokens
- **Status:** Accepted (2026-07-28).
- **Context:** scripts and Claude skills (e.g. `danish-word`) need to add words without a browser session.
- **Decision:**
  - Long-lived `ankl_…` tokens as a second auth scheme, routed by a policy scheme next to the SPA JWT.
  - Each token has full-account scope and is managed only by a password login.
  - No scopes, no management UI.
- **Consequences:** a leaked token is a full-account credential; keep tokens out of shared scripts.
- **Links:** `README.md` → API tokens.

## ADR-0004 — Grade-aware intervals
- **Status:** Superseded by ADR-0013 (2026-11-24). Accepted 2026-09-06.
- **Context:** textbook SM-2 gives Hard, Good and Easy the same next interval, so the three button hints read alike.
- **Decision:**
  - Keep the SM-2 ladder as the Good baseline.
  - Layer on Anki's hard factor (1.2), easy bonus (1.3) and easy interval (4 d).
  - Cap the interval with the per-user `MaxIntervalDays` (default 36500).
- **Consequences:** intervals no longer match textbook SM-2 exactly; the rules are in spec §5.
- **Links:** `Core/Srs/Sm2.cs`, spec §5.

## ADR-0005 — Reset progress and reviewed-today
- **Status:** Accepted (2026-09-06).
- **Context:** the user wanted to restart a badly learned word, and to see how much had been studied today.
- **Decision:**
  - `DELETE /api/words/{id}/progress` drops the word's SRS states in every direction, behind a confirm dialog.
  - `reviewedToday` is derived from `SrsState.LastReviewed` against the UTC day.
  - No schema change.
- **Consequences:**
  - A reset word becomes "new" again.
  - Since ADR-0008 (newest-first) a reset *old* word waits behind newer new words; that's why "Study again" was added.
- **Links:** spec FR-D8, FR-R1.

## ADR-0006 — Translate mode
- **Status:** Accepted (2026-11-16).
- **Context:**
  - The owner mostly meets unknown Danish words on an Android phone.
  - The AI lookup only worked Danish → known languages, and was buried in the add-word form.
- **Decision:**
  - **Two modes.** `/` is a neutral selector: Translate or Learn. The owner didn't know which mode he'd use more. The study dashboard moved to `/study`.
  - **`POST /api/translate`** runs on the same Claude provider as lookup:
    - **Source detection:** auto-detects the source language among the user's languages, with a manual override; any other language returns 422.
    - **Input limits:** at most 300 characters, i.e. one sentence.
    - **Cost control:** shares the per-user `lookup` rate limit.
    - **Schema:** the structured-output schema is identical for every request of a user, because the API caches compiled schemas. The override travels in the user message.
  - **Result.** The translation plus **AI-picked learning-language cards**:
    - **Danish input:** the word's entry.
    - **English input:** Danish alternatives, with a note on how they differ.
    - **Sentence:** the words worth learning.
    - Multi-word input also gets an optional "whole input" card.
    - When the input is a sentence, every card's example is the user's own sentence.
  - **One-tap Add.** No review form; saved words are tagged `translated`. Words already in the dictionary are flagged and offer Study again (ADR-0008) or Add anyway.
  - **Back without a new call.** The last result is kept in memory (a root state service keyed by user + languages), so Back doesn't make a new paid call. This is not history.
  - **Rules live in Core.** All deterministic rules are in a pure, tested `TranslateShaper`. The controller only validates, calls the provider and flags existing words.
- **Alternatives rejected:**
  - A translate box on the home page: zero taps, but the owner preferred a neutral chooser.
  - Picking words by tapping the sentence: too much phone UI.
  - A review form before saving: slower; edits can happen later.
- **Consequences:**
  - Every translation is a paid AI call, at about 2–12 s on Haiku 4.5 (not yet measured live).
  - AI mistakes can land in the dictionary, but they stay editable.
  - No schema change or migration.
- **Links:**
  - `docs/decisions/translate-mode.md`: design record, review deviations and phases.
  - Spec §3.8 (FR-T*).

## ADR-0007 — Citation form and article-insensitive matching
- **Status:** Accepted (2026-11-16).
- **Context:**
  - The owner's dictionary mixes forms: ~290 nouns are stored as "en aftale", 39 verbs as "at stege", the rest bare.
  - The study card doesn't show the separate gender field.
  - Exact matching missed about a third of existing words.
- **Decision:**
  - **Saved term = citation form.** AI-produced terms (Translate and the form's Look up) carry the article or infinitive marker ("en aftale", "at spise") for languages with a particle table (only Danish today); other languages use the lemma. The gender field is still filled.
  - **Matching ignores one leading particle.** `TermNormalizer.MatchKey/MatchCandidates` strip one particle from the per-language table (`da` → en/et/at). Candidates feed an indexed `TermNormalized IN (…)` query. An exact match wins, then the oldest word, then the lowest id. Used by the duplicate warning and Translate.
  - **Homographs stay separate.** A saved word that exactly matches one card never flags a different card ("gift" vs "en gift"). Same-spelling cards merge their meanings.
- **Consequences:**
  - Accepted false positives such as "en gang" vs "gang" (hence "Add anyway").
  - The Anki importer still matches exactly (`BACKLOG.md`).
  - Other learning languages need a table entry to get the same behaviour.

## ADR-0008 — Newest-first new cards and Study again
- **Status:** Accepted (2026-11-16).
- **Context:** with ~460 never-studied imported card directions and 20 new cards a day, a word met today would wait about three weeks under oldest-first ordering.
- **Decision:**
  - **Newest-first.** New cards are served newest-first (`CreatedAt` desc, `Id` as a stable tie-break).
  - **Study again** (`POST /api/words/{id}/relearn`, `Sm2.Relearn`) instead of reset:
    - Repetitions 0, interval 0, lapses + 1, ease kept.
    - `Due = min(Due, now)`, so an overdue card keeps its place.
    - Never-studied directions get a state that is due now; it counts toward today's new allowance.
    - It deletes nothing, so there is no confirm dialog.
    - Offered on Translate cards and in the word form, next to Reset progress.
- **Consequences:**
  - The imported backlog only gets the daily slots left over after new words.
  - Reset progress now sends an old word behind the backlog; Study again is the intended "I forgot this" action.

## ADR-0009 — Installable app without a service worker
- **Status:** Accepted (2026-11-16).
- **Context:**
  - Opening the site quickly on the phone matters for Translate mode.
  - Android can share selected text to an installed web app.
- **Decision:**
  - **Manifest:** `manifest.webmanifest` gives a standalone app, original icons, long-press shortcuts (Translate, Learn) and a GET **share target** → `/translate?q=…` (also reading `title`/`url`).
  - **No service worker.** Chrome no longer requires one to install, and one risks serving stale deploys.
  - **Cache policy (fixed with this change):**
    - Only content-hashed `.js`/`.css` are `immutable` for a year.
    - Everything else, including `index.html`, the SPA fallback for deep links, the manifest, icons and favicon, is `no-cache`.
    - One shared `StaticFileOptions` (`SpaStaticFiles`) for both.
  - **Login keeps the target.** Login preserves a validated `returnUrl` (`safeReturnUrl`), so a share survives re-login.
- **Consequences:**
  - No offline mode.
  - An installed app resumed after a deploy can hit a missing lazy chunk (`BACKLOG.md`).
  - Very long GET shares get a 414.
  - The first deploy needs a one-time Cloudflare purge, because the old favicon was cached as immutable.
- **Links:** `infra/README.md` → Android app (PWA), smoke test.

## ADR-0010 — Claude Haiku 5.5; model and effort in config
- **Status:** Accepted (2026-11-16).
- **Context:**
  - `claude-haiku-5-5` costs about a tenth of `claude-haiku-4-5` ($0.10 / $0.50 vs $1 / $5 per million input / output tokens).
  - It thinks by default (adaptive thinking, default effort `medium`), which adds latency and output tokens. `claude-haiku-4-5` rejects the effort parameter.
  - The model id was a code default, so every new model needed a code change.
- **Decision:**
  - `Anthropic:Model` defaults to `claude-haiku-5-5` and `Anthropic:Effort` to `low`. Both apply to word lookup and Translate, which share one request path (`ClaudeLookupProvider.CreateAsync`).
  - Effort goes out as `output_config.effort`. `default` (or empty) sends none, so a model without effort support still works.
  - Thinking stays on; effort is the only knob. Thinking blocks come back empty and are skipped; only the text block is parsed.
  - `MaxTokens` (4096) now includes thinking. `TimeoutSeconds` (30) is unchanged.
  - Production sets `ANTHROPIC_MODEL` / `ANTHROPIC_EFFORT` in `app.env`; locally the key lives in user-secrets (`UserSecretsId` on the API project).
- **Consequences:**
  - Rolling back is config only: `Anthropic:Model=claude-haiku-4-5`, `Anthropic:Effort=default`.
  - Latency against Haiku 4.5 is not measured yet. If translations hit the 30 s timeout, lower the effort or raise `TimeoutSeconds`.
  - A refusal still ends as a 502 (`EnsureCompleted`); Haiku 5.5 has no server-side refusal fallback.

## ADR-0011 — `app.env` edits apply without a redeploy
- **Status:** Accepted (2026-11-16).
- **Context:**
  - `anki-deploy` compared only image IDs. An edit to `app.env` (a new model, effort or key) sat unapplied until the next image shipped, and the 5-minute timer did nothing either.
  - With the model now in config (ADR-0010), changing a setting should not need a code push.
- **Decision:**
  - `anki-deploy` also compares `docker compose config --hash` (computed from the files as they are now) with the config-hash label on the running containers. Any difference runs `up -d`, which recreates only the changed services.
  - `app.env` is the one production settings file; `app.env.example` lists the AI settings first.
  - The API still gets only the variables compose maps for it, not the whole file: `app.env` holds the Postgres superuser password, which the API never sees.
- **Consequences:**
  - An `app.env` edit takes effect within 5 minutes, or at once with `sudo machinectl shell anki@ /usr/local/bin/anki-deploy`.
  - The script is installed on the host by hand, not shipped by CD. It takes effect only after it is reinstalled there (`infra/README.md`).

## ADR-0012 — Review log
- **Status:** Accepted (2026-11-24).
- **Context:**
  - `SrsState` keeps only the latest snapshot per card, so every grade overwrites the one before. Nothing records *when* a card was reviewed or *which* button was pressed.
  - The planned FSRS scheduler is fitted to a user's own review history and can replay it. Every day without a log is history lost for good; July–November 2026 already is.
- **Decision:**
  - New append-only table `ReviewLog` (`ReviewLogEntry`): one row per event, per direction.
    - `Kind`: `Review` (a grade press, in-session Again repeats included), `Relearn` (Study again) or `Reset`. Relearn and reset are their own kinds so a later fit or replay doesn't mistake them for grades.
    - `Source`: `Site`, or `Anki` for a future import of Anki's revlog into the same table.
    - The grade, the event time, `PreviousReviewAt` (real elapsed time, overdue days included), and interval / ease / due before and after.
  - The row is written in the same transaction as the state change. Reset inserts its rows and runs `ExecuteDelete` inside one explicit transaction, so a concurrent reset still deletes nothing instead of failing.
  - Deleting a word deletes its history (cascade); resetting it keeps the history plus a `Reset` row.
  - No API or UI yet; the data is read with SQL until FSRS needs it.
- **Consequences:**
  - About one row per press: a few hundred rows a day at most.
  - The state before the first logged event of a pre-existing card is in that row's `…Before` columns. Earlier history exists only in Anki's export.
  - `reviewedToday` (FR-R1) still counts from `SrsState.LastReviewed`; it could move to the log later.
  - FSRS will add its own columns (stability, difficulty, retrievability) in its migration.

## ADR-0013 — FSRS-6 scheduler
- **Status:** Accepted (2026-11-24). Supersedes ADR-0004 and the SM-2 part of ADR-0001's decision #8.
  Its per-user (pasted) weights are superseded by ADR-0019.
- **Context:**
  - SM-2 as built here penalised ease −0.32 per Again press (in-session repeats included) and only Easy restored it, so struggling cards sank to the 1.3 floor for good ("ease hell").
  - It ignored overdue time and restarted the 1 d / 6 d ladder after any lapse. That is costly for a learner who skips sessions.
  - FSRS (Anki's scheduler since 23.10) models recall per card, predicts it markedly better, and can be fitted to the user's own history. On the primary user's Anki history, fitted weights roughly halved the calibration error of the defaults.
- **Decision:**
  - **Engine:** FSRS-6 (21 weights) ported from py-fsrs 6.3.3 into `Core/Srs/Fsrs.cs`. Tests pin values from a calendar-day replay that reproduced Anki's own `compute_memory_state` on a real 1.4k-card collection, plus one real card checked against Anki directly.
  - **Deviations from py-fsrs, all Anki's behaviour:**
    - elapsed time in calendar days, cut at UTC midnight (Anki: 04:00 local);
    - passing intervals kept in order (Good ≥ Hard + 1, Easy ≥ Good + 1);
    - no learning steps (Again = 10 minutes);
    - deterministic fuzz, so hints equal what a grade schedules.
  - **Settings:** desired retention (default 0.90) and pasted weights (default py-fsrs's). Fitting stays outside the app: Anki's optimizer, which also runs headless through the `anki` pip package.
  - **Setup of pre-FSRS cards ("hybrid"):**
    - Difficulty from the replayed Anki history, Stability from it where the card wasn't reviewed on the site since the import, else from the SM-2 snapshot.
    - Without history, a lapse-count heuristic for Difficulty. Converting SM-2 ease was measured and rejected: with fitted weights it put nearly every card at D ≈ 8 where history said ≈ 1.
    - Every set-up card is rescheduled from its memory.
  - **Re-running setup:** setup reruns for cards not yet studied under FSRS after startup, after an import and after a change of weights / retention / cap. `Setup` log rows keep the SM-2 starting point, and an unchanged result writes nothing.
  - **Anki history import (FR-I9):** the `revlog` goes into the review log. A "history only" mode adds no words, so deleted words don't come back. One card per word and direction, picked by the fields FSRS never changes; idempotent.
  - **Study order:** due Again repeats → new words, while a daily limit allows → due reviews, highest recall first → new words when unlimited → learn-ahead.
  - **Concurrency:** `SrsState` gets an `xmin` row version. A setup run skips cards changed under it, and a colliding grade or Study again gets 409.
- **Consequences:**
  - Intervals get much longer for well-known cards, and a stale backlog shrinks at setup: cards FSRS considers still known leave it.
  - Study again keeps its meaning (forgotten, no difficulty penalty), but now also counts as reviewed today (FR-R1), because it sets `LastReviewed`.
  - `EaseFactor` / `Repetitions` are legacy inputs; dropping them is a backlog item.
  - Later re-fits apply to already studied cards going forward only. A full recompute from the log is a backlog item, and so is a per-user day start.
- **Links:** spec §5, FR-S8, FR-I9, FR-R4; `docs/decisions/fsrs.md`; `Core/Srs/Fsrs.cs`, `Core/Srs/FsrsSetup.cs`, `Api/Services/FsrsInitializer.cs`.

## ADR-0014 — One learning step for new cards
- **Status:** Accepted (2026-11-24). Supersedes ADR-0013's "no learning steps".
- **Context:**
  - Without learning steps, a new card's first Good scheduled days at once. With weights fitted to the primary user's Anki history, that was about two weeks for a word seen for the first time, with no repeat in the session (1–2 days with the default weights).
  - Those weights were fitted on Anki reviews where new cards also got same-day learning-step repeats (Anki's default steps are 1 and 10 minutes).
- **Decision:**
  - A new card's first Hard or Good brings it back in 10 minutes (`Fsrs.LearningStepMinutes`), with its memory already started from that grade. The same-day review after it uses FSRS's short-term formula and schedules days.
  - A new card's first Easy still schedules days. Again is 10 minutes as before.
  - One step, not Anki's two: a new word is seen at least twice in its first session either way, because a first Again also brings it back in 10 minutes.
- **Consequences:**
  - About one extra review per new word (at most the daily new limit per day). In exchange, a new word's first day interval rests on a same-day recall.
  - When nothing else is left, learn-ahead (FR-R9, 20 minutes, as Anki's default) serves the repeat early, possibly right away. That matches Anki, and a session can always be finished.
  - New-card hints read "10 min / 10 min / 10 min / N d".
  - The repeat is an interval-0 card, so it is served before new words like any Again repeat (FR-R4).
- **Links:** spec §5.2–5.3; `Core/Srs/Fsrs.cs`.

## ADR-0015 — Improve existing words with AI
- **Status:** Accepted (2026-11-29).
- **Context:**
  - About 940 words came from Anki thin and messy:
    - no IPA, no example, and only the primary language's translation;
    - often no `en`/`et`/`at`;
    - sometimes IPA or the example inside the term, or Ukrainian in the English field;
    - sometimes mixed-up meanings (`sund`).
  - The owner wanted each word to read like a Translate card: the article, all main meanings,
    examples and the pronunciation.
  - Look up already worked on the edit form, but it fell short:
    - it sent only the raw term and ignored the existing translations, so it couldn't tell which
      word a card meant;
    - it returned one card;
    - it overwrote every field without showing what was there.
- **Decision:**
  - **Improve with AI** on the edit form (FR-W8). The form's content goes to Haiku, which returns
    the word's own entry plus one card per further citation form the old card mixed in. The user
    reviews it against "Was:" hints and saves.
    - The word keeps its id, progress and tags.
    - A split-off word is added on an explicit tap and inherits the tags.
  - **Needs improving filter plus a queue** (FR-D1, FR-D9): Improve on its own, then Save & next
    or Skip. The study card opens the same form with Improve running (FR-R5).
  - **Pronunciation:** the IPA comes from Improve. Audio is the browser's own speech synthesis,
    hidden without a voice for the language (FR-D10).
  - **Prompt rules found by testing on real imported words:**
    - only the term's form may change;
    - a more common alternative goes into the note, never into the term;
    - the note never talks about the flashcard;
    - most cards need exactly one entry.
- **Consequences:**
  - One Haiku call per improved word (median about 3 s, about 10 s for a two-card answer). It
    shares the per-user lookup rate limit.
  - A card whose meanings point at one word stays one card. For example "sound, food, well" stays
    the adjective `sund`, with the noun named in the note. Only a card that really mixes words
    (such as "healthy; strait") is split.
  - Haiku can invent an extra entry, and once suggested "en gift = marriage". Extra cards are only
    saved by a tap, after the user has read them.
  - Speech quality and availability depend on the device. Desktop Windows often has no Danish
    voice, so the button stays hidden there.
  - Not done:
    - bulk improve without review;
    - server-side text-to-speech;
    - treating markup-only translations (`<br>`) as missing.
- **Links:** spec FR-W8, FR-D1, FR-D9, FR-D10, FR-R5; `docs/decisions/word-improve.md`;
  `Infrastructure/Lookup/ClaudeLookupProvider.cs`, `Core/WordImprover.cs`,
  `Api/Controllers/LookupController.cs`, `features/words/word-form.component.ts`,
  `core/speech.service.ts`.

## ADR-0016 — Sibling rule: a word's directions don't share a session day
- **Status:** Accepted (2026-11-29). Extends the card order of ADR-0013 (spec §5.6).
- **Context:**
  - Each direction ranked its cards with the same rules. New words came newest first in both, so
    with a daily limit of 20 the Danish → English and English → Danish sessions introduced the same
    20 words in the same order.
  - Due reviews came highest recall first in both, and a word's two directions have similar memory.
    On the imported Anki data, 4 of each direction's top 20 due cards were the same words (39 of the
    top 100). A word added and studied on the site starts both directions the same day with the
    same grades, so the two stay in step.
  - Studying one direction right after the other gives the answer away. FSRS then learns from an
    inflated recall.
- **Decision:**
  - New words and due reviews are picked first among words not reviewed today (UTC day,
    `SrsState.LastReviewed`) in another direction. The others follow, before learn-ahead.
  - Deprioritise, don't hide (Anki's "bury" hides siblings until tomorrow). The dashboard counts and
    `remaining` need no change, and a session never ends with due cards left.
  - The UTC day, as for the daily new limit and the reviewed-today counter.
  - In-session repeats, Study again and learn-ahead are exempt: they are time-sensitive.
- **Consequences:**
  - With a backlog larger than a session, the held-back words never reach the front that day, so
    the two directions don't overlap at all. Only when the queue runs dry do they come, at the end.
  - A word added today is studied today in the first direction opened, and in the other one on a
    later day. The two directions drift apart, so they stop falling due on the same day.
  - Rejected: shuffling or jittering the order lowers the overlap only by chance, weakens
    highest-recall-first and makes `next` change on a refresh. A per-direction tie-break acts only
    on exact ties, which almost never happen.
  - One extra query per `next` (the words reviewed today the other way: at most a day's reviews).
  - A session that crosses 00:00 UTC (01:00–02:00 in Denmark) starts a new day, so a word reviewed
    just before it can come up the other way just after. A rolling window would avoid that, at
    the cost of a second notion of "today".
- **Links:** spec FR-R4, §5.6; `Api/Controllers/StudyController.cs`.

## ADR-0017 — One SRS score per skill; In context (fill the gap)
- **Status:** Accepted (2026-12-08). Replaces the plan in spec §10 for one `Exercise` value per
  game (word assembler, crossword).
- **Context:**
  - The app trained two skills per word, recognising and producing the citation form. Nothing
    trained using a word in a sentence: gender, definite forms, plurals, tenses, agreement.
  - The plan was one exercise type, and one SRS score, per game. Several games testing the same
    memory would multiply the daily reviews and count one memory as several things to learn.
  - From the literature (design record): the number of retrievals matters more than the exercise's
    variety; recall beats recognition for learning how a word is written; typed recall is about as
    good for memory as silent recall, so typing earns its place through objective checking;
    sentence work while first learning a word can hurt memory for its form.
- **Decision:**
  - **One `ExerciseType` per skill** (Recognise, Produce, In context, later By ear). A game is a
    way to show a skill's card, never a score of its own. The crossword is dropped.
  - **In context:** a learning-language sentence with a gap, plus its translation (the
    Duolingo-style cue the owner chose over showing the citation form). The user types the word
    in the right form, and **the app grades** it: Good or Again, known forms are checked before a
    one-letter slip, Hint means Again, and Count as correct overrides a miss. Its own FSRS state
    per word.
  - **Only for words stable in Produce** (≥ 7 days), within the shared daily new limit.
  - **Sentences are AI-written ahead, never while serving a card,** by their own model:
    **`claude-opus-5-5` at `medium` effort** (`Anthropic:SentenceModel` / `SentenceEffort`).
    - **The gate:** real proof-of-concept words, judged by reading.
      - **Haiku at `low`** made several wrong forms and agreements ("undertekstene", "Det røde
        hindbæret", "Døren er malet blåt"), and `medium` gave no clear gain.
      - **Opus at `low`** made two agreement errors in ~235 sentences ("et lyst blåt farve", "en
        berømte skuespiller").
      - **Opus at `medium`** made none in the same ~235.
      - **Opus at `high`** was tried on the first set only and was no better than `medium`.
    - **The cost:** about $0.01 per word, against $0.006 at `low` and $0.0004 on Haiku. The
      sentences are written once per word, and learners take them as correct.
    - **Prepare** makes at most one call per run, paced per user. An unusable answer costs
      attempts (three ⇒ `Unsuitable`); an outage costs none. Up to 3 sentences per word, rotated.
  - **Edits** to the term (ignoring the article), gender or part of speech throw sentences away,
    and progress is kept. Row locks close the race with preparation.
- **Consequences:**
  - A third queue per word, so more daily reviews. It is limited by the stability gate and the
    daily limit, and started by hand from the dashboard.
  - A forgotten word lapses in both Produce and In context: the cost of the translation-only cue.
  - **Wrong Danish can still be learned as correct.** On Opus at `medium` the gate found no
    grammar errors, but about 1 sentence in 100–150 was unidiomatic, and the gate is small. A form
    missing from a word's list passes as a slip. Bad sentence removes a sentence in one tap.
  - **About $10, once, for a dictionary of ~1,000 words,** plus rewrites after edits or Bad sentence.
  - No server-side refusal fallback: a refusal counts as an unusable answer (attempts, then
    `Unsuitable`). For vocabulary sentences that is rare, and it costs one word its In context card.
  - Without an AI key, In context is offered only to users who already have cards.
  - In context reviews enter `ReviewLog`. A weights re-fit should use the Recognise/Produce rows,
    or fit In context on its own.
- **Links:** spec §3.9, FR-R2, §5.6, §6; design record `fill-the-gap.md`;
  `Api/Services/ContextSentenceService.cs`, `Core/ContextSentenceShaper.cs`,
  `frontend/src/app/features/study/context-study.component.ts`.

## ADR-0018 — Several learning languages per account (courses)
- **Status:** Accepted (2026-12-09). Supersedes "1 learning language + N known languages" in
  ADR-0001 (`CLAUDE.md` decision #2).
- **Context:**
  - One account learned one language. Words already carried their language (`Word.LanguageCode`),
    so switching the learning language in Settings hid one dictionary and showed another.
  - Known languages were per user, though. Learning Danish from English and Ukrainian and English
    from Ukrainian meant re-editing them on every switch.
  - A second account would work without code. But the phone PWA holds one session, there would be
    no shared view, and words could never move between accounts.
- **Decision:**
  - **A `Course` per learning language:** known languages, a daily new-word limit and an order.
    The first course is the **primary**. Desired retention, maximum interval and FSRS weights stay
    per user: they describe one memory.
  - **The client names the course in every request** (`X-Learning-Language`), and a request
    without it gets the primary. This was chosen over an "active course" stored on the server.
    Token clients keep writing to the primary without a change, and devices and tabs never switch
    each other.
  - An unknown code is a 400 (ProblemDetails `type` `unknown-course`), never an implicit course.
  - **Operations on one existing word use the word's own course;** a removed course's words are
    hidden (404).
  - **No mixed sessions:** a Ukrainian prompt in Produce would not say which language to answer in.
  - **The primary goal is a hint, never a block:**
    - the primary comes first on the home page and is the default course;
    - a secondary course starts at 5 new words a day;
    - the dashboard of a secondary course names the primary's due cards.
  - **Tags stay shared;** their list and counts are per course.
  - **English cards:** "to" on every verb and bare nouns (`record` ≠ `to record`), British IPA
    and voice, an empty gender for languages without grammatical gender, and Ukrainian
    translations only (no English definitions).
- **Consequences:**
  - About 40 reads of the learning language now go through `CourseService`. The old
    `UserSettings` columns stay one release as shadow properties with database defaults, so a
    rollback still finds them. A follow-up release drops them.
  - Two courses mean up to six study queues a day. The per-course limit and the hint are the only
    levers.
  - A shared link opens in the device's course unless it carries `?lang=xx`. A `?lang=` link to
    the page already open is ignored.
  - Haiku's Ukrainian meanings for less common English words are sometimes loose. Improve fixes
    a card.
  - The In context slip rule still accepts one-letter near misses (`adopt` for `adapt`).
- **Links:** spec FR-S1–S10, FR-W2, §4.1, §6, §7; design record `multi-language.md`;
  `Api/Services/CourseService.cs`, `Api/Controllers/CoursesController.cs`,
  `frontend/src/app/core/course.service.ts`, `frontend/src/app/core/course.interceptor.ts`.

## ADR-0019 — Default FSRS weights for everyone; every card recalculated
- **Status:** Accepted (2026-12-09). Supersedes the per-user weights in ADR-0013 and the plan in
  `docs/decisions/fsrs.md` to paste weights fitted to the user's history.
- **Context:**
  - FSRS weights only come from running Anki's optimizer on one person's review history, so no
    other user would ever paste a set.
  - A set fitted to one user's Anki history (recognition reviews of mostly known words) gave
    months-long intervals after a new word's second correct review. The py-fsrs defaults give
    3 days, 14 days, then 57 days for a word answered Good each time (90% retention).
  - The site trains harder skills than such a history shows: Produce, In context, new words, and a
    second language.
  - Cards already studied under FSRS kept the memory the old weights gave them. The ADR-0013
    setup only touches cards not studied yet, so changing the weights alone would have left the
    long intervals in place.
- **Decision:**
  - **One hardcoded set:** py-fsrs 6.3.3's defaults (`Fsrs.DefaultWeights`) for every user. The
    per-user field, its API field and the Settings box are removed. Desired retention and the
    maximum interval stay per user. The `FsrsWeights` column stays one release as an unread
    shadow property for a rollback.
  - **Every card recalculated once, from its whole history:** a `WeightsVersion` per user
    (`Fsrs.WeightsVersion` = 1).
    - While a user's version is behind, the after-startup run recalculates all their cards, then
      sets it.
    - A card studied on the site starts from the memory setup gives it (SM-2 snapshot + Anki
      history), then replays every later review and Study again in time order, each as its button
      computed it, fuzz seed included, with today's retention and interval cap.
    - So it is scheduled as its last review would have scheduled it with the new weights. A
      card graded under the same weights, retention and cap comes out exactly as it was.
    - The owner chose this over keeping the existing schedules, over dropping the Anki history,
      and over starting every word anew.
  - **A future change of weights** is the same mechanism: edit the constant and bump the version.
  - A changed card gets a `Setup` log row, written after its site reviews, so it is never read as
    a setup starting point. A new kind was avoided so that the previous image can still read the
    log after a rollback.
- **Consequences:**
  - Shorter intervals for the owner, so more reviews a day until the cards earn longer ones again.
    Desired retention stays the lever for the workload.
  - The default weights describe an average learner. If the review log later shows recall clearly
    away from the target, re-fitting on the site's own log and bumping the version is the way back.
  - The fitted weights are no longer used anywhere. The note keeping them out of the repo becomes
    moot.
- **Links:** spec FR-S8, §5.1, §5.4; `Core/Srs/Fsrs.cs` (`DefaultWeights`, `WeightsVersion`),
  `Api/Services/FsrsInitializer.cs` (`RecalculateAllAsync`), `Api/Services/FsrsSetupOnStartup.cs`.
