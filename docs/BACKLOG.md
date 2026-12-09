# Backlog — known defects and follow-ups

> Defects discovered during work (reviews, end-to-end checks) that were deliberately **not** fixed
> in the change that found them. Add new items at the top of their section. Remove an item in the
> commit that fixes it. This repo is public: never log details of an unfixed security
> vulnerability here (keep those private until the fix ships).

## Defects

### Installed app breaks on navigation after a deploy (ChunkLoadError)
- **Found:** 2026-11-16, Translate mode Phase 4 review. This defect existed before; installing the app makes it more likely.
- **Symptom:**
  - Android keeps the installed app (PWA) in memory and resumes it after a new version is deployed. The resumed page still runs the old JS bundle.
  - Tapping into a lazy-loaded page it hasn't opened yet (e.g. Dictionary, Settings) requests an old `chunk-*.js` that no longer exists. The server answers with `index.html` (the SPA fallback), so the import fails with a ChunkLoadError.
  - **The tap does nothing until the app is reloaded.**
  - Full navigations (share target, shortcuts, a cold start) are fine.
- **Fix idea:** reload the page once when a lazy route fails to load, e.g. `withNavigationErrorHandler(...)` in `app.config.ts`. On a chunk-load error, do `location.assign(targetUrl)`, with a session-storage guard against reload loops. About 10 lines plus a spec.

### Import duplicate detection is still exact-match
- **Found:** 2026-11-15, Translate mode Phase 1a.
- **Symptom:** the Anki importer compares `TermNormalized` exactly. Importing a deck with "aftale" when the dictionary has "en aftale" (or the reverse) creates a duplicate. The add-word form and Translate already ignore a leading article.
- **Fix idea:** use `TermNormalizer.MatchCandidates` in `ImportController`'s duplicate check, preferring an exact match like `WordsController.CheckDuplicate`. The "History only" matching (FR-I9) is exact too: a word edited to its citation form since the import ("aftale" → "en aftale") gets no history.

### Word-form Notes field shows raw HTML
- **Found:** 2026-11-16, Translate mode end-to-end check.
- **Symptom:** Notes is an HTML field. An AI note saved from Translate ("Hund & kat", "<1 year") shows as `Hund &amp; kat` / `&lt;1 year` in the word form's Notes textarea, and its label doesn't say "HTML allowed" like the other HTML fields. It displays fine everywhere else.
- **Fix idea:** at least label it "Notes (HTML allowed)" like the other fields. Better, a small rich-text or plain-text-with-escaping editor for all HTML fields.

### Very long shared text fails with a raw 414 page
- **Found:** 2026-11-16, Translate mode Phase 4 review.
- **Symptom:** the share target uses GET, so the shared text goes in the URL. More than about 8 KB once encoded (≈1,300 Cyrillic or ≈7,000 Latin characters) is rejected by nginx/Kestrel with a bare 414 before the app loads. Translate only uses 300 characters anyway.
- **Fix idea:** accepted for now. A POST share target would need a server endpoint that redirects to `/translate?q=<first 300 chars>`.

### Toolbar overflows below 320 px
- **Found:** 2026-11-16, Translate mode Phase 3.
- **Symptom:** screens narrower than 320 CSS px (e.g. a folded Galaxy Fold at 280 px) scroll sideways by about 16 px. 320 px and up is fine.
- **Fix idea:** under 320 px, shrink the nav gaps or hide Settings behind a menu.

### FSRS days start at UTC midnight, not at the user's local 04:00
- **Found:** 2026-11-24, FSRS Phase 2 review.
- **Symptom:** FSRS counts elapsed time in calendar days (as Anki does), but splits them at UTC midnight, the app's day everywhere (FR-R1, FR-R7). Anki splits at 04:00 local time. For a European user the two hardly ever split a session differently. For a user in UTC−5, two reviews at 18:50 and 19:10 local fall on different UTC days, so the second one gets the long-term formula: a 20-minute gap counts as a day and Stability jumps.
- **Fix idea:** a per-user day start (time zone + rollover hour, e.g. sent by the browser) used by `Fsrs.ElapsedDays` and the daily counters alike.

