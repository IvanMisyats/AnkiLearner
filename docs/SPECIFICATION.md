# AnkiLearner — Specification (v1)

Status: **complete — approved for implementation (2026-07-02)**. Authoritative for *what* v1 does. Companion docs:
`../CLAUDE.md` (project context, locked decisions) and `IMPLEMENTATION_PLAN.md` (phased build).

---

## 1. Overview

AnkiLearner is a self-hostable web application for learning a foreign language using a
spaced-repetition system (SRS), in the spirit of Anki/AnkiDroid. Users build a personal dictionary
of words/phrases in a **learning language**, optionally auto-filled by an **AI lookup** service,
and study them in both directions via SRS. The application database is the single source of truth;
Anki is only an import/export format.

The app is **generic**: a user learns one or more languages (courses), each with its own known
languages.

### 1.1 Goals (v1)

1. Multi-user accounts with isolated data.
2. Personal dictionary: create / read / update / delete words and phrases, with tags and search.
3. Add-word flow with **manual entry** and **AI-assisted lookup** (multiple meanings, IPA
   transcription, part of speech, gender, example sentence) — everything editable before save.
4. **Import** an existing AnkiDroid `.apkg` export — words, tags, **study progress and review history**.
5. **Study** via SRS in two directions (target→known, known→target), AnkiDroid-style confidence
   grading, with the ability to **correct the word** when the answer is shown.
6. Per-user **settings**: one or more learning languages, each with its known languages and daily limit.
7. **Responsive UI** — the primary study device is a phone browser; every screen (especially the
   review flow) must be fully usable on a small screen.

### 1.2 Non-goals (v1) — deferred to later phases

- CI/CD pipelines, production reverse proxy, and TLS automation (Caddy/Traefik/nginx) — **deferred**.
- Game-like exercises: **word assembler** (assemble a word from letters) and **crossword**.
- Export back to `.apkg`.
- Audio / text-to-speech pronunciation.
- Per-language study directions, mobile apps, social/sharing features.
- Per-user AI keys (v1 uses a single server-level key).

These are designed *around* so they can be added without rework (see §10).

### 1.3 Primary persona

Ukrainian living in Denmark, fluent in English, learning Danish. Knows English **and** Ukrainian,
wants translations available in both. Previously used AnkiDroid; has ~945 words to import.

---

## 2. Glossary

- **Target / learning language** — the language being learned (e.g. Danish, `da`).
- **Known language** — a language the user already understands (e.g. `en`, `uk`). A user may have
  several; words may carry a translation per known language.
- **Word** — a dictionary entry: a word *or* phrase in the target language plus metadata and
  per-language translations. ("Word" and "card" are used loosely; an entry yields multiple study
  cards, one per exercise/direction.)
- **Exercise / direction** — a study mode for a word, e.g. `TargetToKnown`. SRS progress is tracked
  per `(word, exercise)`.
- **SRS** — spaced-repetition scheduling. The app uses **FSRS-6** (§5); it used SM-2 until 2026-11.
- **Tag** — a free-form label on a word, used for organizing and for filtering study sessions.
  Imported Anki decks become tags.

---

## 3. Functional requirements

### 3.1 Accounts & authentication

- **FR-A1** A visitor can **register** with email + password (password policy: min 8 chars).
- **FR-A2** A user can **log in** and receives a short-lived **JWT access token** plus a
  **refresh token** (httpOnly, secure cookie). The SPA refreshes access tokens silently.
- **FR-A3** A user can **log out** (refresh token revoked/cleared).
- **FR-A4** `GET /api/auth/me` returns the current user's profile + settings.
- **FR-A5** All dictionary/study/settings data is **strictly scoped to the authenticated user**;
  no endpoint may return another user's data.
- **FR-A6** Passwords are hashed via ASP.NET Core Identity (PBKDF2/Argon2 default). No plaintext.
- v1 keeps auth minimal: **no email verification, no password reset email** (documented as a known
  v1 limitation; reset can be added later). Optional: allow disabling self-registration via config
  for a single-user instance.

### 3.2 Settings

- **FR-S1** A user learns one or more **learning languages** (BCP-47 codes, e.g. `da`, `en`), one
  **course** each (design record `decisions/multi-language.md`, ADR-0018). The courses are ordered;
  the first is the **primary** course. Each course has its own dictionary and study; a session never
  mixes languages. The client names a request's course in the **`X-Learning-Language`** header.
  - A request without the header works in the primary course. API-token clients rely on this.
  - An unknown code is a 400 with ProblemDetails `type` `unknown-course`; a course is never
    created implicitly.
  - Operations on one existing word (get, edit, delete, grade, reset, Study again, improve) use
    the word's own course, whatever the header says.
- **FR-S2** Each course has an ordered list of **known languages** (e.g. Danish: `["en","uk"]`,
  English: `["uk"]`), never containing its learning language. The first is the course's main
  known language: the default prompt side for `KnownToTarget` and the default target for AI
  translation.
- **FR-S3** Each course has a **daily new-word limit** (default 20 for the first course, 5 for one
  added later; 0 = unlimited), counted per course and exercise.
- **FR-S4** Settings are created with sensible defaults on registration and are editable any time.
- **FR-S5** Language lists come from a fixed built-in catalog of BCP-47 codes + display names.
- **FR-S6** Removing a known language **keeps** its stored translations in the DB (hidden in the
  UI); re-adding the language makes them visible again. No destructive side effects from settings.
- **FR-S7** Removing a course does **not** delete anything. Words are stamped with their language
  (§4.1), and every view shows only the request's course. A removed course's words are hidden: lists
  skip them and operations on one of them answer 404. Adding the course again brings them back.
  The last course can't be removed.
- **FR-S8** **Scheduling settings** (§5): **desired retention** (70–97%, default 90%: the target
  chance of remembering a card when it comes due) and the maximum interval, per user. The FSRS
  weights are the same for everyone, py-fsrs's defaults (ADR-0019). Saving a different retention or
  maximum interval sets up again every card not yet studied under FSRS (§5.4).
- **FR-S9** **Primary goal:** the primary course comes first on the home page. It is the default
  for a device that never picked a course. While a secondary course is open, the study dashboard
  says how many primary cards are due, with a button to study them. This is a hint, never a block.
- **FR-S10** **Tags** stay per user, shared by every course. The tag list and its counts show the
  request's course: its tags, plus tags on no word yet. Renaming or deleting a tag affects every
  course (`TagDto.TotalCount` says how many words that touches).

### 3.3 Dictionary management

- **FR-D1** List words with **pagination**, **text search** (matches target term and any
  translation), and **tag filter** (AND/OR across selected tags — v1: OR is sufficient).
  The list is implicitly scoped to the user **and** the request's course (FR-S1);
  default sort: newest first, then by id (imported words share one creation time, and paging
  must be stable). A **Needs improving** filter (`incomplete=true`, combinable with the others)
  keeps the words with no transcription, no example, or a current known language without a
  translation, which today is every word imported from Anki (FR-I2 brings only the primary
  language). It feeds the Improve queue (FR-D9).
- **FR-D2** View a single word with all fields and translations.
- **FR-D3** Create a word manually (see §3.4).
- **FR-D4** Edit any field of a word, including adding/removing translations and tags.
- **FR-D5** Delete a word (cascades its translations, tags links, and SRS states).
- **FR-D6** Manage tags: create, rename, delete, list with usage counts. Deleting a tag unlinks it
  from words (does not delete words).
