# Several learning languages per account ("courses") — design record

> The plan of the `feature/multi-language` branch. It is written first, kept current while
> building, and kept afterwards as the record of the design decisions, phases and review deviations.

## Progress

- [x] Findings from the code (2026-12-09)
- [x] Options and a recommendation (this record)
- [x] Fable's independent design read (2026-12-09): it got the code pointers and the goal, not
  this plan, and reached the same recommendation. Its findings are folded in and marked
  *(Fable)*; where this record departs from it, it says so.
- [x] Owner's decisions taken (2026-12-09): every default in [Open decisions](#open-decisions)
  accepted. The FSRS-weights backlog change is not part of this work.
- [x] Phase 0: `main` deployed before this branch merged (2026-12-09)
- [x] Phase 1: `Course` entity, data migration, course resolver (backend)
- [x] Phase 2: every caller on the resolved course; courses API (backend). Deep review; fixes in
  their own commit (see Deviations)
- [x] Phase 3: language switcher, dashboard per course, Settings (frontend). One review; fixes
  folded in
- [x] Phase 4: English as a learning language: prompt check against the real AI (see Deviations)
- [x] Phase 5: docs (spec, ADR-0018, README, CLAUDE.md, LOCAL_TESTING, this record)
- [x] Verification, local (2026-12-09):
  - **Full suites green:** backend 473, frontend 181; the production build is clean.
  - **20/20 feature checks pass end-to-end** in headless Chrome at 390 px, against the local API
    and Postgres:
    - Home shows "Learn Danish" (1 due · 5 new) and "Learn English" (0 due · 4 new), primary
      first.
    - The toolbar switcher reads DA/EN and reloads the open page in the chosen language.
    - The English dashboard says "1 Danish card due" with Study Danish; the Danish one has no
      hint.
    - The dictionaries are separate, and `?lang=en` switches the tab and is dropped from the URL.
    - An English word's edit form opens in English fields from a Danish tab.
    - An English session serves English cards, and Settings lists Danish (main) and English.
    - Calls without the header, and an API token, write to Danish.
    - Nothing scrolls sideways at 390 px.
  - The only console error was the signed-out `/api/auth/refresh` 401 at startup (existing
    behaviour). On a phone the brand shortens to "AnkiLearn…" to make room for the switcher.
  - **16/16 Settings checks pass end-to-end**, starting from a fresh one-course account:
    - At first there is no switcher and one plain Learn card.
    - **Add a language** → English, explained in Ukrainian, creates the course at 5 a day, and the
      switcher appears.
    - Saving the limit (7) works, and moving English up makes it the main language and back.
    - Home then shows both languages.
    - In English, Translate offers EN/UK, and **Add** saves "persistent" into English with a
      Ukrainian translation and no gender (one Haiku call).
    - **Stop learning English** (confirm dialog) leaves Danish only and removes the switcher.
  - Not run end-to-end: import (covered by `CoursesTests.Import_GoesIntoTheCourseItWasUploadedIn`).
- **Phase 4 review:** the planned code review was replaced by a reading of the prompt diff. Every
  Danish branch produces the same text as before, so the recorded Danish gates still hold. The
  empty-gender rule also changes the prompts for ten other languages without grammatical gender
  (Estonian, Finnish, Hungarian, …), which were not gated.
- **Edit-form guard (after review):** an edited word whose course is missing from the tab's list
  (added on another device) reloads the list first. Without it the form would have no translation
  fields, and saving would drop the word's translations.
- [x] Merged into `main` as one squash commit (2026-12-09)
- [ ] Verification after deploy, on the phone: switching languages from the PWA, the British
  voice for English

## Goal

One account learns **more than one language**, each with its own known languages. The case that
drives it: learning **Danish** from English and Ukrainian, and also **English** from Ukrainian,
while **Danish stays the primary goal**. The app is generic, so nothing names Danish: a user has
an ordered list of courses, and the **first course is the primary one**.