### Improve: small gaps
- **Found:** 2026-11-29, word-improve reviews (`docs/decisions/word-improve.md`).
- **Symptoms:**
  - Without an AI key, the study card's **Improve** button still shows. It opens the edit form, which is then a plain edit.
  - Leaving the queue (Done, or no word left) returns to `/words?incomplete=true` and drops any search or tag filter. The duplicate-warning link leaves queue mode.
  - A translation holding only markup (`<br>`, `&nbsp;`) counts as filled for **Needs improving**. Such an imported word still lacks IPA and an example, so it is in the filter anyway.
- **Fix ideas:** hide the study button unless `GET /api/lookup/status` says available. Carry the list's filters into queue mode (as a `returnUrl`), and keep `queue=incomplete` on the duplicate link.

## Follow-ups (improvements, not defects)
- **Drop the old settings columns** once the several-languages (ADR-0018) and default-weights
  (ADR-0019) releases have run long enough that a rollback to the image before them is no longer
  realistic.
  - **Why kept:** `UserSettings.LearningLanguage`, `KnownLanguages` and `DailyNewLimit` moved to
    `Courses`, and `FsrsWeights` gave way to one hardcoded set. They stay as unread EF shadow
    properties (the language ones with database defaults), so the previous image still finds
    them after a rollback. `SettingsDto` also still sends `learningLanguage`, `knownLanguages` and
    `dailyNewLimit` (the primary course) for old scripts.
  - **What to do, in one commit:**
    - Remove the four shadow properties and the `Legacy*` constants from `AppDbContext`.
    - Add a migration dropping the four columns, and read it before committing.
    - Remove the three deprecated `SettingsDto` fields and the test that checks them
      (`Settings_UpdateAndReadBack_WithTheCourses`).
    - Update spec §4.1 and the design record `docs/decisions/multi-language.md`.
- **"By ear" skill track (listening):** postponed 2026-12-08 while In context is built (design
  record `docs/decisions/fill-the-gap.md`). A fourth score per word, next to Recognise, Produce and
  In context. The app plays the word, or later a whole sentence, and the user gives the meaning or
  types what they heard.
  - **Why:** the meaning-from-text directions never train hearing a word. In languages whose
    spelling is far from the sound, like Danish, listening is a separate skill.
  - **What it can reuse:** the speech service and speaker button (browser voices, no server or cost),
    the In context sentences, and the typed-answer check.
  - **Open questions:**
    - Quality of the device voices, measured on a phone first. Server TTS would be the fallback if
      they disappoint.
    - What to do on a device with no voice for the language: hide the track.
    - Whether to grade meaning or spelling.
- **Typed answers for meaning → word (Produce):** an optional mode that reuses the typed input and
  answer check built for In context. For memory, typing is about as good as recalling silently (a
  meta-analysis found only a small edge for typing), so the gain is honest grading and exact
  spelling. It also makes every card slower on a phone, so reveal
  and self-grade stays the default.
- **Word form → Translate:** saving a word opened from a Translate card returns to `/words`, not back to Translate. The word form now honours a checked `returnUrl` (used by the study card), so Translate only has to pass `returnUrl=/translate` from its Edit link and toast. The same card component's Edit link inside the word form must not pass it.
- **Needs-improving cursor** (`GET /api/words/incomplete/next`) loads every incomplete id to find the next one. That is fine at about 1,000 words. A keyset query on (`CreatedAt`, `Id`) can replace it if dictionaries grow far beyond that.
- **Speaker button elsewhere:** it is only in the word list and on the study card. Translate cards and the edit form could have it too.
- **Two-stage translate** if real latency disappoints: return the plain translation first, then the cards.
- **Translation history** (searchable list of past lookups): explicitly out of scope for Translate mode v1.
- **EF Core `MultipleCollectionIncludeWarning`** in the API log on word queries: consider `AsSplitQuery()` where several collections are included.
