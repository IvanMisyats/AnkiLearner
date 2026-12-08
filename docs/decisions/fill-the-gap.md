# Fill the gap ("In context") — design record

> The plan of the `feature/fill-the-gap` branch. It is written first, kept current while building,
> and kept afterwards as the record of the design decisions, phases and review deviations.

## Progress

- [x] Plan, reviewed by Fable; owner's decisions taken (2026-12-08)
- [x] Phase 1: sentence generation (backend) + real-API gate (see Deviations)
- [x] Phase 2: the In context study track (backend)
- [x] Phase 3: study screen and dashboard (frontend). The keyboard check on a real phone moved to
  the post-deploy verification: no device here.
- [x] Phase 4: docs (spec §3.9 and others, ADR-0017, README, CLAUDE.md, this record, `fsrs.md` note)
- [x] Verification, local (2026-12-08):
  - **Full suites green:** backend 450, frontend 161; the production build is clean.
  - **11/11 end-to-end checks pass** in headless Chrome at 390 px, against the local API,
    Postgres and the real Haiku. The speech voice was stubbed.
    - The dashboard's In context card prepared 4 words in 9 s.
    - The gap hides the answer and the translation shows.
    - The input is focused, and Enter checks, then goes on with focus kept.
    - The sentence is read aloud.
    - Sentences rotate.
    - A wrong form gets "Count as correct".
    - A hinted answer grades Again.
    - Bad sentence moves on to another sentence.
  - **Found and fixed:** "Count as correct" showed after "I don't know" (nothing typed); it is now
    hidden then.
- [ ] Verification after deploy, on the phone:
  - Does the keyboard stay open from card to card, with Enter checking and then going on?
  - Is there a Danish voice for auto-play?
  - How does a first real session over the stable words read?

### Deviations from the plan