**Non-goals (v1):**
- **Mixed sessions** that serve cards of two languages in one queue. A Ukrainian prompt in
  Produce ("кіт") would not say which language to answer in.
- Per-course desired retention, maximum interval or FSRS weights. They describe the person's
  memory and workload, not a language.
- Links between words of different courses (Danish "en aftale" ↔ English "agreement").
- Moving a word from one course to another.
- Choosing the course from the language Translate detects in the input.
- A PWA shortcut per course. The manifest is static.

## Findings: what the code does today

- **Words are already stamped with their language.** `Word.LanguageCode` is the learning language
  at creation, and every list, study, import and duplicate query filters on
  `w.LanguageCode == settings.LearningLanguage` (spec FR-S7, FR-R10). Changing the learning
  language in Settings already hides one dictionary and shows the other. Nothing is deleted.
- **One choke point.** Every controller and service gets the language from
  `SettingsService.GetOrCreateAsync` (`Api/Services/SettingsService.cs`): Words, Study, Lookup,
  Translate, Import, In context, Settings, plus `FsrsInitializer` for the scheduler parameters.
  About 40 reads of `LearningLanguage` / `KnownLanguages` follow from it.
- **What blocks two languages today: known languages are per user.** Danish needs `[en, uk]`;
  English needs `[uk]`, and `SettingsController` rejects a known language equal to the learning
  one. Switching would mean re-editing the known list every time.
  - Translations survive the switch. `WordsController.ApplyAsync` removes only translations in
    *currently known* languages that a save omits (FR-S6), so a Danish word's English translation
    is kept while English is not a known language.
- **The daily new limit is counted per language, per skill.** The study scope's `AllWords` is
  filtered by language (`StudyController.ScopeAsync`), and `StudyQueries.NewAllowanceAsync` counts
  within it. A second language at the same limit **doubles** the daily new cards, across three
  skills.
- **Operations on one word also check the current language** *(Fable)*:
  - `StudyController.Grade` finds the word only if `LanguageCode` is the current learning
    language, so a mismatch gives 404.
  - `WordsController.Update` validates and upserts translations against the current known
    languages. Editing a Danish word from an English context would reject its `en` translation or
    drop it.
