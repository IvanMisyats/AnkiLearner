# Improve existing words — design record

> The plan of the `feature/word-improve` branch. It is written first, kept current while building,
> and kept afterwards as the record of the design decisions, phases and review deviations.

## Progress

- [x] Phase 1: Improve endpoint (backend)
- [x] Phase 2: "Needs improving" filter and the next-word cursor (backend)
- [x] Phase 3: Improve in the edit form (frontend)
- [x] Phase 4: Needs-improving queue and the entry from study (frontend)
- [x] Phase 5: Pronunciation audio (frontend)
- [x] Phase 6: Docs (spec, ADR-0015, README, CLAUDE.md)
- [x] Verification, local (2026-11-29):
  - Full suites green (backend 400, frontend 140), and the production build is clean.
  - 16/16 end-to-end checks pass in headless Chrome at 390 px, against the local API, Postgres
    and the real Haiku:
    - list filter, URL sync and speaker buttons;
    - queue auto-Improve, the split, "Was:" hints, Add, Save & next, Skip and Done;
    - the study entry and its return;
    - speaker placement in both directions, with a stubbed Danish voice.
- [ ] Verification after deploy:
  - On the phone: does Android Chrome offer a Danish voice, so the speaker shows, and how does it
    sound?
  - The first real queue session over imported words: quality, and anything that reads oddly.

### Deviations from the plan

- **Phase 1 gate: prompt tuning on the real API** (24 POC rows, then targeted reruns):
  - **Passed on the first run:**
    - every plain word gave one card;
    - particles were added (`at forklare`, `en paraply`, `at cykle`);
    - junk terms came back clean, with the stray example moved into the example field;
    - Ukrainian found in the `en` field was sorted into both languages;
    - phrases stayed whole, and `have brug` was completed to `at have brug for`;
    - median latency 2.6 s, max 5.5 s (about 10 s for a two-card answer).
  - **Notes talked about the flashcard** ("the flashcard's 'food' and 'well' are not senses…",
    "it is not split into its words"). The note line now says the note is saved on the word and
    must never mention the flashcard or the instructions.
  - **The term was swapped** (`ud i gangen` → `i gangen`). The first-card rule now allows only form
    fixes (article, infinitive marker, capitalization), dropping stray content and completing a
    cut-short expression. A more common alternative goes into the note instead. `have brug` is
    still completed.
  - **`sund` no longer splits** with its real card ("sound, food, well"; 0 of 6 runs). That reads
    as the adjective (sound = healthy), and the note names `et sund` (strait). A card that really
    mixes words still splits: "married; poison" and "healthy; strait" did in 6 of 6 runs.
  - **Haiku can invent an extra entry** (once: "en gift = marriage"). Extra cards are only ever
    added by an explicit tap, after the user has read them.
- **Phase 1 review:**
  - **Plain-text conversion:** inline tags now vanish without a space (`spis<b>er</b>` was sent
    as "spis er"), a raw newline in the source is a space, and the cap never splits an emoji.
  - **Request contract:** Improve has its own translation record. The shared `TranslationDto`
    requires text, so a blank language would have been rejected with 400; the new record also
    caps the text length.
- **Phase 2 review:**
  - **Card 0 must survive cleaning.** If the model's first card had no usable term,
    `CleanCards` dropped it and a homograph moved into slot 0, ready to overwrite the word. That
    case is now a 502.
  - **Table cells and definition lists** (`td`, `th`, `dd`, `dt`) become line breaks too.
  - **Not fixed, by choice:**
    - A translation holding only markup (`<br>`) counts as filled. Such an imported word still
      lacks IPA and an example, so it is in the filter anyway.
    - The cursor loads every incomplete id (about 1,000 uuids). A keyset query can replace it if
      a dictionary ever grows far beyond that.
    - An `after` that no longer exists (deleted meanwhile) restarts the queue from the top.