- **Phase 1 gate (2026-12-08), 52 real proof-of-concept words through Haiku 5.5:**
  - **Words in the set:**
    - nouns, verbs and adjectives;
    - adverbs and prepositions;
    - phrases;
    - sentences and word parts used as terms;
    - messy imported terms (IPA, `<br>`, listed forms, Cyrillic gloss).

    Each sentence was judged for grammar, naturalness, the form, the cue and `forms`.
  - **First prompt, `low` effort.** About 5 of 140 sentences were wrong:
    - wrong forms: `Undertekstene` for `underteksterne`, `billigst tøj` for `det billigste tøj`;
    - a missing verb: "at det populært";
    - plurals forced on abstract nouns ("mange begyndelser");
    - a word part drifting to another word (`lyse-` → "to shine").

    One 4-adjective batch also hit `MaxTokens` 4096.
  - **The prompt was tightened:**
    - only common forms, never a forced rare one;
    - never a different word that looks alike;
    - word parts are unsuitable;
    - more Danish examples of `forms` (`største`, the passive);
    - "check every sentence before you answer".
  - **Second run, judged by reading** (only one form was checked against a dictionary):
    - **`low`:** one wrong form, `hindbæret`. The dictionary form is `hindbærret`, plural
      `hindbærrene` ([Wiktionary](https://en.wiktionary.org/wiki/hindb%C3%A6r)); all three runs
      got this word wrong. A few sentences were unidiomatic ("et eget hus", "Det er endnu koldt").
    - **`medium`:** no clear gain. It made other errors (`Baderne`, `hindbærene`, "tage med
      paraplyen"), and it was slower. That is one run each, at a few errors per 140 sentences.
    - **Expect about one wrong or unidiomatic sentence in 30–50.** Bad sentence is the remedy.
  - **`forms` is not complete.** Passive and genitive forms were mostly missing in the second run
    (`prøves`, `barnets`), and the prompt edit that added a passive example was not run again.
    A wrong form missing from the list, if typed, passes as "Almost" when it is one letter off.
  - **Decision then: Haiku at the configured `low` effort.** Superseded the same day, see below.
- **Opus at low effort (2026-12-08, the owner's request).** The same 52 words and the final prompt
  were run on `claude-haiku-5-5` and `claude-opus-5-5`, both at `low`, with token usage read.
  The runs were judged by reading.

  | | Haiku 5.5 low | Opus 5.5 low |
  |---|---|---|
  | Wrong forms or agreement | `undertekstene`, "Det røde hindbæret", "Døren er malet blåt", `baderne` (forms) | "et lyst blåt farve" |
  | Unidiomatic | "et eget rum", forced plurals | one tense slip |
  | Verbs with the passive in `forms` | 7 of 10 | 9 of 10, plus imperatives |
  | Output tokens (52 words) | 35,821 (it thinks longer) | 12,741 |
  | Latency per 4-word call | 6–17 s | 4–11 s |
  | Cost (52 words) | $0.02 | $0.33, so ~$0.006 per word |

  **Decision: Opus 5.5 for the sentences only.** Its own settings are `Anthropic:SentenceModel` /
  `SentenceEffort`; lookup, Translate and Improve stay on Haiku. A server-side refusal fallback
  was not added: a refusal already counts as an unusable answer.
- **Opus effort (2026-12-08, the owner's request: "test higher efforts").**
  - **Runs:**
    - **Set 1** (the 52 words) at `medium` and `high`.
    - **Set 2:** 32 other real words (seed 11, sentence-like terms left out) at `low` and
      `medium`.

    Same prompt, judged by reading.

  | Opus 5.5 | Grammar errors | Unidiomatic | Cost per word | Per 4-word call |
  |---|---|---|---|---|
  | `low` (sets 1 + 2, ~235 sentences) | 2: "et lyst blåt farve", "en berømte skuespiller" | 1–2 (a tense slip) | ~$0.006 | 4–11 s |
  | `medium` (sets 1 + 2, ~235 sentences) | 0 | 1: "er gået … for en time siden" | ~$0.010 | 8–20 s |
  | `high` (set 1, ~140 sentences) | 0 | 1: "husket at have taget" | ~$0.011 | 8–22 s |

  **Decision: `medium`.**
  - Both of `low`'s errors are agreement errors, exactly what the exercise teaches.
  - `high` gave nothing over `medium` for a little more time and money.
  - About $10, once, for a dictionary of ~1,000 words.
  - The judging is one reader's, on one run per setting, so these are small numbers. Bad
    sentence stays the remedy.
  - **Latency:** 6–22 s per 4-word call; the first call also compiles the schema. This call
    therefore gets its own ceilings, `ContextMaxTokens` 8192 and `ContextTimeoutSeconds` 60.
    Nobody waits on it.
  - **The shaper did its job.** It dropped the model's broken and split-gap sentences: "rejst os,
    men ikke sig", "stod de på ski", "går han agurk".
- **Phase 1 review fixes:**
  - **`ContextPrepareGate` replaces the plain per-user lock.** AI calls are now at least 10 s
    apart, and a failed call pauses the user's preparation for 10 minutes. Without the pause, an AI
    outage would spend three attempts on every word and mark the dictionary unsuitable. The spacing
    also caps what a client calling prepare in a loop can spend.
  - **The edit race is closed with a row lock.**
    - Prepare re-reads and saves its words inside a transaction, under `SELECT … FOR UPDATE`
      scoped by user.
    - `WordsController.Update` clears sentences with `ExecuteDelete`/`ExecuteUpdate` *after* its
      save, in the save's transaction. A save that waited on prepare's lock therefore also clears
      what prepare just wrote.
  - **`ContextSource` compares gender and part of speech ignoring case,** so Improve's "Noun" →
    "noun" keeps the sentences.
  - **The meanings stay out of `ContextSource`:** a corrected translation keeps the sentences
    (accepted limit; Bad sentence covers a sentence that no longer fits).
- **Phase 2 review fixes:**
  - **Only an unusable answer costs the words an attempt.** The provider now throws
    `ProviderAnswerException`, a subclass of `InvalidOperationException`, for an answer that is
    truncated, refused, malformed or empty. An outage, a timeout or a bad key only pauses
    preparation. A day-long outage therefore marks no word unsuitable.
  - **Bad sentence uses plain SQL statements under the word's row lock.** Two deletes of a word's
    last sentences take turns, so a word can't stay Ready with no sentence. A double tap gets a
    404, not a 500.
  - **`LastShownAt` is written after the grade's save, as a statement of its own.** A sentence
    deleted meanwhile can't turn the grade into a 409.
  - **Grading starts an In context card only where `next` would serve one,** meaning the word is
    still stable in Produce.
  - **The test host has no AI by default.** The `ApiFactory` replaces the provider, so a key in
    the machine's user secrets can't change the results (In context appears only with an AI) or
    reach the real API.
- **Phase 3 review fixes:**
  - **A word given up on loses its In context card.** The state is removed and a `Reset` row is
    logged, like a reset; the history stays. Without this, a word made unsuitable after an edit
    (for example, its term edited into a sentence) would keep a card that was never served again.
  - **`next` heals a Ready word with no sentence left.** It sends the word back to `None` and picks
    again, at most twice, instead of reporting "all done" while cards remain.
  - **The study screen moves on when a grade or Bad sentence returns 400 or 404.** The card
    changed meanwhile, for example its word was edited on another device. Answering that card can
    never work again, so the screen fetches the next one.
  - **The grade buttons were not extracted into a shared component.** Once the app grades, this
    screen needs only Next and Count as correct.
- **Final review fixes** (after the end-to-end run):
  - **Enter on an empty box does nothing.** Before, it graded Again, so a double Enter could fail
    the next card; giving up is the "I don't know" button.
  - **Count as correct** is offered only for a typed answer judged wrong or a wrong form, not
    after Hint.
  - **An unusable AI answer keeps the normal call spacing;** only an outage pauses preparation
    for 10 minutes. The word attempts already bound the cost.
  - **`next` rejects an unknown exercise with 400.** When it sends a word back for new sentences,
    it also resets attempts and forms, like the other two paths.
  - **The screen:**
    - letters typed while the next card loads are kept;
    - a Bad sentence whose reload fails no longer says the delete failed.

## Problem

The app trains two skills per word, **Recognise** (word → meaning) and **Produce** (meaning →
word). Both are reveal-and-self-grade flashcards on the citation form ("en aftale", "at gå").
Nothing trains **using** the word: recalling it from a sentence's meaning and putting it in the form
the sentence needs. That means gender and definiteness ("aftalen"), plurals ("aftaler", "børn"),
tenses, strong verbs included ("gik"), and adjective agreement ("stort"). Reading and writing at an
intermediate level depend on this. Most imported words also have no example sentence, and the ones
that do have only one.

**Goal: a typed fill-the-gap exercise in the Duolingo style.**
1. A sentence in the learning language has one gap, with its translation underneath.
2. The user types the missing word in the right form.
3. The app checks the answer and grades it.
4. FSRS schedules it as a separate skill score, **In context**, next to Recognise and Produce.

**Non-goals:**
- listening ("By ear", in `BACKLOG.md`);
- typed answers for Produce (`BACKLOG.md`);
- crossword (skipped);
- word-order exercises;
- gamification.

## Decisions (owner, 2026-12-08)

1. **One score per skill.** Games are formats, not scores. In context is its own FSRS track
   (`ExerciseType.InContext`).
2. **The cue is the sentence's translation only (Duolingo style).** The user recalls the word *and*
   its form.
   - A forgotten word lapses in both Produce and In context: an accepted cost.
   - **Hint** shows the citation form, after which the card counts as a miss.
   - Uninflected words (prepositions, adverbs, phrases) take part too.
3. **The app grades:** Good or Again, with one override, **Count as correct**.
4. **New-card intake shares `DailyNewLimit`** (per exercise, like the other directions). No new
   setting.
5. **Model: Haiku**, the configured `Anthropic:Model`. The gate tests whether it is good enough,
   raising the effort for this call only if needed.
6. **The sentence plays aloud after the check**, with a mute toggle remembered on the device.

## Research basis

**V** = verified by searching the literature while planning. **J** = our judgement.

| Finding | Source | | What it decides here |
|---|---|---|---|
| Recalling beats re-reading. Silent recall about matches typed recall for memory; a meta-analysis found only a tiny edge for overt answers | Smith, Roediger & Karpicke 2013 | V | Typing earns its place through objective checking of the form. That the app should therefore grade is judgement (J) |
| The number of retrievals matters more than how "deep" an exercise is; three fill-in-the-blank exercises beat one sentence-writing exercise | Folse 2006 | V | Fill the gap is a good format. Keep each card fast: one input, one tap to go on |
| Recall formats beat recognition (multiple choice) for learning how words are written | IRAL 2015 (doi 10.1515/iral-2015-0022) | V | Typed gap, not multiple choice |
| Writing sentences while first learning a word hurt memory for its form (small lab studies) | Barcroft 2004 | V (sentence writing) / J (applied here) | A word enters In context only once Produce is stable (≥ 7 days) |
| Varied contexts: the evidence is mixed. They can disrupt the earliest learning and help later generalisation | secondary reviews citing Johns et al. 2016, Pagán & Nation 2019; Psychon. Bull. Rev. 2023 | V (mixed) | Up to 3 sentences per word, rotated, only for already-learned words |
| Saying words aloud is remembered better than silent reading (production effect); not tested on second-language vocabulary | MacLeod et al. 2010 | V (general) / J (L2) | After the check the sentence plays aloud, with a "say it aloud" nudge |
| A one-letter slip on a phone keyboard is motor noise, not forgetting | — | J | "Almost" counts as correct, with the difference shown |
| A hint that reveals the word means the main recall failed | — | J | Hint → Again |

## The exercise, step by step

1. **The card:**

   > Vi overholdt ______ til sidst.
   > *We kept the agreement in the end.*

2. **Answering.** The user types `aftalen` and presses **Check** (Enter). Two other buttons:
   - **Hint** shows the citation form ("en aftale"), and the card will count as a miss;
   - **I don't know** checks an empty answer.
3. **The app grades:**
   - **Correct:** a big **Next · 12 d** button, graded Good.
   - **Almost (one slip):** the difference is shown, then the same Next, also Good.
   - **Right word, wrong form**, e.g. `aftaler`: shows "aftalen, not aftaler", then **Next · 10
     min**, graded Again.
   - **Not quite, empty, or after Hint:** the same, graded Again.

   A small **Count as correct** link on a miss grades Good, for when the user's answer also fits.
4. **After the check** the card shows:
   - the full sentence with the answer highlighted;
   - the citation form and the form used ("en aftale · definite singular");
   - the translation.

   The sentence plays aloud on its own, with a replay button, a mute toggle and a "say it aloud"
   nudge. A **Bad sentence** link deletes a wrong or unnatural sentence.
5. **Keys:** Enter checks, then Enter goes on.

## Design

### Data model

- **`ExerciseType.InContext`.** Enums are stored as strings (max 30), so the `SrsState` and
  `ReviewLog` columns need no migration. The comment on the enum becomes "one value per **skill**;
  games are formats, not scores".
- **`Word` gets three columns:**
  - **`ContextStatus`** (string enum) is one of:
    - `None`: needs generation;
    - `Ready`: has at least one sentence;
    - `Unsuitable`: the term is a whole sentence or not a real word, or generation failed 3 times.
  - **`ContextAttempts`** (int).
  - **`ContextForms`** (text[]): every form of the word, for the wrong-form check.
- **New table `ContextSentence`:** `Id`, `WordId` (FK, cascade delete), `Sentence`, `Answer`,
  `GapStart`, `Accepted` (text[]), `Form`, `Translation`, `LastShownAt?` and `CreatedAt`. All of
  it is plain text, bound with interpolation and never `innerHTML`.
- **Invalidation.** These changes delete the word's sentences, clear `ContextForms`, and set
  `None` with 0 attempts:
  - the **core term** changes (`TermNormalizer.MatchKey`, which ignores the article and
    infinitive marker, so Improve turning "aftale" into "en aftale" keeps the sentences);
  - the gender or part of speech changes.

  `WordsController.Update` handles this; Improve's save and the inline correction use the same
  PUT. Progress is kept.
- **Bad sentence deletes one sentence.** The last one sends the word back to `None`, so it is
  generated again.

### Sentence generation (AI) — never on the serve path

- **Provider method:** `IWordLookupProvider.GenerateContextSentencesAsync(words, targetLanguage,
  translationLanguage, ct)`. It shares the client, model, timeout and retry with Lookup, Improve
  and Translate, and has its own prompt and JSON schema. Its effort may be raised, depending on the
  gate.
- **Input per word:**
  - a key;
  - the **plain-text** term;
  - part of speech and gender;
  - the meanings (plain text, truncated).

  The translation language is the user's first known language.
- **Output per word:**
  - `suitable`;
  - `forms[]`;
  - up to **3 sentences**, each with `sentence`, `answer`, `accepted[]`, `form` (a label in
    English, such as "past tense") and `translation`.
- **Prompt rules.** The prompt is language-generic, with Danish examples only when the target is
  Danish.
  - Natural, everyday, modern sentences at an intermediate level, of about 6–14 words, using the
    word in the meaning given.
  - **The answer is the word as it stands in the sentence:**
    - one word, or for a multi-word expression the words that stand together (at most 4);
    - never an article that isn't part of the expression;
    - for a split particle verb, the verb only, with the particle left visible.
  - **When the word inflects, the sentences use different forms,** preferring forms other than the
    citation form.
  - **The translation plus the sentence must let a learner work out both the word and its form.**
    Other answers that fit equally well go in `accepted`.
  - `forms[]` lists every inflected form of the word.
  - `suitable: false` when the term is a whole sentence or not a real word or expression.
- **Shaping** (`ContextSentenceShaper` in Core, pure and unit-tested; the model output is
  untrusted):
  - Strip tags, trim, and clamp the field lengths.
  - The answer must occur **exactly once, as whole words**, in the sentence (case-insensitive).
    Otherwise the sentence is dropped.
  - Store `GapStart`.
  - Drop the answer from `accepted` and remove duplicates.
  - Keep at most 3 sentences per word.
  - **`ContextForms` always includes the term itself, with and without its article or infinitive
    marker.** Otherwise typing `aftale` for `aftalen`, one edit away, would pass as a slip.
- **`ContextSentenceService.PrepareAsync(userId)`** is the only caller.
  1. **Candidates**, in this order:
     1. words with an In context state whose status is `None` (their sentences were invalidated);
     2. eligible new words with `None`, newest first, while fewer than **min(today's remaining
        new allowance, 10)** eligible new words are `Ready`.
  2. **At most one AI call per run:** up to 4 candidates that have never failed, or else a single
     candidate that has failed before.
  3. **Results:**
     - `Ready` or `Unsuitable`, as answered.
     - A word the model omits, or with no valid sentence, gets an attempt.
     - When the whole call fails, each word in it gets an attempt.
     - At 3 attempts a word becomes `Unsuitable`.
  4. **Race check:** before saving, each word's match key, gender and part of speech are compared
     with what was sent. A word edited meanwhile is left alone.
  5. **One run per user at a time:** an in-memory per-user lock. A second call returns at once.
     That is enough, because the API is a single instance.

### Study API

- **Eligibility for a new In context card.** All of these must hold:
  - `ContextStatus = Ready`;
  - no In context state yet;
  - **Produce is stable:** the word's `KnownToTarget` state has `Stability ≥ 7`, or `IntervalDays
    ≥ 7` while an older SM-2-era state has no FSRS memory yet.
- **Due and learn-ahead In context cards** must also be `Ready`. A card whose sentences were
  invalidated is hidden until prepare refills it.

  `NewWords`, `DueStates` and `LearnAheadStates` get these filters for `InContext`, so **counts,
  `remaining` and `next` agree**.
- **`GET /api/study/next?exercise=InContext`** never calls the AI.
  - **Order:** the existing selection, unchanged, sibling rule included.
  - **Sentence:** the least recently shown, never-shown ones first. The 10-minute repeat therefore
    usually gets a different sentence.
- **`POST /api/study/in-context/prepare`** runs `PrepareAsync` and returns 204. It does nothing
  without an API key.
  - **The dashboard** fires it on load and refreshes the In context counts when it returns,
    without blocking anything.
  - **The study screen** fires it, without waiting, after each card.
- **`POST /api/study/grade`** takes an optional `sentenceId`. For InContext it sets that sentence's
  `LastShownAt`, when the sentence belongs to the word.
- **`DELETE /api/study/in-context/sentences/{id}`** is **Bad sentence**. The card is not graded.
- **The card DTO** gets an optional `context`: `{ sentenceId, before, after, answer, accepted,
  forms, form, translation }`. The server splits `before` and `after` at `GapStart`.
- **Counts** include InContext when the provider is available or the user already has In context
  states.
- **Existing paths that iterate every `ExerciseType`:**
  - **`Counts`** uses a fixed array, so InContext is added there.
  - **`BuildCard`** gets an InContext branch.
  - **Relearn** touches InContext **only when a state exists**.
  - **Reset** deletes every state, InContext included. The sentences stay.
  - **Import** and `FsrsInitializer` are unaffected.

### Checking the answer

`checkAnswer(typed, context)` is a pure TypeScript function with a spec.

- **Normalising:** Unicode NFC, trim, lowercase, collapse spaces, and strip surrounding punctuation.
- **The results, in order:**

  | Result | Rule | Grade |
  |---|---|---|
  | Correct | equals `answer` or an `accepted` form | Good (Again after Hint) |
  | Wrong form | equals another entry of `forms` | Again |
  | Almost | not a known form, one edit (Damerau–Levenshtein) from the answer, answer of 4+ letters | Good (Again after Hint), with the difference shown |
  | Not quite | anything else, empty included | Again |

  Most Danish inflections are one letter apart ("aftalen"/"aftaler"). That is why the known forms
  are checked **before** "Almost": otherwise a wrong form would pass as a slip.
- **Count as correct** on a miss grades Good.

### Frontend

- **`ContextStudyComponent`** at `/study/InContext`, declared before the `study/:exercise` route.
  - **Two states:** answering and checked.
  - **One input,** kept mounted and focused across cards so the phone keyboard stays up.
  - The input has `autocomplete`, `autocorrect`, `autocapitalize` and `spellcheck` off, and `lang`
    set to the learning language.
  - **Speaker:** `SpeechService`; the mute toggle is kept in `localStorage`, wrapped in try/catch.
- **`answer-check.ts`:** `checkAnswer` and its spec.
- **The dashboard** gets a third card, "In context":
  - shown when the counts include it;
  - shows "Preparing sentences…" while its prepare call runs.
- **`api.types.ts`/`api.services.ts`:** the enum value, `context`, `sentenceId` on grade,
  `prepareContext` and `deleteSentence`.

### FSRS weights

In context reviews enter `ReviewLog` next to the other directions. When the weights are re-fitted,
use only the Recognise and Produce rows, or fit In context on its own once it has enough history.
A note goes into `docs/decisions/fsrs.md`.

## Phases and review depth

| Phase | Scope | Review |
|---|---|---|
| 1 | Word columns, `ContextSentence` and migration; provider method, prompt, schema and parsing; shaper; eligibility query; `PrepareAsync` and the prepare endpoint; invalidation in `Update`; unit and integration tests (fake provider) | **Deep**: untrusted model output, a background state machine. **Gate:** the real API (below) |
| 2 | Enum value; filters in `NewWords`/`DueStates`/`LearnAheadStates`; counts, next, grade and delete; Relearn change; card DTO; integration tests | **Deep** on selection: counts, `remaining` and `next` must agree |
| 3 | The study screen, `checkAnswer` and spec, dashboard card, API types | One review |
| 4 | Spec (FR-R, §4, §5.6, §6, rewrite §10 per skill), ADR-0017, README, CLAUDE.md, decisions README table, `fsrs.md` note | Docs only |

Each phase leaves the build green: Phase 1 adds a table, a service and an endpoint nothing calls
yet, Phase 2 adds study endpoints the UI doesn't call yet, and Phase 3 only adds UI.

**Phase 1 gate (real API, Haiku).** About 30 real words from the proof-of-concept dictionary are
run through the provider method and the shaper. The words cover:
- en- and et-nouns, irregular plurals, and compounds;
- weak, strong and particle verbs, and s-passive;
- adjectives, adverbs and prepositions;
- fixed phrases, a sentence used as a term, and a messy imported term.

The owner cannot proofread Danish, so a stronger model judges every sentence:
- grammar and naturalness;
- whether the answer is correct, and whether the translation plus the sentence pin down the word
  and its form;
- **whether `forms` is complete**, because a missing form silently turns a wrong form into a pass.

Haiku runs at `low` effort first, then at `medium` if the result is weak. Also record the latency
per call and the share of words that drop out.

## Pre-mortem

- **Wrong Danish learned as correct.**
  - The judged gate comes first.
  - The effort can be raised for this call.
  - Bad sentence removes a sentence in one tap.
- **Ambiguous gap** (a synonym fits too). The translation narrows it, `accepted` covers forms that
  also fit, and Count as correct is the escape.
- **Wrong form graded as a slip.** Known forms are checked before "Almost".
- **"All done" while words still await generation.** The dashboard runs prepare on load, and the
  study screen keeps topping up. The worst case is a session that ends a few cards early.
- **A word that always fails** becomes `Unsuitable` after 3 attempts, so it never blocks the queue.
- **Double grading on an error.** `next` never calls the AI.
- **Workload.**
  - Only words stable in Produce are eligible.
  - The daily limit applies.
  - The track is started by hand.
  - The learning step stays: on the repeat a new card usually meets a second sentence.
- **An edit during generation:** the save-time check leaves the word alone.
- **Phone keyboard drops between cards:** the single kept-focused input, checked on a phone.
- **Cost:** about one call per 4 words, once per word, plus regeneration after edits or Bad
  sentence.

## Fable review (2026-12-08) — what changed

**Adopted:**
- **Generation is off the serve path.** This fixed five bugs in the first draft:
  - double grading on a 503;
  - a "zero sentences" marker that collided with Bad sentence;
  - stuck due cards;
  - one failing word blocking the queue;
  - counts that disagreed with `next`.
- **An explicit status with attempts.**
- **Known forms are checked before "Almost",** and a slip counts as correct.
- **The app grades.**
- **A Produce-stability gate.**
- **A judged gate.**
- **`sentence` + `answer` from the model,** with the shaper finding the gap.
- **The Danish prompt rules.**
- **The sentence plays after the check.**
- **One kept-focused input.**
- **Simplifications:** no letter buttons, no stored translation language, no waiting on the lock.
- **The FSRS weights note.**

**Overruled by the owner:**
- **Fable's citation-form cue:** the owner chose the Duolingo-style translation cue.
- **A separate low intake:** the owner chose to share `DailyNewLimit`.

**Not adopted:**
- **Skipping the learning step for In context.** It would change the FSRS engine's `Review`
  signature and the interval hints, and the repeat usually shows a second sentence.

## Out of scope

- **By ear** and **typed Produce:** both in `BACKLOG.md`.
- **Crossword:** skipped. The evidence for it is weak, and it is expensive to build for a phone.
- **Word order** (a shuffled sentence): could reuse these sentences later.
- **Gamification:** a separate feature.
- **A per-user level for the sentences:** the prompt says "intermediate".
- **Reusing `Word.Example`:** it is shown on every other direction's answer, so it would be
  memorised.
- **Recording in `ReviewLog` which sentence was shown.**