- **FR-D7** All HTML content is **sanitized server-side** on save; rendered safely on the client.
- **FR-D8** **Reset a word's progress**: drop its SRS states in *all* directions so it is offered
  as new again, keeping the word, its translations and its tags. Confirmed in the UI before it runs.
  **Relearn** ("Study again", for a word the user forgot) is the gentler sibling: every direction
  becomes **due now**. An existing state is treated as a forgetting (§5.5: Stability drops as for
  Again, Difficulty kept, `IntervalDays = 0`, `Lapses + 1`, `Due = min(Due, now)` so an overdue card
  keeps its place); a direction never studied gets a new state due
  now, which counts toward today's new-word allowance (FR-R7). Unlike a reset, the word does not
  rejoin the new-card queue, where newest-first ordering (FR-R4) would put an old word last.
  Not destructive, so no confirmation: a **Study again** button sits next to Reset progress on
  the word edit form, and on Translate cards for words already in the dictionary (§7).
- **FR-D9** **Improve queue:** from the Needs improving filter the edit form walks the words one
  by one.
  - Improve (FR-W8) starts on its own for each word.
  - **Save & next** saves the word and opens the next; **Skip** opens the next without saving;
    **Done** returns to the filtered list.
  - "Next" means the next word that needs improving in list order, wrapping round to the start
    and never the current word. It is position-based, so saving and skipping both move on, and
    a word that is still incomplete after Save simply comes round again.
  - When no other word needs improving, the queue ends on the filtered list.
- **FR-D10** **Pronunciation:**
  - The transcription (IPA) shows in the list and on the revealed study card; Improve fills it.
  - A speaker button reads the word aloud with the browser's own speech synthesis (no server
    and no cost). It sits in the word list and on the study card: on the prompt for
    target → known, and only after the reveal for known → target, so it never gives the answer
    away.
  - The button is hidden when the device has no voice for the learning language. Voice
    languages match on their prefix, and Android's `da_DK` form counts as `da-DK`.

### 3.4 Add word (manual + AI lookup)

The add-word form is always usable manually; AI lookup pre-fills it.

- **FR-W1** The user enters the **target term**. They may save immediately with manually entered
  translation(s), transcription, etc.
- **FR-W2** Clicking **"Look up"** calls the AI provider with the target term and the user's known
  languages, returning a structured result:
  - `term` — the **citation form**. For a language with a particle table (FR-W7), duplicate
    matching ignores the particle. Translate (§3.8) uses the same rule, so both ways of adding a
    word agree.
    - **Danish:** nouns carry their indefinite article and verbs the infinitive marker
      ("en aftale", "et minde", "at spise").
    - **English:** every verb carries "to" and nouns stay bare ("to record", "record"), so a
      noun and a verb are separate cards.
    - **Every other language:** the plain lemma (base/dictionary form).
  - `transcription` — IPA for the target word itself (for a particle language: without the article
    or infinitive marker). English IPA is British (RP), and the speaker button prefers an en-GB
    voice to match,
  - `partOfSpeech`,
  - `gender` — article for nouns (target-language specific, e.g. `en`/`et` for Danish) or empty;
    always empty for a language without grammatical gender (English, Finnish, Turkish, …);
    still filled although the term carries the article,
  - `meanings` — per known language, an ordered list of short meanings,
  - `example` — one natural example sentence in the **target** language,
  - `exampleTranslations` — that example translated into each known language.
- **FR-W3** The lookup result **populates the editable form**; the user can edit/remove anything
  before saving. Multiple meanings are rendered into the translation field(s) as an HTML list.
- **FR-W4** Lookup **does not auto-persist**; saving is an explicit second step.
- **FR-W5** If no server AI key is configured or the provider errors, the form still works for
  manual entry and shows a non-blocking message (**graceful degradation**).
- **FR-W6** The provider is selected behind `IWordLookupProvider`; v1 ships `ClaudeLookupProvider`.
- **FR-W7** **Duplicate warning:** if a word with the same normalized term (HTML stripped,
  trimmed, case-insensitive) already exists in the current learning language, the form shows a
  non-blocking warning with a link to the existing word. The user may still save.
  Matching ignores **one leading particle** from a per-language table — Danish `en`/`et`/`at`, so
  "aftale" finds "en aftale" and "at spise" finds "spise" — only when a space and more text follow
  it ("enkel", a bare "en" are unchanged). Languages without a table match exactly. An exact match
  wins over an article variant, then the oldest word, then the lowest id (imported words share one
  creation time).
- **FR-W8** **Improve with AI** (edit form; Look up stays on the add form). It rewrites an existing
  word that is thin or messy, as words imported from Anki often are: no article, IPA or example,
  IPA or an example inside the term, Ukrainian in the English field, mixed-up meanings.
  - **Input:** the form's current content, unsaved edits included, sent as plain text. Block tags
    become line breaks, inline tags vanish without a space, and each field is capped at 500
    characters.
  - **Output:** cards with the FR-W2 fields plus a usage note, at most 3.
    - Card 0 is the word's own entry. Its term is the word's term in citation form: only the form
      is fixed (article, infinitive marker, capitalization), stray content is dropped, and a
      cut-short expression is completed (`have brug` → `at have brug for`). A different word is
      never swapped in.
    - A further card appears only when the old card mixes words with different citation forms
      ("healthy; strait" → `sund` and `et sund`). Senses of one citation form stay in one card.
    - A card that is already another saved word carries its id (FR-W7 matching; the word being
      improved never counts). A first card without a usable term is a provider failure (502),
      so a homograph never takes the word's place.
  - **Review before save** (as FR-W4):
    - Card 0 fills the form, HTML fields escaped. A field the AI leaves empty keeps what the
      form had when Improve was pressed, and the example translations follow the example.
    - The user's own notes are never replaced: the AI's note only fills empty notes.
    - Each changed field shows its saved value as a "Was:" hint (visible text; also after a
      manual edit). The form and Save are locked while Improve runs.
    - The other cards appear under the form: **Add** saves one as a separate word with this
      word's tags, a saved one offers **Study again**, and **Use for this word** swaps a card
      into the form.
    - The word keeps its id, progress and tags.
  - **Limits and failures:** shares the per-user `lookup` rate limit (FR-T8). Not configured ⇒
    503; provider failure ⇒ 502; a term that is empty as plain text ⇒ 400.

### 3.5 Anki `.apkg` import

- **FR-I1** A user uploads an `.apkg` file. The backend parses it (modern Anki v3: zstd-compressed
  `collection.anki21b`, SQLite with `unicase` collation, fields split on `0x1f`).
- **FR-I2** The importer maps each note to a Word: front → target `Term`, back → a translation in
  the user's **primary** known language (content kept as sanitized HTML). Words get the user's
  current learning language (§4.1). Anki **deck name → tag**, and Anki **note tags** (the
  space-separated `notes.tags` column) → tags as well. Reversed-card notetypes still produce a
  single Word (both directions handled by SRS exercises).
- **FR-I3** The user sees a **preview** (counts: new, duplicates by target term, notes with
  progress, existing words the file has review history for, skipped) and confirms before
  committing. Import is scoped to the current user.
- **FR-I4** **Duplicate handling**: by default skip words whose **normalized** target term (HTML
  stripped, trimmed, case-insensitive) already exists for the user in the current learning
  language; option to import anyway. Imported words get an `imported` tag + the deck/note tags.