- **Phase 3 (edit form) build and review:**
  - **Fallback base:** a field the AI leaves empty keeps what the form had when Improve was
    pressed, not the field's current value. Otherwise "Use for this word" would leak the first
    card's values into the second. The example translations follow the example as a set.
  - **The form and Save are locked while Improve runs.** Anything typed meanwhile would have been
    overwritten by the answer, and a save would have sent the old content.
  - **"Use for this word"** shows on "In your dictionary" cards too, so the word's own card can
    always be swapped back.
  - **"Was:" hints** compare visible text, so a markup-only change shows none. They also appear
    for a manual edit, which is useful and kept on purpose.
  - An empty answer shows a message instead of silently doing nothing.
- **Phase 4 (queue, list, study) build and review:**
  - **The list chip fired on start.** A Material chip that starts out selected reports that as a
    change, so `/words?incomplete=true` loaded the list twice. A no-op toggle is now ignored.
  - **The list follows the URL.** The page is reused when only the query changes, so the
    toolbar's Dictionary link (`/words?incomplete=true` → `/words`) left the filter on.
  - **"Was:" hints:** the plain-text fields (IPA, part of speech, gender) are compared as they
    are, not HTML-decoded. HTML-to-text results are cached, and text without markup skips the
    parser, so typing on a phone stays light.
  - **Not fixed, by choice:**
    - Without an AI key, the study card's Improve button still opens the edit form, which is
      then a plain edit.
    - Done and the end of the queue return to `/words?incomplete=true`, dropping any search or
      tag filter.
    - The duplicate-warning link leaves queue mode.
- **Phase 5 (speech):** the review found nothing.
- **Found by the end-to-end run:**
  - **Card buttons submitted the edit form.** The Translate card's buttons had no
    `type="button"`. That was harmless on the Translate page, but inside the edit form's `<form>`
    a bare button submits. "Add" on `et gift` also saved `gift` and jumped to the next queued
    word. Fixed, with a spec that clicks the real button and checks that no PUT is sent.
  - **The chip's icon rendered as a stray dot** once selected: Material swaps the avatar for a
    checkmark. The icon is dropped.
- **Final review:**
  - **`?improve=1` is dropped from the URL** once Improve starts (returnUrl kept), so Back from
    the study session or a reload doesn't pay for another call. Translate drops `?q=` for the
    same reason. Queue mode keeps `queue=incomplete`, because improving on open is its point.
  - The gaps left open are logged in `docs/BACKLOG.md` under "Improve: small gaps".

## Problem

Words imported from Anki are thin and messy, and Look up can't fix them:

- **Thin.** In the POC data, which stands in for the imported part of prod:
  - all 945 words lack IPA and an example;
  - each has a single translation field (FR-I2 imports only the primary known language);
  - about 616 lack `en`/`et`/`at`, verbs included (`forklare`, `anbefale`).
- **Messy.**
  - 17 terms carry HTML or IPA (`vred&nbsp;&nbsp;/vreːˀð/`), or even the example
    (`at tage med<br><hr><i>Kan du tage vin med til festen?</i>`).
  - Ukrainian sits in the English field (`på bar` → `у бар`).
- **Mixed homographs.** `sund` → "sound, food, well" blends `sund` (healthy) and `et sund` (strait).

Look up already works on the edit form, but it falls short in four ways:

- It sends only the raw term (HTML junk included).
- It ignores the existing translations, so it can't tell which word the card meant.
- It returns one card, so it can't split a homograph.
- It overwrites every field with no view of what was there.

Nothing tells the user which words need work, and audio pronunciation doesn't exist.

## Decisions (agreed with the owner, 2026-11-29)

1. **Improve with AI** on the edit form replaces Look up there (Look up stays on the add form).
   - It sends the form's current content as plain text: term, IPA, part of speech, gender,
     example, notes and every known-language translation.
   - The model returns clean entries: citation form, IPA, part of speech, gender, up to 4 meanings
     per known language, an example with its translations, and a note.
2. **Homographs split by citation form**, the rule Translate already uses.
   - The first card is the word's own entry and fills the form. The word keeps its progress and
     tags.
   - Further cards appear under the form, each with **Add as new word** (or "In your dictionary"
     when it is already there) and **Use for this word**, which swaps it into the form.
   - A word added this way inherits the improved word's tags, so a tag-filtered study keeps
     finding both.
3. **Review before save.** Nothing persists until Save (as FR-W4).
   - Each changed field shows its saved value as a "Was:" hint, unless that value was empty.
   - Cancel discards everything.