- **Prompts are mostly generic.** `ClaudeLookupProvider` adds Danish examples only when the target
  is `da`. A language without a particle table in `TermNormalizer` gets the plain lemma and exact
  duplicate matching. English works without new code, but its cards would be weaker (see
  [English](#english-as-a-learning-language)).
- **Tags are per user, not per language.** `TagsController` counts a tag's words across all
  languages, so an English view would list Danish tags with Danish counts.
- **In context preparation is paced per user** (`ContextPrepareGate`), one run at a time, over the
  current language's words. A second course shares that pace; the Opus cost per word is unchanged.
- **Clients that carry no session state:**
  - API-token clients (a Claude skill adds Danish words through `POST /api/words`).
  - The PWA share target (`/translate?q=…`) and the "Learn" shortcut (`/study`).
  - Today all of them use whatever the account's learning language is.
- **Frontend:** `AuthService.settings` is a signal loaded at sign-in. `word-form.component.ts`
  reads the learning language once at construction; Translate builds a cache key from the
  settings. A language switch must reach these, not only the next page load.

## Options

| | Approach | What changes | Verdict |
|---|---|---|---|
| **A** | **A second account** for English | Nothing. | Baseline. Works today. |
| **B** | Courses, **active course stored on the server** | Course table; a "switch" endpoint rewrites the active course; callers unchanged. | Smallest diff, wrong semantics. |
| **C** | Courses, **course chosen per request** by the client, primary by default | Course table; a resolver reads `X-Learning-Language`; ~40 call sites read the resolved course. | **Recommended.** |
| **D** | One dictionary across languages, **mixed queue** | Language on every card and prompt; queue mixing and per-language limits in one session. | Rejected. |

**A. Second account.** Register a second email with English and `[uk]`.
- **Pros:** zero code, zero risk. Separate settings come for free (its own new limit).
- **Cons:** on the phone the PWA holds one session, so switching means signing out and in. No
  shared dashboard, so nothing shows the primary course first. A second API token and FSRS
  setup. Words and review history in the second account can't be moved into a course later. For a
  generic product, "use two accounts" is not a feature.

**B. Courses + server-side active course.** Store known languages and the new limit per course;
`UserSettings.LearningLanguage` stays as "the active course", and a switch rewrites it.
- **Pros:** the smallest backend change. No caller changes, since settings still answer "the"
  learning language.
- **Cons:** every device and every client shares one switch.
  - With English active on the phone, the token client's next word **lands in the English course**
    (`WordsController.Create` stamps `settings.LearningLanguage`).
  - A study session open on the laptop flips language mid-queue.
  - Fixing the token client means a `language` parameter on writes anyway, which is half of C.

**C. Courses + per-request course (recommended).** Store courses as in B. Each request names its
course in an `X-Learning-Language` header. A request without the header uses the **primary
course**, the first in the user's order. The browser keeps its active course per device (a signal
seeded from `localStorage`), and an HTTP interceptor adds the header.
- **Pros:**
  - Token clients and curl keep working unchanged: no header means the primary course.
  - Devices and tabs never flip each other. Each tab reads its own in-memory signal, so a switch
    in one tab doesn't change another tab's open session.
  - "Primary" has a concrete technical meaning, not only a dashboard order.
- **Cons:**
  - ~40 mechanical call-site changes, from `settings.LearningLanguage` to `course.LanguageCode`.
  - A header is one more thing to validate: an unknown code must be rejected, never auto-created.
  - A shared link opens in the device's active course, not the link's language (mitigation:
    `?lang=` on a link sets it, Phase 3).

**D. Mixed queue.** One study session across languages.
- **Cons:** the ambiguous Produce prompt above. Interference between two languages in one sitting.
  Limits and the sibling rule across languages. A large change to the queue, for a worse session.

## Recommendation: C

Deploy what is merged first (Phase 0). The FSRS-weights change in `BACKLOG.md` is independent of
this feature and is not part of it. If it is done later, not on a parallel branch: both change
`UserSettings` and add a migration, so the model snapshots would conflict.

## Design

### Data model

New entity **`Course`** (table `Courses`), one per user and learning language:

| Column | Type | Notes |
|---|---|---|
| `UserId` | uuid | PK part; FK to the user, cascade delete |
| `LanguageCode` | varchar(20) | PK part; the learning language. A course's language is its identity: no rename, add another course instead |
| `KnownLanguages` | text[] | ordered, ≥ 1, never containing `LanguageCode` (moved from `UserSettings`) |
| `DailyNewLimit` | int | per course (moved from `UserSettings`); 0 = unlimited |
| `Position` | int | order on the dashboard; **0 = primary** |
| `CreatedAt`, `UpdatedAt` | timestamptz | UTC |

- **Stays on `UserSettings`, per user:** `DesiredRetention`, `MaxIntervalDays` and the FSRS
  weights. One memory, one scheduler (non-goals).
- **Tags stay per user** (a "food" tag can serve both languages). The tag list and its counts
  are **scoped to the current course** (`TagsController` filters the counted `WordTags` by the
  course's words). A tag used only by the other course isn't listed.
  - **Rename and delete stay per user:** a tag is one thing. The delete confirmation shows the
    count across all courses, so deleting "food" from English says it is on Danish words too.
- **Rollback:** `UserSettings.LearningLanguage`, `KnownLanguages` and `DailyNewLimit` stay
  as columns for one release, as **EF shadow properties**: mapped in `AppDbContext`, gone from
  the C# entity. The code can't read them, and the migration doesn't drop them.
  - The columns are `NOT NULL`, and nothing sets a shadow property, so a new settings row
    (registration, lazy create) would fail. The migration gives them **database defaults**
    (`'da'`, `'{en}'`, `20`, today's defaults), and EF leaves them out of the insert.
  - A rollback to the old image reads them as they were at the migration (new users: the
    defaults). A follow-up release drops them (`BACKLOG.md`).

### Migration (hand-written data step)

Migrations run at startup, so the data copy is SQL in the migration itself:

1. One course per `UserSettings` row: its `LearningLanguage`, `KnownLanguages` and
   `DailyNewLimit`, at `Position` 0.
2. One more course for each **other** distinct `Word.LanguageCode` the user has (words left behind
   by an earlier language switch, FR-S7). Its known languages are the primary course's minus that
   code. If nothing is left, it gets the primary course's learning language, a valid placeholder
   the user can edit. Positions follow in code order.

Read the generated migration before committing (see `CLAUDE.md`).

### The course contract

- A **`CourseResolver`** (scoped service) replaces the language half of `SettingsService`.
  `ResolveAsync(userId, ct)` returns the request's course:
  - The `X-Learning-Language` header names the course.
  - With no header, it's the **primary** (lowest `Position`).
  - A code the user has no course for gives **400** ProblemDetails ("You are not learning 'xx'").
  - Lazy creation stays: a user without settings or courses gets the defaults (today's `da`,
    `[en]`).
- Every query stays scoped by `UserId` first, then by `course.LanguageCode`. The header picks
  among the user's own courses only.
- **Lists and new things take the request's course:** the word list and duplicate check, create,
  lookup, Translate, study next and counts, import, In context prepare, the tag list.
- **Operations on one existing word take the word's own course, never the request's** *(Fable)*:
  - get, update (translations validated against *that* course's known languages), delete;
  - grade, reset progress, Study again, improve.

  The word is still found by `UserId` and id. A stale tab can then never mis-file or reject an edit.
- `FsrsInitializer` and grading use the per-user scheduler parameters, as before.
- **Courses API:** `GET /api/courses`, `POST /api/courses` (language, known languages, limit),
  `PUT /api/courses/{code}` (known languages, limit), `PUT /api/courses/order` (the codes in the
  new order), `DELETE /api/courses/{code}` (refused for the last course; the words stay, hidden,
  as FR-S7 already allows, and come back if the course is added again).
- **`/api/settings`** keeps retention and max interval. `SettingsDto` gains the course list, so
  `/api/auth/me` still loads everything at sign-in.
  - For one release `SettingsDto` also keeps `learningLanguage`, `knownLanguages` and
    `dailyNewLimit`, filled from the primary course and marked deprecated, so a script that reads
    them keeps working.
  - `PUT /api/settings` no longer takes them; ASP.NET ignores them if sent. A browser tab left
    open across the deploy needs a reload.
- **Registration** creates the settings row and the default course, as today.

### What "primary" means

The first course in the user's order:
1. **Default for clients without the header:** token clients, the share target on first use, a
   fresh device.
2. **First on the dashboard**, which lists every course with its due and new counts, and a Study
   button per course.
3. **Its own daily new limit**, like every course. A course added after the first starts at
   **5** new words a day, editable *(Fable)*. A secondary course can't quietly double the daily
   load.
4. Optionally a **soft hint**, never a block: studying a secondary course while the primary has
   cards due shows "N Danish cards are due". See [Open decisions](#open-decisions).

### Frontend

- **`CourseService`** (new, `core/`): the course list (from `auth.settings`), the active course
  code as a **signal**, seeded from `localStorage` per device. If the stored code is no longer a
  course, it falls back to the primary.
- **The interceptor** adds `X-Learning-Language` from the active signal to every `/api` call,
  unless the call already set it (the dashboard asks for every course's counts).
- **Switcher:** a language chip in the toolbar ("DA ▾") lists the courses. Switching sets the
  signal and `localStorage`, then goes to the course's dashboard. Screens that cache the
  language read the `CourseService` signal, not a value copied at construction (Translate's cache
  key, study, the new-word form).
- **The edit form takes the course from the word,** not the switcher. `WordDto.languageCode`
  names the language, and the known-language fields come from that course. This mirrors the
  backend rule for operations on one word: a link to a Danish word opens correctly in the English
  course.
- **`?lang=xx`** on any route switches the device to that course on load, if it exists, so links
  and future shortcuts name their course.
- **Screens that add words name their course:** Translate and Import show the course chip, so
  an English deck isn't imported into Danish by accident *(Fable)*.
- **Home's backlog** (`home.component.ts`, summed over directions) becomes per course, primary
  first, never summed across courses.
- **Settings:** retention and max interval as now. A **Courses** section lists the courses, with
  known languages and the new limit per course, add, remove (confirm dialog) and move up/down.
- Comments explain each Angular idea that would surprise a C# developer (CLAUDE.md convention).

### English as a learning language

The generic prompts work for English. Changes only where English would get a worse card:
- **Citation form** *(Fable)*. With the plain lemma, the noun "record" and the verb "record" are
  one card. Default: **verbs with "to", nouns bare**, the usual learner-dictionary form.
  - `TermNormalizer.Particles["en"] = ["to"]`. Then "to" is ignored, as "at" is in Danish, by:
    - duplicate matching (`MatchCandidates`, `ExistingWordFinder`);
    - Translate's whole-input check (`TranslateShaper`);
    - the In context gap (`ContextSentenceShaper`, via `MatchKey`).
  - **The prompts need their own English wording.** Three places read `HasParticles` and assume
    that nouns take an article:
    - `CitationFormRule`;
    - the IPA rule in `HeadwordFields`;
    - `BuildImproveSystemPrompt`, which treats "a noun without its article" as a fault to fix.

    Fable proposed splitting the particle table in two (matching vs. citation). Phase 4 picks
    between that and a per-language citation description read by these three places.
  - "to record" and "record" still match each other. That is only the duplicate *warning*
    (FR-W7), and saving both stays allowed.
- **Gender:** the prompt asks for "the article or gender marker used in English", which has no
  answer. Expect junk like "a/an". Default: for a language without grammatical gender, the prompt
  asks for an empty string. Confirm in the Phase 4 gate.
- **Near misses in In context** *(Fable)*. `answer-check.ts` grades a one-letter slip as Good, so
  "adopt" for "adapt" and "effect" for "affect" pass. Among less common English words, these are
  the errors that matter. Default: leave the rule in v1, count such cases in the Phase 4 gate, and log it in
  `BACKLOG.md` if they are common.
- **IPA variant:** unstated today, so the model may mix British and American. The speech service
  takes the first `en-*` voice, so the accent heard is arbitrary too. Pin one variant as a
  **constant** for `en`, in the prompt and in the speech service's voice choice (open decision).
  It is not a course field: `LanguageCatalog` has only `en`.
- **Translate mode** offers the course's learning and known languages. In the Danish course,
  English text translates to Danish, as today. Text shared from another app lands in the device's
  active course. Offering "add to English instead" when the text's language is another course's is
  left for later.
- **In context** works unchanged for English, sentences in English with Ukrainian translations.
  The gate's quality check was for Danish: Phase 4 reads a sample.

## Open decisions

All taken by the owner on 2026-12-09:

1. **Primary-goal hint:** yes. Studying a secondary course while the primary has cards due shows
   one line ("12 Danish cards due"), never a block.
2. **English card shape:** **Ukrainian translation only.** A short English definition (better for
   a less common word, but a per-course option plus a prompt change) can be revisited after use.
3. **English IPA variant and voice:** **British (`en-GB`)**.
4. **Tags:** shared per user, list and counts scoped to the course (above).
5. **English citation form:** verbs with "to", nouns bare (above), so a noun and a verb are
   separate cards.
6. **New-word limit:** a course added after the first starts at 5 a day, editable.
7. **Header or query parameter:** the `X-Learning-Language` header. Fable suggested `?lang=` on
   every call. Both are a one-line interceptor change; the header keeps the course out of URLs and
   server logs.

The external `danish-word` skill may never have been finished. Whatever calls the API by token
without the header gets the primary course; a client that should not depend on the course order
sends the header.

## Phases

Each phase is one commit and leaves the build green. Review depth follows risk.

- **Phase 0. Prerequisite (no code here).** Deploy `main` (three merged features wait), so a
  rollback of this feature doesn't drag them along.
- **Phase 1. Course entity, migration, resolver.** `Course` + EF config + migration with the data
  step, `CourseResolver` with its header rules, registration creates the course. Tests:
  - the migration on a database with words in two languages;
  - the resolver: header, no header, an unknown code, another user's code.

  The app still runs on the `UserSettings` fields until Phase 2 switches it over. Phases 1 and 2
  ship in one release.

  **Deep review:** data lifecycle and a client-chosen scope.
- **Phase 2. Callers on the course; courses API.** Replace the ~40 reads. Tags scoped. Courses
  endpoints and validation; `SettingsDto` with courses. Integration tests with two courses:
  - words, study counts, new limits, tags and import stay per course;
  - a token client without a header writes to the primary;
  - grading and editing a word work under the *other* course's header, and keep its translations;
  - deleting a course hides its words and re-adding brings them back.

  **Deep review:** the isolation between courses is the risk.
- **Phase 3. Frontend.** `CourseService`, interceptor header, switcher, dashboard per course,
  Settings courses section, `?lang=`, the components that cached the language. Unit tests.
  One review.
- **Phase 4. English.** The `en` particle entry, the English wording in the three prompt places,
  the genderless-gender rule and the `en` variant constant. Then a real-AI check
  (`docs/LOCAL_TESTING.md`) on ~30 less common English words, including
  noun/verb homographs: lookup, improve, translate and In context. Read every card for citation
  form, gender, IPA variant, Ukrainian quality, sentence quality and near-miss answers. Tweak the
  prompt only where it fails. One review.
- **Phase 5. Docs.** Spec FR-S1–S7, FR-R10 and §4 data model; **ADR-0018** superseding decision
  #2 in `CLAUDE.md`; README (API tokens: the header, no header = primary; config unchanged);
  `CLAUDE.md` status; this record. One review.
- **Verification.** Full backend and frontend suites, production build, headless-Chrome run at
  390 px: switch courses, add a word in each, study each, the dashboard order, the token client
  without a header.

## Pre-mortem

- **Words in the wrong course.** The main risk, and why C beats B. Tests pin "no header →
  primary", and the external skill should send `X-Learning-Language: da` explicitly. Otherwise
  reordering the courses would move its words to another language.
- **A missed call site** still reading `settings.LearningLanguage` would serve the primary course
  in a secondary session. Mitigation: Phase 2 turns the properties into shadow properties, so a
  missed read is a compile error, not a silent bug.
- **Daily load.** Three skills per course: with two courses up to six queues a day. The per-course
  new limit and the dashboard order are the levers; nothing else is planned.
- **Stale course on a device.** `localStorage` names a course that was removed elsewhere: falls
  back to the primary, and the 400 from the API is handled the same way.
- **Migration on production.** Only one user with real data today. The migration is tested on a
  copy with words in two languages; rollback is the previous image, with the old columns intact.

## Follow-ups (not in this branch)

- **Drop the old `UserSettings` columns** (`LearningLanguage`, `KnownLanguages`,
  `DailyNewLimit`) and the deprecated `SettingsDto` fields, one release after this one is
  deployed. Not added to `BACKLOG.md`: that file had the owner's uncommitted edits.
- **The `danish-word` skill** (outside this repo, if it is finished) should send
  `X-Learning-Language: da`. Without it, reordering the courses would move its words.
- **A `?lang=` link to the page already open** is ignored. Fix it only if a real link needs it.

## Deviations

- **Phases 1 and 2 were reviewed together** after both were committed, since they ship together.
  The review fixes are a third commit:
  - **Hidden means hidden for one word too.** Get, update, delete, reset, relearn and grade answer
    404 for a word whose course was removed (`CourseService.VisibleWords`). So do improve and the
    edit form's duplicate check given such a word's id; they no longer fall back to the request's
    course.
  - **An omitted limit is kept** on `PUT /api/courses/{code}`: an omitted field would have bound
    to 0, which means unlimited.
  - **A null in a language list** is a 400, not a 500.
- **`KnownLanguages` on `UserSettings` turned nullable** (default `'{en}'`). EF refuses to save a
  required collection with no value, even with a database default, so the shadow property is
  optional and the default fills it. `LearningLanguage` and `DailyNewLimit` stay `NOT NULL`.
- **Two migrations:** `Courses` (table and data copy) and `LegacySettingsDefaults` (the old
  columns' defaults).
- **Frontend design:**
  - **Switching reloads the page in the new course** through an empty `/switching` route
    (`CourseService.switchTo`). Angular keeps a page's component, and its data, while the URL is
    unchanged. A second switch during the hop is ignored.
  - **Home has one Learn card per course** (`/study?lang=xx`), primary first. The dashboard shows
    the open course plus the primary-due line.
  - **`?lang=`** is handled by a `canActivateChild` guard, so it only runs when the page changes.
    A `?lang=` link to the page already open is ignored (stated in the guard's comment).
  - **A tab whose course was removed elsewhere** gets a 400 with ProblemDetails `type`
    `unknown-course`. The interceptor then reloads the course list and retries once in the primary.
  - **The edit form for another course's word** also takes its tag suggestions from that course.
  - **Tags:** the UI has no tag-delete screen, so `TagDto.TotalCount` is for API clients only.
- **Phase 4 gate (2026-12-09), English learnt from Ukrainian, read by eye.** The production
  models were used: Haiku 5.5 `low` for lookup, Translate and Improve, and Opus 5.5 `medium` for In
  context.
  - **The set:**
    - 30 lookups of less common words, including the noun/verb homographs `record`, `conduct`,
      `lead`, `wound`, the near pairs `affect`/`effect` and `adapt`/`adopt`, phrasal verbs, an
      idiom and "an agreement";
    - 5 Translate inputs (Ukrainian words and phrases, an English word, two sentences);
    - 6 messy Improve cards;
    - 10 words × 3 In context sentences.
  - **First lookup run.**
    - Gender was always empty, the IPA British (`[ˈθʌrə]`, `[ˈtenjʊə]`), "an agreement" became
      `agreement`, and phrasal verbs kept "to".
    - **Faults:**
      - 4 of 12 verbs came back bare (`adapt`, `affect`, `conduct`, `lead`);
      - four phrasal verbs had "to" in the IPA (`[tu ɡɪv ʌp]`);
      - `conduct` as a verb got the noun's stress.
  - **The prompt was tightened:** "every verb with "to", also when the input has none", and the
    IPA "of the English term without "to" (for "to record": [rɪˈkɔːd])".
  - **Second run:** every verb has "to" (`to conduct` [kənˈdʌkt], `to affect`, `to adapt`), and no
    IPA contains it.
  - **Translate and Improve** were right in both runs. `record` → `record` + `to record`, and `lead`
    → `lead` [led] "свинець" + `to lead` [liːd], each with the right stress.
  - **In context (Opus):** all 30 sentences are grammatical, with the right forms (`gave up`,
    `mice`, `more thorough`, a split-free phrasal verb). The Ukrainian translations read naturally.
  - **Ukrainian meanings on Haiku** are mostly right, with a few loose ones (`adopt` →
    "перейматися", `reluctant` → "невдоволений"). This is the known Haiku trade-off (ADR-0010).
    Improve exists for such cards.
  - **Near misses** (`affect`/`effect`) did not occur in the In context set. The slip rule stays
    as it is, a known limit for English rather than a backlog item.
- **Intermittent test:** `InContextStudyTests.Next_ServesAReadyStableWord_WithItsSentence`
  failed once in about six full backend runs and passed on every rerun. It was not investigated.