- **FR-I5** Import is resilient: a malformed note is skipped and reported, not fatal.
- **FR-I6** Reasonable size limit (e.g. 50 MB upload) and the parse runs server-side only.
- **FR-I7** **Study-progress import** (option on the commit step, default **on**): Anki's per-card
  scheduling state is mapped best-effort onto `SrsState`. Anki `cards` rows join notes via `nid`;
  `ord` 0 → `TargetToKnown`, `ord` 1 → `KnownToTarget` (reversed notetypes). Per card:
  - **review cards** (`type` = 2): `IntervalDays = ivl` (positive = days), `EaseFactor =
    factor / 1000` (if 0 ⇒ 2.5; floor 1.3), `Lapses = lapses`, `Repetitions = max(2, reps)` (an
    SM-2-era rule, kept because FSRS setup and history matching read these fields),
    `Due = col.crt + due × 86400 s` (`due` for review cards is days since collection creation;
    past dates simply mean "due now"), `LastReviewed = null`.
  - **new** (`type` = 0) and **learning** (`type` = 1/3) cards: no `SrsState` — treated as new.
  - **suspended** (`queue` = -1): word imported, no `SrsState`.
  The mapping is approximate by design and documented in the UI ("progress is carried over
  approximately"). With the option off, all imported words start as new. The mapped SM-2 state is
  then given an FSRS memory and rescheduled (§5.4).
- **FR-I8** **Format detection:** v1 supports the modern v3 package (`collection.anki21b`,
  zstd). Legacy packages (plain `collection.anki21`/`.anki2` without the v3 meta) are detected and
  rejected with a clear message telling the user to re-export from a current AnkiDroid/Anki
  version. (Legacy support may be added later.)
- **FR-I9** **Review history** (Anki `revlog`): graded rows (ease 1–4, types 0–3) are imported into
  the review log (FR-R11) as `Source = Anki` rows, and FSRS replays them (§5.4).
  - **Import review history** (commit option, default on with progress): each imported card that
    got a state also gets its history.
  - **History only** (a second commit action): adds **no** words, so a re-upload never brings back
    words deleted since; gives each existing word's directions the history of its Anki card, then
    sets FSRS up again. Matching: the normalized term (a term shared by several words is skipped)
    and the card's `ord`. Only directions with a state get history. When several notes map to one
    word, the card whose ease / lapses / repetitions the state still carries from the first import
    wins; with no unique match the card is skipped. A card that already has Anki rows is skipped,
    so a re-upload changes nothing (also enforced by a unique index on `AnkiRevlogId`).

### 3.6 Study / review (SRS)

- **FR-R1** The study screen (`/study`) shows, per direction, counts of **due** and **new** cards plus
  the number of words **reviewed today** (optionally filtered by tag), like the POC's exercise
  picker. A third card, **In context** (§3.9), appears when the server offers it. "Today" is the **UTC day**, the same boundary FR-R7 uses. The counter reads each card's
  latest review (`SrsState.LastReviewed`), not the review log (FR-R11), so repeat presses on one
  word count once and FR-D8 removes it from the total.
- **FR-R2** The user picks a **direction**:
  - `TargetToKnown` — prompt = target term; answer reveals all known-language translations.
  - `KnownToTarget` — prompt = primary known-language translation(s); answer reveals the target
    term (+ transcription, example).
  - `InContext` — a typed fill-the-gap exercise with its own screen (§3.9).

  Each exercise is one **skill** with its own SRS score per word: Recognise (`TargetToKnown`),
  Produce (`KnownToTarget`), In context. A game (anagram, crossword, typing) would be a way to
  show a skill's card, never a score of its own (ADR-0017).
- **FR-R3** The review flow is AnkiDroid-style: show prompt → **"Show answer"** → reveal →
  four grade buttons **Again / Hard / Good / Easy**, each annotated with the resulting interval.
- **FR-R4** Grading applies **FSRS** (§5) to that `(word, exercise)` SRS state and advances to the
  next card. Card selection (§5.6): due **in-session repeats** (Again, learning step) first; then **new** words, **newest
  first**, while a daily new limit allows, so a word met today comes up today even with a backlog
  (in the first direction studied: see the sibling rule below);
  then due reviews, **highest predicted recall first**; with no daily limit, new words only after
  the due reviews; then learn-ahead (FR-R9); then nothing-due state. **Sibling rule:** a word
  already reviewed today in the other direction goes to the back of the new and review queues, so
  the two directions don't serve the same words one session after the other.
- **FR-R5** **Correct my knowledge**: from the revealed answer the user can open an inline editor to
  fix the word (translation/transcription/etc.) without leaving the session. **Improve** next to
  it opens the full edit form with Improve running (FR-W8), and Save or Cancel return to the
  session. The card is not graded, so it stays due and comes back in that session.
- **FR-R6** Keyboard shortcuts: `Space` = show answer; `1`–`4` = Again/Hard/Good/Easy.
- **FR-R7** New cards respect the **daily new-word limit** (`UserSettings.DailyNewLimit`).
- **FR-R8** A word with no SRS state for a direction is treated as **new** for that direction (state
  is created lazily on first grade, or by Relearn, FR-D8), exactly as in the POC.
- **FR-R9** **Learn-ahead:** when nothing else is due and the daily new limit is exhausted, but
  in-session repeats (Again, a new card's learning step) are scheduled within the next
  **20 minutes**, they are served early so a session can be finished (Anki-style). Study counts
  include such cards.
- **FR-R10** Study queries are scoped to the request's course (FR-S1); the direction labels in
  the UI use the course's actual language names (e.g. "Danish → English/Ukrainian").
- **FR-R11** **Review log:** every grade press (in-session repeats included), every Relearn and
  every Reset (FR-D8) appends one row per direction to `ReviewLog`, in the same transaction as the
  state change: kind, grade, time, the card's previous review time, interval / ease / due and FSRS
  stability / difficulty before and after, and the predicted recall at the event. FSRS setups
  (§5.4) add `Setup` rows, and an Anki history import (FR-I9) adds `Source = Anki` rows. Rows are
  never updated. A reset keeps the history; deleting the word deletes it. Not exposed in the API
  or UI yet; it exists so the scheduler can be fitted to and replayed over the user's real
  history (ADR-0012).

### 3.7 AI provider abstraction

- **FR-P1** `IWordLookupProvider` defines `Task<WordLookupResult> LookupAsync(term, targetLang,
  knownLangs, ct)` and `Task<TranslateResult> TranslateAsync(text, sourceLang?, targetLang,
  knownLangs, ct)` (§3.8). Lookup and Translate share one card schema and one citation-form rule.
- **FR-P2** v1 implements `ClaudeLookupProvider` using the `Anthropic` SDK with **structured
  outputs** (JSON schema), reusing the POC's prompt design (generalized to N known languages and a
  configurable target language).
- **FR-P3** Provider config (API key, model) is read from server config; missing key ⇒ provider
  reports "unavailable" and callers degrade gracefully.
- **FR-P4** Every AI call has a total time limit (`Anthropic:TimeoutSeconds`, SDK retries
  included). A timeout, a cancellation the client did not cause, or an answer cut off by
  `max_tokens` or ended by a `refusal` is a provider failure (502) — for lookup and Translate alike. A failure is logged with its exception and the text length. The user's text and
  the model's output are never logged (malformed JSON is reported without quoting it); an error
  body returned by the provider's API may be.

### 3.8 Translate

A second mode beside studying: the user types a word, phrase or sentence in the learning language
or a known language, sees its translation, and adds learning-language vocabulary from it.
`POST /api/translate` calls `IWordLookupProvider.TranslateAsync`; the deterministic rules below
live in the pure `TranslateShaper` (Core), because the AI output is untrusted.

- **FR-T1 Input.** At most **300 characters** (one sentence) **after cleaning**: the server
  removes invisible format characters (Unicode category Cf: soft hyphen, direction marks,
  zero-width characters, BOM), turns control characters (Cc, e.g. NUL) into spaces, collapses
  every whitespace run, newlines included, to one space, and trims. The raw request may be up to 1000 characters, so a
  pasted sentence with line breaks still fits. Empty or over 300 after cleaning ⇒ 400.
- **FR-T2 Source language.** Auto-detected among the learning language and the known languages;
  a word that exists in several of them (Danish/English "gift", "barn") is taken as the learning
  language. The user may **override** it with one of their own languages (codes are
  case-insensitive; any other code ⇒ 400); the override wins over detection. It travels in the
  user message, never in the JSON schema, so a user's schema is always the same (each new schema
  costs an API-side compile, cached 24 h).
  Input in **any other language** ⇒ **422** "Only Danish, English and Ukrainian are supported."
  (names from the user's settings).
- **FR-T3 Result.** `sourceLanguage`; `inputKind` — `Word` / `Phrase` / `Sentence`, as the model
  classifies it (a sentence can be one token: "Tak!", or a Japanese sentence; an unrecognised kind
  falls back to `Word` for input without whitespace, else `Phrase`); `inputTranslations` — the
  whole input in the learning language and every known language, the source slot holding the
  user's original; and **cards**, which are always learning-language entries, usually 1–3,
  **at most 5** (enforced by the server; the schema cannot cap arrays):
  - a learning-language word ⇒ its entry — **one card per citation form**, listing all its senses
    in `meanings`; separate cards only when the citation forms differ ("gift" / "en gift");
  - a known-language word or phrase ⇒ its learning-language equivalents, most common first, each
    with a note on how it differs (know → vide / kende / kunne);
  - a learning-language phrase or any sentence ⇒ the words and expressions worth learning from
    the learning-language text; trivial function words skipped, idioms and fixed expressions kept
    whole.

  Each card has the FR-W2 fields — citation-form `term`, `transcription`, `partOfSpeech`,
  `gender`, `meanings`, `example`, `exampleTranslations` — plus a one-sentence `note` in the
  first known language. The prompt asks for up to 3 meanings per known language; the server
  keeps at most 4 (room for merged senses, below). The term is made plain text (HTML stripped and
  decoded, whitespace collapsed, case kept); a card whose term is then empty is dropped. Cards are deduplicated by **exact** normalized term, so homographs ("gift"
  married / "en gift" poison) both survive; a repeated term is the same citation form, so its
  meanings are merged into the first card (distinct, in order, at most 4 per language) and the
  rest of it is dropped. Transcription, part of speech and gender are clamped to the `Word` column
  limits; every known language is present in `meanings` and `exampleTranslations`.
- **FR-T4 Sentence examples.** For sentence input every card's example is the user's own sentence
  — the best memory hook: the input itself when it is in the learning language, otherwise its
  learning-language translation with the original as that language's example translation. The
  other example translations are the `inputTranslations`. (The AI writes no examples for
  sentences, which also keeps the call fast.) Without a learning-language rendering the model's
  examples are kept.
- **FR-T5 Whole input.** Multi-word `Phrase` and `Sentence` input also returns `wholeInput`: a
  card whose term is the learning-language text (the input, or its translation) and whose
  meanings are the known-language renderings; no transcription, part of speech, gender, example
  or note. Input without whitespace ("Tak!") never gets one, whatever its kind: its card is the
  entry. Trailing sentence punctuation and closing quotes/brackets (`. ! ? …` `" ” » ' ’ ) ]`) do
  not make a different entry: a phrase's term drops them ("Tak for mad!" → "Tak for mad"), a
  sentence keeps them as typed. Omitted when there is no learning-language rendering or a card is
  already the same entry (same match key, FR-W7, trailing punctuation ignored).
- **FR-T6 Existing words.** Each card and `wholeInput` carries `existingWordId` when the user's
  dictionary already has it in the current learning language, matched as in FR-W7 (one leading
  particle ignored, exact match first, then the oldest word, then the lowest id); `wholeInput` is
  looked up both as typed and without trailing punctuation. A saved word that **exactly** matches
  one entry is never a looser match for another entry of the same response: with only "en gift"
  (poison) saved, the "gift" (married) card stays unflagged so it can be added. One indexed query
  per translation, scoped by user and learning language.
- **FR-T7 No persistence.** Translate stores nothing and keeps no history; adding a card is the
  client's explicit `POST /api/words`.
- **FR-T8 Limits and failures.** Translate shares the per-user `lookup` rate limit with FR-W2 (one
  AI budget; 429 when exceeded). Not configured ⇒ 503; provider failure (FR-P4) ⇒ 502.

### 3.9 In context (fill the gap)

A typed exercise in the Duolingo style, and the third skill per word. Design record:
`docs/decisions/fill-the-gap.md`.

- **FR-C1 The card.** A learning-language sentence with one gap, plus the whole sentence
  translated into the user's first known language. The user types the missing word in the form
  the sentence needs ("Vi overholdt ___ til sidst." / "We kept the agreement in the end." →
  "aftalen"). **Hint** shows the word's citation form; **I don't know** checks an empty answer.
- **FR-C2 The app grades** (client-side, pure function), comparing with Unicode normalization,
  case, extra spaces and surrounding punctuation ignored:
  - the answer, or an accepted alternative: **correct**;
  - another known form of the word: **wrong form**;
  - one edit away (insert, delete, replace, swap) from an answer of 4+ letters, but not a known
    form: **almost**;
  - anything else, or empty: **wrong**.

  Known forms are checked before "almost", because Danish forms are often one letter apart.
  Correct or almost grades **Good**; wrong, wrong form, or anything after Hint grades **Again**.
  **Count as correct** overrides a typed answer judged wrong or a wrong form (not one that missed
  only because of Hint). Enter on an empty box does nothing. There are no Hard/Easy buttons.
- **FR-C3 After the check** the card shows:
  - the whole sentence with the answer highlighted;
  - what was typed;
  - the citation form and the form label ("en aftale · definite singular");
  - the translation.

  The sentence is read aloud (browser speech, FR-D10) with an auto-play toggle remembered per
  device, and a "say it aloud" nudge. **Next** shows the interval. **Bad sentence** deletes the
  sentence without grading, and the card comes back with another one. Enter checks, then Enter
  goes on. One input stays focused across cards.
- **FR-C4 Which words.** A new In context card needs **all** of these:
  - the word is stable in Produce: `KnownToTarget` stability ≥ 7 days, or interval ≥ 7 days for
    a state without FSRS memory yet;
  - the word has sentences (`ContextStatus = Ready`);
  - the word has no In context card yet.

  The daily new limit (FR-R7) applies, as for the other skills. A due card is served only while
  its word has sentences. Counts, `remaining` and `next` use the same filters. The sibling rule
  (FR-R4) covers all three skills.
- **FR-C5 Sentences are written ahead, never while serving a card.**
  - **When:** `POST /api/study/in-context/prepare` runs on dashboard load and after each card;
    nothing waits on it.
  - **What one run does:** at most **one** AI call, for up to 4 words. It refills words that
    already have an In context card but lost their sentences first, then writes for new candidates
    (newest first) while fewer than min(today's new allowance, 10) are ready.
  - **The AI's answer per word:** up to 3 sentences, each using a different common form, with
    the answer as written in the sentence, accepted alternatives, a form label and a translation,
    plus the word's forms.
  - **The shaper** (`ContextSentenceShaper`) cleans the untrusted output to plain text and keeps
    a sentence only when its answer occurs in it exactly once, as whole words. The word's forms
    always include the term with and without its article or infinitive marker.
  - **Model:** its own, `Anthropic:SentenceModel` / `Anthropic:SentenceEffort`, by default
    `claude-opus-5-5` at `medium`. The sentences are taken as correct and are written once per word,
    so quality comes before price. This call has its own ceilings of 8192 output tokens and 60 s.
- **FR-C6 Pacing and failures.**
  - Preparation runs once at a time per user, with AI calls at least 10 s apart. A failed call
    (an outage, a timeout, a bad key) pauses that user's preparation for 10 minutes.
  - **An unusable answer** (truncated, refused or malformed) costs each word in the call an
    attempt; failed words are then retried one at a time. A word the answer leaves out, or that
    has no valid sentence, costs that word an attempt.
  - **After 3 attempts**, or when the AI says the word can't be practised (a whole sentence, a
    word part, not a real word), it becomes `Unsuitable`. It is never offered, and an existing In
    context card is removed, with a `Reset` row in the log.
  - **An outage, timeout or bad key** costs no attempt.
  - **Without an AI key:** In context is offered only to a user who already has In context cards.
- **FR-C7 Edits.** Changing a word's term (ignoring its article or infinitive marker), gender or
  part of speech (both case-insensitive) deletes its sentences and sends it back for new ones. The
  progress is kept, and the card waits until it is refilled. A changed translation keeps them, and
  Bad sentence removes a sentence that no longer fits. Relearn (FR-D8) never creates an In context
  card; it only resets one that exists. Reset removes it with the others.

---

## 4. Data model

PostgreSQL via EF Core. All entity tables (except Identity + language catalog) carry a `UserId`
FK (directly or transitively) and are filtered by it. Timestamps in UTC.

### 4.1 Entities

**User** — ASP.NET Core Identity user (`Id` GUID, `Email`, `PasswordHash`, …).

**UserSettings** (1:1 with User): the scheduler settings, the same for every course.
| field | type | notes |
|---|---|---|
| UserId | GUID PK/FK | |
| MaxIntervalDays | int | SRS interval ceiling; default 36500 |
| DesiredRetention | double | FSRS target recall, 0.70–0.97; default 0.90 |
| WeightsVersion | int | the hardcoded weights this user's cards were last recalculated with (§5.4) |
| CreatedAt / UpdatedAt | timestamptz | |

The old columns `LearningLanguage`, `KnownLanguages` and `DailyNewLimit` stay for one release as
unread shadow properties with database defaults, so a rollback to the previous image finds them.
So does `FsrsWeights` (nullable), the per-user weights before ADR-0019.

**Course** (owned by User; one per learning language, FR-S1)
| field | type | notes |
|---|---|---|
| UserId | GUID PK/FK | |
| LanguageCode | text PK | the learning language; never changed |
| KnownLanguages | text[] | ordered; first = the course's main known language |
| DailyNewLimit | int | default 20 (first course) / 5 (added later); 0 = unlimited |
| Position | int | order; the lowest is the primary course |
| CreatedAt / UpdatedAt | timestamptz | |

**Word** (owned by User)
| field | type | notes |
|---|---|---|
| Id | GUID PK | |
| UserId | GUID FK | scoping |
| LanguageCode | text | the word's target language (user's learning language at creation) |
| Term | text (HTML, sanitized) | target-language word/phrase |
| Transcription | text? | IPA |
| PartOfSpeech | text? | |
| Gender | text? | article/gender marker, target-specific |
| Example | text? (HTML) | example sentence in target language |
| Notes | text? (HTML) | |
| CreatedAt / UpdatedAt | timestamptz | |
| ContextStatus | text | In context sentences (§3.9): `None` (needs them), `Ready`, `Unsuitable` |
| ContextAttempts | int | failed generations since the last success; 3 ⇒ `Unsuitable` |
| ContextForms | text[] | every form of the word, lower case, for the wrong-form check |
| (nav) Translations, Tags, SrsStates, ContextSentences | | |