4. **Notes:** the AI note fills Notes only when Notes is empty, so the user's own text is never
   overwritten.
5. **Finding words to fix:** a **Needs improving** filter in the word list, meaning no IPA, no
   example, or a current known language without a translation.
   - From that filter, the edit form runs in queue mode: Improve starts on its own, and the
     buttons are **Save & next** and **Skip**.
   - The study card gets an **Improve** button next to "Correct this word". It opens the edit form
     with Improve started, and Save or Cancel return to the study session.
6. **Pronunciation:**
   - IPA comes from Improve; it already shows in the list and on the revealed card.
   - Audio is a speaker button using the browser's built-in speech synthesis (no server, no
     cost). It is hidden when the device has no voice for the learning language.
7. **Non-goals:**
   - Bulk auto-improve without review.
   - Server-side text-to-speech.
   - Detecting a missing article without AI, which no rule can do because adjectives have none.

## Design

### Backend

- **`IWordLookupProvider.ImproveAsync(ImproveInput, target, known, ct) → List<TranslateCard>`**
  - `ImproveInput` holds plain text per field and per known language.
  - `ClaudeLookupProvider` gets its own system prompt, and the card is sent as JSON in the user
    turn.
  - The schema is `{ cards: [card + note] }`, reusing `CardSchema` and `HeadwordFields`, so the
    citation-form and IPA rules are shared with lookup and Translate.
- **Plain text for the model.** `WordImprover.ToPlainText` (Core):
  - turns block tags (`<br>`, `<hr>`, paragraphs, list items) into line breaks;
  - treats a raw newline in the source as the space it is on screen;
  - removes inline tags without a space, so `spis<b>er</b>` stays one word;
  - decodes entities, cleans each line like Translate input, and caps each field at 500
    characters without splitting an emoji;
  - so "at tage med" and its stray example arrive on separate lines.
- **Shaping:** `TranslateShaper.CleanCards(raw, known, maxCards)` is extracted from step 3 of
  `Shape`, with unchanged behaviour: plain-text term, clamped fields, meanings deduped and capped
  at 4, exact-term duplicates merged.
  - Improve caps the result at 3 cards.
  - No card at all → 502.
- **Existing-word matching:** `FindExistingWordsAsync` moves from `TranslateController` into an
  `ExistingWordFinder` service, which both controllers use.
  - Improve passes the word's own id as an exclusion, so a split card ("et sund") is never
    matched to the word being improved ("sund").
- **Endpoint `POST /api/lookup/improve`** in `LookupController`.
  - Body: the form's fields (SaveWordRequest-shaped, no tags) plus `excludeWordId`. Its
    translations use their own record, whose text may be blank and is capped like the other
    fields.
  - Response: `{ cards: TranslateCardDto[] }`.
  - Behaviour as the other AI endpoints: `lookup` rate limit, 503 when not configured, 502 on
    provider failure, 400 for an empty term. It persists nothing.
  - It takes the form content rather than loading the word by id, so unsaved edits count (the
    user fixes the term, then improves).
- **List order gets a tie-break:** `CreatedAt` desc, then `Id` desc. Imported words share one
  `CreatedAt`, so paging was not deterministic, and the queue cursor must follow what the list
  shows. The incomplete predicate is written once and shared by both endpoints.
- **`GET /api/words?incomplete=true`:** the filter is `Transcription == null || Example == null
  || (count of translations in known languages) < known.Count`, which EF translates. Other filters
  still apply.
- **`GET /api/words/incomplete/next?after={id}` → `{ wordId }`:** the next incomplete word after
  `after`, in list order (`CreatedAt` desc, `Id` desc).
  - Postgres orders the incomplete ids with `after` itself included, and the code picks the one
    after it. This avoids comparing Guids in .NET, whose order differs from Postgres's.
  - It wraps around to the start, skipping `after`, and returns null when nothing else is left.

### Frontend

