# Local testing recipes

Checks beyond `dotnet test` and `ng test`: real-AI prompt checks, a browser end-to-end run, and
debugging what the app actually did. Scripts for these are throwaway; put them in the scratchpad,
not in the repo.

## Running the stack

- Dev DB: `docker compose up -d db` (Postgres on `localhost:5433`; start Docker Desktop first if
  `docker info` fails).
- API: `dotnet run --project AnkiLearner.Api` from `backend/` → `http://localhost:5080`.
  Redirect its output to a file (`> api.log 2>&1`) and run it in the background.
- Frontend: `npm start` from `frontend/` → `http://localhost:4200` (it proxies `/api`).
- **A running API locks `bin/`.** `dotnet build` then fails (MSB3021/MSB3027), and
  `dotnet test --no-build` quietly runs the **old** binaries and reports green. Stop the API before
  building or testing, and check that the build said `Build succeeded`.
- Test accounts pile up in the dev DB (`…@test.local`). Leave them; they're harmless.

## Real-AI prompt checks

Use these when changing a prompt in `ClaudeLookupProvider`. Fake-provider tests can't show prompt
quality.

- **Key:** `dotnet user-secrets list --project backend/AnkiLearner.Api` shows whether
  `Anthropic:ApiKey` is set (don't print it).
- **Rate limit:** the shared `lookup` budget is 20 calls a minute per user. For a batch, start the
  API with `RateLimiting__LookupPerMinute=200 dotnet run …`.
- **Test data:** use the DanishLearner proof-of-concept's real AnkiDroid words, which are messy in
  every way that matters:
  - the term carries IPA or an example;
  - Ukrainian sits in the English field;
  - the article or "at" is missing.

  They live in `C:/Projects/DanishLearner/src/danish.db`, table `Words`, columns `Danish` and
  `English`. Open the file read-only, using a Windows path in the URI:
  `sqlite3.connect('file:///C:/Projects/DanishLearner/src/danish.db?mode=ro', uri=True)`.
- **Flow:**
  1. `POST /api/auth/register` a throwaway user.
  2. `PUT /api/courses/da` with `{ knownLanguages: ['en', 'uk'], dailyNewLimit: 20 }` (a new
     account starts with a Danish course). For another language, `POST /api/courses` with its
     `languageCode`, and send `X-Learning-Language: <code>` on the calls that follow.
  3. Call the endpoint for each row, about 4 at a time.
  4. Print the cards and the latency.
- Start Python scripts with `sys.stdout.reconfigure(encoding='utf-8')`, because the console
  codepage can't print æøå or Cyrillic (`python -I` ignores `PYTHONIOENCODING`).
- **What to look for:**
  - A plain word gives one card.
  - The citation form is added (`forklare` → `at forklare`).
  - Junk is moved out of the term.
  - Phrases stay whole.
  - A homograph splits only when the card really mixes words.
  - Notes don't talk about the flashcard.

  Run each borderline case several times, because answers vary between runs. For example, in 6 runs
  `sund` "sound, food, well" stayed one card every time, while "healthy; strait" split every time.
  `docs/decisions/word-improve.md` records a full gate.

### A provider call with no endpoint, or comparing models and efforts

In context sentences are only written by a background service, so there is no endpoint to call.
Comparing models or efforts also needs the token usage, which the provider doesn't return.
`docs/decisions/fill-the-gap.md` records the gate this recipe produced.

- **A scratch console project** in the scratchpad:
  - It references `backend/AnkiLearner.Infrastructure/AnkiLearner.Infrastructure.csproj` by
    absolute path.
  - It rebuilds the provider's request from its public static builders
    (`BuildContextSystemPrompt`, `BuildContextSchema`, `BuildContextUserMessage`,
    `BuildOutputConfig`).
  - It calls `client.Messages.Create` itself and reads `response.Usage` to get the cost. Then it
    runs `ParseContextResult` and `ContextSentenceShaper.Shape` like the app.
- **Passing the key without printing it:**
  `export ANKI_GATE_KEY="$(dotnet user-secrets list --project backend/AnkiLearner.Api | sed -n 's/^Anthropic:ApiKey = //p')"`.
- **Run the settings side by side** (`cmd A & cmd B & wait`), each writing JSON. Print a compact
  view with the gap marked, and read every sentence.
- **Judge for real:**
  - Check any doubtful form in a dictionary before you claim "no errors". The gate's first claim
    missed `hindbæret` (correct: `hindbærret`).
  - One run per setting is a small sample. Before deciding on a difference of one or two errors,
    run a second, fresh set of words (another random seed).
- **Price per token misleads:** compare the measured output tokens. Haiku 5.5 thinks longer, so
  it used about 3× Opus 5.5's output tokens at `low`. Opus came out ~16× dearer, not 40×.
- **Smoke-test the app's own path once:** construct `ClaudeLookupProvider` with default
  `AnthropicOptions` and call the real method on two words. That proves the configured
  model/effort defaults work.

## Browser end-to-end

The Claude-in-Chrome extension isn't always connected. Python Playwright is installed and drives
the installed Chrome, so no browser download is needed:

```python
from playwright.sync_api import sync_playwright, expect
with sync_playwright() as p:
    browser = p.chromium.launch(channel='chrome', headless=True)
    page = browser.new_page(viewport={'width': 390, 'height': 844})  # phone-first app
    page.goto('http://localhost:4200/login')
    page.get_by_label('Email').fill(email); page.get_by_label('Password').fill(password)
    page.locator('button[type="submit"]').click()
```

- **Wait for transitions, not states.** After a navigation, the old page can still satisfy a
  check. An "IPA filled" check passed on the previous word. While Improve runs the edit form is
  locked, so wait for `expect(term).to_be_disabled()`, then `to_be_enabled()`.
- **Log writes** to catch side effects, for example a button that also submits its form:
  `page.on('request', lambda r: writes.append(f'{r.method} {r.url}') if r.method in ('PUT', 'POST') else None)`.
- **Speech:** headless Chrome has no voices, so the speaker buttons stay hidden. To test them,
  stub `window.speechSynthesis` with a `da-DK` voice in `page.add_init_script(...)`. Real audio
  can only be checked on a device.
- Take screenshots at 390 px and look at them. Full-page screenshots reflow the page, so take
  them after an interaction, not just before a click.

## What did the app actually do?

The API doesn't log requests, but in Development EF Core logs **every SQL command** at
Information. With the API's output in a file, `grep -n 'UPDATE "Words"\|INSERT INTO "Words"'`
plus the queries around each match rebuilds the order of saves, lookups and queue steps. That is
how an unexpected save during an E2E run was traced to a real bug: a card button inside the edit
form submitted the form.