**ContextSentence** (In context, §3.9; plain text, never HTML)
| field | type | notes |
|---|---|---|
| Id | GUID PK | |
| WordId | GUID FK | cascade delete |
| Sentence | text | the whole sentence, answer included |
| Answer / GapStart | text / int | the gap as written, and where it starts |
| Accepted | text[] | other answers that fit as well |
| Form | text | English label of the answer's form |
| Translation | text | the sentence in the user's first known language: the cue |
| LastShownAt | timestamptz? | rotation: the least recently answered sentence is served first |
| CreatedAt | timestamptz | |

**WordTranslation**
| field | type | notes |
|---|---|---|
| Id | GUID PK | |
| WordId | GUID FK | cascade delete |
| LanguageCode | text | BCP-47, one of user's known languages |
| Text | text (HTML, sanitized) | meanings (may be an HTML list) |
| ExampleTranslation | text? (HTML) | translation of `Word.Example` |
| **unique** (WordId, LanguageCode) | | |

**Tag** (owned by User)
| field | type | notes |
|---|---|---|
| Id | GUID PK | |
| UserId | GUID FK | |
| Name | text | **unique** (UserId, Name) |

**WordTag** (M:N) — `(WordId, TagId)` composite PK, both cascade.

**SrsState** (FSRS memory + schedule per word+exercise)
| field | type | notes |
|---|---|---|
| Id | GUID PK | |
| WordId | GUID FK | cascade delete |
| Exercise | text | enum stored as string, one per skill: `TargetToKnown`, `KnownToTarget`, `InContext` |
| Due | timestamptz | next review |
| IntervalDays | int | current interval (0 = in-session repeat: Again or a new card's learning step) |
| Stability / Difficulty | double? | FSRS memory; null = new or not set up yet (§5.4) |
| EaseFactor | double | legacy SM-2 (start 2.5, min 1.3); input for setup, no longer changed |
| Repetitions | int | legacy SM-2 consecutive successes; input for setup, no longer changed |
| Lapses | int | times forgotten |
| LastReviewed | timestamptz? | the memory's date |
| Version | xid (`xmin`) | row version: optimistic concurrency, no real column |
| **unique** (WordId, Exercise) | | |

**ReviewLogEntry** (table `ReviewLog`; append-only history, FR-R11)
| field | type | notes |
|---|---|---|
| Id | bigint PK (identity) | insertion order breaks timestamp ties |
| WordId | GUID FK | cascade delete |
| Exercise | text | as in SrsState |
| Kind | text | `Review`, `Relearn`, `Reset`, `Setup` (§5.4) |
| Source | text | `Site`, `Anki` (imported revlog, FR-I9) |
| Grade | text? | `Again`/`Hard`/`Good`/`Easy`; null for Relearn/Reset/Setup |
| ReviewedAt | timestamptz | event time |
| PreviousReviewAt | timestamptz? | the card's `LastReviewed` before the event |
| IntervalBefore / EaseBefore / DueBefore | int? / double? / timestamptz? | null if no state existed |
| IntervalAfter / EaseAfter / DueAfter | int? / double? / timestamptz? | null after a reset; interval 0 = in-session repeat on the site (Anki learning rows have null) |
| StabilityBefore/After, DifficultyBefore/After | double? | FSRS memory around the event |
| Retrievability | double? | predicted recall at the event (FSRS) |
| AnkiRevlogId | bigint? | Anki revlog id (epoch ms) of an imported row |
| index (WordId, Exercise, ReviewedAt) | | |
| **unique** (WordId, Exercise, AnkiRevlogId) where AnkiRevlogId set | | |

### 4.2 Notes on the model

- `KnownLanguages` may be a `text[]` (Npgsql supports it) or a small child table; `text[]` is
  simplest and is fine for v1.
- `Word.LanguageCode` ties a word to its course: all dictionary and study queries filter
  `(UserId, LanguageCode = course.LanguageCode)`, and removing a course only hides its words.
  Index on `(UserId, LanguageCode)`.
- Multiple meanings are stored as formatted HTML inside `WordTranslation.Text` (round-trips with
  Anki and matches the POC). A normalized "meanings" child table is a possible future refinement.
- SRS exercise enum is open for the future game exercises without schema change.

---

## 5. SRS algorithm (FSRS-6)

Ported from py-fsrs 6.3.3 (`fsrs/scheduler.py`): formulas, default weights, weight bounds and fuzz
ranges. Code: `Core/Srs/Fsrs.cs` (pure engine), `Core/Srs/FsrsSetup.cs` and
`Api/Services/FsrsInitializer.cs` (setup of pre-FSRS cards). Decision record: ADR-0013. Until
2026-11 the app used SM-2 (ADR-0004, superseded).

### 5.1 Model

- Each `(word, exercise)` card has a **memory**: Stability **S** (days until predicted recall falls
  to 90%), Difficulty **D** (1–10) and the time of its last review.
- Retrievability after *t* days: `R = (1 + F·t/S)^(−w20)`, `F = 0.9^(−1/w20) − 1`.
- The buttons are FSRS ratings: Again / Hard / Good / Easy = 1 / 2 / 3 / 4.
- First review: `S = w[rating−1]`, `D = w4 − e^(w5·(rating−1)) + 1` (clamped to 1–10).
- Later reviews: on the same calendar day, the short-term S formula; otherwise the recall formula
  (Hard / Good / Easy, with hard penalty w15 and easy bonus w16) or the forget formula (Again, capped
  by the short-term one), using R at review time. D moves by linear damping and mean reversion
  (w6, w7). Exact formulas: py-fsrs, mirrored in `Fsrs.cs`.
- **Weights**: py-fsrs's 21 defaults for every user, hardcoded as `Fsrs.DefaultWeights`
  (ADR-0019). A set fitted to one user's Anki history gave months-long intervals after two
  reviews. Changing the set means changing the constant and bumping `Fsrs.WeightsVersion` (§5.4).

### 5.2 Scheduling a grade

- **Again** → due again in **10 minutes** (in-session repeat), `IntervalDays = 0`; a lapse
  (`Lapses + 1`) only for a card that had a day interval.
- **A new card's first Hard or Good** → due again in **10 minutes** too: one learning step
  (ADR-0014). Its memory starts from that grade; the same-day review after it schedules days. A
  new card's first Easy schedules days at once. So a new word is seen at least twice in its first
  session.
- **Hard / Good / Easy** → `interval = round(S/F · (r^(−1/w20) − 1))` for desired retention *r*
  (FR-S8), at least 1 day and at most `MaxIntervalDays`, then **fuzzed**, then kept in order:
  Good ≥ Hard + 1 day, Easy ≥ Good + 1 day (capped).
- **Fuzz** (py-fsrs ranges, intervals ≥ 2.5 d) spreads the cards reviewed in one sitting. It is
  deterministic — seeded by word, exercise and the last review time — so a button's hint is exactly
  what that grade schedules (unless UTC midnight passes in between).
- Button hints: "10 min" for an in-session repeat (Again, a new card's Hard / Good); otherwise
  "N d" (< 31 days), "N.N mo" (< 1 year), "N.N y".
- The legacy SM-2 fields `EaseFactor` and `Repetitions` are no longer changed.
- A grade that collides with a concurrent update of the same card (another device, a setup run)
  gets 409 and saves nothing (`SrsState` row version).

### 5.3 Deliberate differences from py-fsrs

- Elapsed time counts **calendar days**, as Anki does (Anki's optimizer fits weights that way).
  Days start at **UTC midnight**, the app's day everywhere; Anki starts them at 04:00 local. For
  European users the two hardly ever split a session differently; elsewhere they can (BACKLOG).
- **One learning step** where py-fsrs (and Anki) default to two (1 and 10 minutes): a new card's
  first Hard / Good comes back in 10 minutes; Again always means 10 minutes; any later passing grade
  schedules a day interval.
- Passing day intervals are kept in order (Anki's rule), so they never read alike on the buttons.
  (A new card's Hard and Good both read "10 min": the learning step.)

### 5.4 Setting up FSRS for pre-FSRS cards

Cards that predate FSRS — SM-2 states and imported Anki progress — get a first memory and are
**rescheduled**: `IntervalDays = fuzzed interval`, `Due = last review + IntervalDays` (in the past =
due now).

| case | D | S and last review |
|---|---|---|
| Anki history, not reviewed on the site (`LastReviewed` null) | replay of the history | replay (exact) |
| Anki history, reviewed on the site | replay, then one Again step per site lapse and up to three Good steps for `Repetitions` | snapshot: `S = max(IntervalDays, w0)`, last = `LastReviewed` |
| no Anki history | lapse heuristic | snapshot; last = `LastReviewed`, or `Due − IntervalDays` for an import |
| never reviewed (no last review, no interval) | — | no memory: the first grade is a new card's |

- Anki history = `Source = Anki` log rows newer than the state's `CreatedAt` and the card's latest
  `Reset` row, so a word reset or re-added since starts fresh.
- Site lapses = `Lapses` minus the Anki review lapses (Again on a card that had an interval).
- **Lapse heuristic**: D0(Good), one Again step per lapse, up to three Good steps. On a real
  1.4k-card collection it matched the replayed D (median error 0).
- The snapshot under-rates a card whose site reviews went well; its first FSRS review then sees a
  lower predicted R and raises S accordingly.
- **Eligible**: a card with no FSRS-era review (no Review / Relearn log row with a stability).
  Each setup writes a `Setup` log row; the first one keeps the SM-2 values in its "before" columns,
  so a later setup starts from the same point. A setup with an unchanged result writes nothing.
- **Triggers**: (1) after startup, in the background, for every user — failures are logged and
  never stop the API; (2) after an Anki import with progress or history; (3) after saving a
  different retention or maximum interval (FR-S8). A card graded, previewed or relearned before a
  setup reached it is set up on the spot with the same rule.
- A setup run skips a card that changed while it ran (`SrsState` row version).
- **Recalculation with new weights** (ADR-0019): while a user's `WeightsVersion` is behind
  `Fsrs.WeightsVersion`, the after-startup run recalculates **every** card of theirs instead,
  studied ones included, and then sets the version. That happens once per weights change.
  - **A card not studied under FSRS** is set up again (above).
  - **A studied card** starts from the memory setup would give it before its first site review:
    the first `Setup` row's snapshot plus the Anki history before it, or the snapshot that review
    saw (a card graded before any setup reached it). Lapses counted on the site since are not
    added to the starting D.
  - **Then every later event is replayed in time order:** each review, on the site or in Anki (a
    "history only" import), goes through `Fsrs.Review` exactly as the grade button calls it,
    fuzz seed included, with today's retention and interval cap. Each Study again goes through
    `Forget` and is due at once, unless it was already due earlier, as its button does.
  - **The result:** the last event's interval and due date. A card graded under the same weights,
    retention and cap comes out exactly as it was.
  - Each changed card gets a `Setup` log row; an unchanged one gets nothing. The row comes after
    the card's site reviews, so it is never a starting point. Only a `Setup` row before them is
    read, and cards never studied are the only ones `Compute` reads. It is not a kind of its own,
    so an older image can still read the log after a rollback.
  - Users without cards are marked current at startup, so their first cards are never
    recalculated.
  - A card graded meanwhile (row version) is retried in the same run, up to three times; if it
    still conflicts, the version is not set and the next startup tries again.

### 5.5 Study again (FR-D8)

S drops to the forget stability at the current R; **D is kept** (no penalty); `LastReviewed = now`,
so the review that follows the same day uses the short-term formula; `Lapses + 1`; due now (an
overdue card keeps its earlier due). A card never reviewed just becomes due now (no lapse counted).

### 5.6 Card order (FR-R4)

1. Due **in-session repeats** (`IntervalDays = 0`: Again, a new card's learning step, Study again),
   oldest due first.
2. **New** words, newest first, while the daily new limit allows — only when a limit is set.
3. Due reviews, **highest retrievability first**: with a backlog, a card that just crossed the
   threshold is cheap to keep and losing recall fastest, while a long-forgotten one loses little more
   by waiting. Cards without memory follow, oldest due first.
4. With no daily limit (0): new words after the due reviews.
5. Learn-ahead (FR-R9).

**Sibling rule** (Anki's "bury related cards", softened): steps 2–4 run first on words *not*
reviewed today (UTC day, `SrsState.LastReviewed`) in another direction, then once more on the rest,
before learn-ahead. Seeing a word's answer one way gives away the other way, and a same-day sibling
review would inflate the recall FSRS learns from.
- Words held back are deprioritised, not hidden, so the counts stay true and a session can always be
  finished. With a backlog they simply wait for another day.
- A word added today is studied today in the first direction opened; the other direction gets it
  on a later day, or at the end of today's session when nothing else is left.
- In-session repeats (step 1, Study again included) and learn-ahead are exempt: they are
  time-sensitive, and Study again makes both directions due on purpose.

**In context** follows the same order. Its new words and due cards are filtered first (FR-C4):
- **new:** stable in Produce, with sentences;
- **due:** with sentences.

Its sibling rule counts the other two skills. The sentence shown is the word's least recently
answered one, never-answered ones first. A word marked Ready with no sentence left is sent back for
new sentences, and the pick runs again.

---

## 6. API surface (REST, all under `/api`, JSON)

Auth via `Authorization: Bearer <jwt>` except register/login/refresh. All list endpoints paginate.

**Auth**
- `POST /api/auth/register` `{ email, password }` → 201 + tokens
- `POST /api/auth/login` `{ email, password }` → `{ accessToken }` (+ refresh cookie)
- `POST /api/auth/refresh` (cookie) → `{ accessToken }`
- `POST /api/auth/logout` → 204
- `GET  /api/auth/me` → `{ user, settings }`

**Settings**
- `GET /api/settings`
- `PUT /api/settings` `{ maxIntervalDays?, desiredRetention? }` — omitted = unchanged; `fsrsWeights` is ignored since ADR-0019. `GET` also returns `courses` (primary first) and, for one release, the primary course's `learningLanguage`/`knownLanguages`/`dailyNewLimit`
- `GET /api/courses` · `POST /api/courses` `{ languageCode, knownLanguages[], dailyNewLimit? }` · `PUT /api/courses/{code}` `{ knownLanguages[], dailyNewLimit? }` · `PUT /api/courses/order` `{ languageCodes[] }` · `DELETE /api/courses/{code}` — each answers with the whole list (FR-S1)
- `GET /api/languages` → catalog `[{ code, name }]`
- Every endpoint below works in the course named by the `X-Learning-Language` header, or the primary course without it (FR-S1)

**Words**
- `GET    /api/words?search=&tag=&incomplete=&page=&pageSize=` → paged words; `incomplete=true` = needs improving (FR-D1)
- `GET    /api/words/incomplete/next?after=` → `{ wordId }`, the next word to improve after `after`, or null (FR-D9)
- `GET    /api/words/{id}`
- `POST   /api/words` (create; body includes translations[] + tags[])
- `PUT    /api/words/{id}`
- `DELETE /api/words/{id}`
- `DELETE /api/words/{id}/progress` → 204; resets the word's SRS states in every direction
- `POST   /api/words/{id}/relearn` → 204; makes the word due now in every direction (FR-D8)
- `GET    /api/words/duplicate?term=&excludeId=` → `{ exists, wordId }` (FR-W7)

**Tags**
- `GET    /api/tags` → `[{ id, name, count }]`
- `POST   /api/tags` `{ name }`
- `PUT    /api/tags/{id}` `{ name }`
- `DELETE /api/tags/{id}`

**Lookup (AI)**
- `GET  /api/lookup/status` → `{ available: bool, provider }`
- `POST /api/lookup` `{ term }` → `WordLookupResult` (not persisted)
- `POST /api/translate` `{ text, sourceLanguage? }` → `{ sourceLanguage, inputKind,
  inputTranslations, cards[], wholeInput? }`, each card with `existingWordId?` (not persisted;
  shares the lookup rate limit; 400 / 422 / 502 / 503 per §3.8)
- `POST /api/lookup/improve` `{ term, transcription?, partOfSpeech?, gender?, example?, notes?,
  translations[] (text may be blank), excludeWordId? }` → `{ cards[] }` (Translate's card shape,
  each with `existingWordId?`; not persisted; shares the lookup rate limit; 400 / 502 / 503 per
  FR-W8)

**Study**
- `GET  /api/study/counts?tag=` → per-exercise `{ due, new, reviewedToday }`; `InContext` is
  listed only with an AI key or existing In context cards (FR-C6)
- `GET  /api/study/next?exercise=&tag=` → `{ word, prompt, answerHidden, intervals{Again,Hard,Good,Easy}, remaining }`;
  an In context card adds `context { sentenceId, before, answer, after, accepted, forms, form, translation }`
  and its prompt is the escaped translation
- `POST /api/study/grade` `{ wordId, exercise, grade, sentenceId? }` → applies FSRS, returns next card
  (400 for an unknown grade, or for starting an In context card where `next` would not serve one;
  409 on a concurrent update). `sentenceId` moves that In context sentence to the back of the rotation.
- `POST /api/study/in-context/prepare` → 204; writes sentences for the next In context cards (FR-C5)
- `DELETE /api/study/in-context/sentences/{id}` → 204 / 404; Bad sentence (FR-C3)

**Import**
- `POST /api/import/apkg` (multipart file) → preview `{ importId, total, new, duplicates, withProgress, existingWithHistory, skipped[] }`
- `POST /api/import/apkg/{importId}/commit` `{ importDuplicates, importProgress, importHistory?, historyOnly? }` → `{ imported, statesImported, historyCards, historyReviews }`

All endpoints validate input and return RFC-7807 problem responses on error.

---

## 7. Frontend (Angular)

- **Stack:** latest stable Angular, standalone components, signals for local/UI state, `HttpClient`
  + typed API services, Angular Material, route guards, a JWT `HttpInterceptor` (attach token,
  refresh on 401). UI strings in English, structured for future i18n.
- **Routes / screens:**
  - `/login`, `/register` — after success, go to the `returnUrl` query parameter if it is safe,
    otherwise to `/` (see **Sign-in return** below). Each page's link to the other keeps it.
  - `/` — home, a neutral **mode selector**: two large cards, each one link (stacked on phones,
    side by side from 600 px). **Translate** (→ `/translate`) names the user's languages and
    shows "AI is not configured on this server" when lookup is unavailable (still a link).
    **Learn** (→ `/study?lang=xx`) shows the study backlog: due and new summed over the
    exercises without a tag filter ("12 due · 5 new"), or "Nothing due right now" when both are 0
    (also the case for an empty dictionary, and while "Again" cards are minutes away). With
    several courses there is one Learn card per course ("Learn Danish", "Learn English"), primary
    first, never summed across languages. A visually hidden `<h1>` ("Choose a mode") names the
    page for screen readers.
  - `?lang=xx` on any signed-in page switches the tab to that course before the page loads, then
    drops the parameter (FR-S1).
  - `/study` — study dashboard for the tab's course: per-direction due/new/reviewed-today counts,
    tag filter, start buttons. In a secondary course, one line names the primary's due cards with
    a button to study them (FR-S9).
  - `/study/:exercise` — review flow (prompt → reveal → grade), inline "correct" editor and an
    **Improve** button (FR-R5), keyboard shortcuts, speaker button (FR-D10).
  - `/translate` — Translate mode (§3.8): a phone-friendly input (Enter or the keyboard's Go
    translates, Shift+Enter breaks the line; no autocorrect/autocapitalize; 300 characters) and a
    language toggle (Auto + the user's languages; changing it re-translates a shown result).
    Shows the detected language, the input in the other languages, and one card per suggested
    word (+ the whole multi-word input), all AI text rendered as plain text. **Add** saves a card
    in one tap (`POST /api/words`, HTML fields escaped, empty languages left out, tag
    `translated`) and offers **Edit** in the toast; a word already in the dictionary shows
    "In your dictionary", **Study again** (FR-D8) and **Add anyway**. `?q=<text>` translates
    `text` on arrival (URLs and one matching pair of wrapping quotes stripped), and so does text
    shared from another Android app (see **Installable app** below). The page then drops `q`,
    `title` and `url` from the URL so Back or a reload doesn't repeat the paid call. The last
    result (with each card's status) is kept in memory, so returning to the page shows it without a new call; another user signing in on
    the same tab, or a change of languages, starts a clean page. AI not configured ⇒ a
    message and a link to the manual add form; 422 ⇒ the server's message and a hint to pick
    the language by hand.
  - `/words` — dictionary list: search, a **Needs improving** chip (FR-D1, kept in the URL as
    `?incomplete=true` so Back returns to it), tag filter, pagination, row actions, speaker
    buttons (FR-D10). With the chip on, the list says how many words need improving, and Edit
    opens the form in queue mode (FR-D9).
  - `/words/new`, `/words/:id/edit` — add/edit form with editable fields, translations per known
    language, tags.
    - The add form has **Look up**; the edit form has **Improve** (FR-W8), with "Was:" hints and
      the other cards. An existing word also has **Study again** and **Reset progress** (FR-D8).
    - Query parameters on the edit form: `queue=incomplete` for queue mode (Improve on its own;
      **Save & next**, **Skip**, **Done**), `improve=1` to run Improve once the word has loaded,
      and `returnUrl` for where Save and Cancel go (checked like the sign-in `returnUrl`;
      otherwise `/words`).
  - `/import` — upload `.apkg`, preview, confirm (with or without the review history), or
    **History only** for words already imported (FR-I9). Reached from the Dictionary page
    ("Import from Anki", next to "Add word"), not the toolbar.
  - `/settings` — **Languages you learn**: one form per course (known languages, new words per
    day; move up to make it the main one, stop learning), and **Learn another language**. Then
    the scheduler settings for every language: maximum interval and desired retention (FR-S8;
    retention is sent only when changed).
- **Toolbar:** the brand (→ `/`), then, with two or more courses, the **language switcher** (the
  tab's course code, e.g. "DA"; its menu lists the courses and reloads the current page in the one
  picked; each device remembers its last course), then **Translate**, **Learn** (`/study`),
  **Dictionary**, **Settings** and **Sign out**. The current section gets a tinted pill and `aria-current="page"`;
  Learn stays active during a review (`/study/:exercise`) and nothing is active on `/`. Up to
  700 px the links are icon-only (each keeps an `aria-label`), 44 px wide with a 48 px tall
  touch target and a 4 px gap. Below 360 px the brand shrinks to a home icon, so the bar fits
  a 320 px screen without horizontal scrolling.
- **Sign-in return (`returnUrl`):** the route guard sends an anonymous user to
  `/login?returnUrl=<requested URL>`, so a shared `/translate?q=…` link survives the sign-in.
  An expired session (failed refresh) does the same with the current URL, so signing in again
  keeps the current page; the Translate page has already removed `?q=` by then, but shows its
  last text again from its in-memory state. Home adds no `returnUrl`, a plain sign-out goes to
  `/login` without one, and an expiry while on `/login` or `/register` stays there. Login and
  register use the value only when it is an in-app path: it starts with exactly one `/`, has
  no backslash, whitespace or control characters, decodes cleanly, and is not `/login` or
  `/register` itself (`core/safe-return-url.ts`). Anything else (`//host`, `/\host`, `https:`,
  `javascript:`, `/%` …) is ignored and the user lands on `/`, so the parameter can't be used
  as an open redirect or a sign-in loop. The navigation after success replaces the sign-in
  page in the browser history, so Back doesn't return to the form.
- **HTML safety:** render word HTML via Angular sanitization (and/or DOMPurify); edit via a
  lightweight rich-text editor or a clearly-labeled HTML textarea for v1.
- **Responsive / mobile-first:** the primary study device is a phone browser. Every screen must
  work on small viewports; the review screen in particular gets large tap targets for the four
  grade buttons and no horizontal scrolling.
- **Installable app (PWA):** `public/manifest.webmanifest`, linked from `index.html`, lets Chrome
  on Android install the site to the home screen: `id`, `start_url` and `scope` `/`, standalone
  display, `theme_color`/`background_color` `#faf9fd` (the toolbar's surface colour, also the
  `theme-color` meta tag), icons 192 and 512 px plus a 512 px maskable one, and long-press
  shortcuts **Translate** (`/translate`) and **Learn** (`/study`). The installed app is a
  **share target**: selecting text in any app → Share → AnkiLearner opens
  `GET /translate?title=…&q=…&url=…` (the shared `text` arrives as `q`). The Translate page uses
  the first of `q`, `title`, `url` that still has text after cleaning — Android puts the
  selection in `text`, in quotes and followed by a link to its page — and then removes all three
  from the URL. The usual guards apply: a share that arrives while a translation runs is ignored,
  and one whose result is already shown makes no new call. There is **no service worker**:
  Chrome no longer requires one to install, and without one a deploy can't leave a stale cached
  app behind. The icon sources are SVGs next to the PNGs (`public/icons/`). Caching: the API
  sends `public, max-age=31536000, immutable` only for the content-hashed `.js`/`.css`; every
  other file (index.html — also for deep links via the fallback — the manifest, icons, favicon)
  gets `no-cache`, so it is revalidated (ETag) on each use.
- **Code style:** the project owner is a .NET developer **without Angular/TypeScript experience**.
  Frontend code must stay simple and idiomatic: standard Angular patterns only, no clever TS
  tricks, small components, comments where an Angular concept would surprise a C# developer.

---

## 8. Non-functional requirements

- **Security:** per-user data isolation enforced server-side on every query; sanitized HTML;
  JWT with short expiry + refresh; secrets only via config/env, never committed; rate-limit
  auth + AI (lookup, translate) endpoints.
- **Privacy/cost:** AI lookup and Translate send the user's text (the term, or the word, phrase or
  sentence to translate) and language codes to Anthropic using the operator's key; documented.
  Content is sent only on an explicit **Look up** or **Translate** action — including a translate
  deep link (`/translate?q=`) the user opens, or text they share to the installed app. Neither
  the text nor the AI output is logged.
- **Performance:** dictionary list and study-next are indexed (Word.UserId, SrsState (Exercise,Due),
  unique indexes per §4). Study-next is a single ordered query.
- **Reliability:** EF Core migrations applied on startup; import is transactional per commit.
- **Portability/generic:** no hard-coded language; Danish-specifics (e.g. `en/et` gender) come from
  the AI prompt per target language, not from app logic.
- **Testability:** FSRS engine and `.apkg` parser are pure/unit-testable; API has integration tests
  against a disposable Postgres (Testcontainers) or in-memory provider where adequate.
- **Observability:** structured logging; health endpoint `GET /api/health`.
- **Usability:** fully responsive (phone-first for the study flow); keyboard shortcuts on desktop.

---

## 9. Configuration

| Key | Purpose | Default / notes |
|---|---|---|
| `ConnectionStrings:Default` | Postgres connection | required |
| `Anthropic:ApiKey` (`ANTHROPIC_API_KEY`) | AI lookup + translate key | optional; absent ⇒ AI disabled |
| `Anthropic:Model` | lookup + translate model | `claude-haiku-5-5` |
| `Anthropic:Effort` | thinking depth; `default` ⇒ not sent | `low` |
| `Anthropic:SentenceModel` | In context sentence model (FR-C5) | `claude-opus-5-5` |
| `Anthropic:SentenceEffort` | its thinking depth | `medium` |
| `Anthropic:MaxTokens` | output cap per AI call, thinking included (only a ceiling) | `4096` |
| `Anthropic:TimeoutSeconds` | total time limit per AI call, retries included | `30` |
| `Jwt:Issuer/Audience/SigningKey` | token signing | required (generate per instance) |
| `Auth:AllowRegistration` | enable self-signup | `true` |
| `Import:MaxUploadBytes` | `.apkg` size cap | e.g. 52428800 (50 MB) |

---

## 10. Future features (design-around, not built in v1)

- **More skills, not more games** (ADR-0017). Each `Exercise` value is one skill with its own SRS
  score.
  - Next candidate: **By ear**, hearing the word or a sentence (`BACKLOG.md`).
  - A game (word assembler, crossword, typed answers for Produce) would only be a way to show an
    existing skill's card; typed Produce is in `BACKLOG.md`.
  - The crossword was dropped: weak evidence for it, and it is expensive to build for a phone.
- **Export to `.apkg`** (native C# writer) — inverse of the importer.
- **Audio / TTS** pronunciation, per-language study directions, an in-app FSRS optimizer.
- **Per-user AI keys**, additional providers (DeepL/Google) via the existing `IWordLookupProvider`.
- **CI/CD + production deploy** (Docker images, registry, reverse proxy + TLS) — deferred phase.