- **Edit form** (`word-form.component.ts`):
  - In edit mode the AI button reads **Improve** and calls the new endpoint with the form's values.
  - The first card is applied: term, IPA, part of speech, gender, example and translations are
    replaced, Notes only when empty, tags untouched. Then the duplicate check runs.
  - A **saved snapshot** is taken when the word loads, and it drives the "Was:" hints.
  - The other cards render with `app-translate-card`, which gets an `<ng-content>` slot in its
    actions for the **Use for this word** button. Add and Study again work as on Translate, and
    `toSaveWordRequest` takes the tags as a parameter.
- **Query parameters on `/words/:id/edit`:**
  - `improve=1`: run Improve once the word and the AI status have loaded.
  - `returnUrl`: where Save and Cancel go. It is checked with `safeReturnUrl` and falls back to
    `/words`.
  - `queue=incomplete`: queue mode (auto Improve, Save & next, Skip). Leaving it goes to
    `/words?incomplete=true`.
- **Word list:** a **Needs improving** chip, also read from `?incomplete=true`. While it is on,
  edit links carry `queue=incomplete`.
- **Stale responses:** the form component is reused when only `:id` changes, and queue mode
  auto-improves, so an Improve answer for word A could land on word B.
  - Improve captures the word id and drops a result when it no longer matches.
  - A route change resets the snapshot, the other cards and the busy flags.
- **Study:**
  - The **Improve** button navigates with `improve=1&returnUrl=<the study URL>`.
  - The ungraded card stays due, so it comes back in the session, though not necessarily first.
- **Speech** (`core/speech.service.ts`):
  - `canSpeak(lang)` and `speak(html, lang)` over `window.speechSynthesis`.
  - Voices load asynchronously (`voiceschanged`), so availability is a signal.
  - A voice matches on its language prefix, after normalizing `da_DK` to `da-DK` (some Android
    builds report the underscore form).
  - Speaker buttons appear on the study card (prompt side for TargetToKnown, after reveal for
    KnownToTarget, so the prompt never gives the answer away) and in the word list.

## Phases and review depth

| Phase | Scope | Review |
|---|---|---|
| 1 | Provider method, prompt, schema, parse; `WordImprover`; `CleanCards` extract; `ExistingWordFinder`; endpoint; unit + integration tests | **Deep**: untrusted model output. **Gate:** about 25 real POC rows through the real API before any UI (see below) |
| 2 | List filter, next-word cursor, integration tests | One review |
| 3 | Edit form Improve, Was hints, other cards, specs | One review |
| 4 | List chip, queue mode, study entry, specs | One review |
| 5 | Speech service + buttons, specs | One review |
| 6 | Spec FRs, ADR-0015, README, CLAUDE.md, this record | Docs only |

**Phase 1 gate (real API).** Run messy POC rows through the endpoint and read the output:
- plain words (`en krop`, `berømt`) give exactly one card, because over-splitting would add noise
  to every queued word;
- a missing particle is added (`forklare` → `at forklare`, `paraply` → `en paraply`);
- junk terms come back clean (`vred  /vreːˀð/`, `at tage med<br><hr>…`), with the example moved out;
- Ukrainian in the `en` field is sorted into both languages correctly (`på bar`);
- phrases stay whole, with no drift to another headword (`en gang imellem`, `hvad betyder det`);
- `sund` splits into `sund` and `et sund`;
- note the latency per call, because queue mode pays it for every word.

Each phase leaves the build green: the backend phases add endpoints nobody calls yet, and each
frontend phase only adds UI.

## Pre-mortem

- **The model renames the term to another word.** The user sees the term change and its "Was:"
  hint before Save. The duplicate check warns when the new term exists elsewhere.
- **A different first card than the user meant** (the "sund" case is genuinely ambiguous):
  Use for this word swaps it in.
- **Queue loops on Skip:** the cursor is position-based, not "first incomplete", so Skip moves on.
  The wrap-around is intended: the queue is "all incomplete words".
- **A word stays incomplete after Save** (the user deleted the example): it stays in the filter,
  which is correct and harmless.
- **Rate limit.** Queue mode makes one call per word. At 20 a minute nobody reviewing by hand hits
  it, and a 429 shows the usual message.
- **No Danish voice** (desktop Windows without the language pack): the speaker button is hidden.
- **Cost:** one Haiku call per improved word, about the size of a translate call.
- **Speech on the phone** can't be proven by a mocked spec: an on-device check is part of the
  post-deploy verification.
