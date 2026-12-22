# Keypuncher: the full guide

A toy for an infant. Banging on the keyboard makes a persistent, slowly evolving landscape of
shapes and sounds; every letter key shows and says its letter (by sound) and a word, in Icelandic,
English or Bulgarian. A local LLM, running in Ollama on the family's Windows PCs, slowly turns the keys'
invented shapes into real animals, extinct animals, plants, vehicles and objects, and chooses how they
look and sound.

The architecture and tech plan was kept in a private
planning document. In short:

- **Reflex loop** (under 50 ms): a key press spawns something from the current palette and plays a
  note. No model runs here.
- **Director loop** (every 10 to 30 s): the LLM returns a JSON *recipe* (shape, colour, motion,
  synth patch) constrained to a schema. The app renders recipes with SkiaSharp and plays them with
  its own synth, so the model "draws" and "composes" without a diffusion model in the way.
- **Asset loop** (minutes, desktop only): SD-Turbo backgrounds and Stable Audio Open Small loops,
  generated ahead of time and cached.

A touch-only Android build for a phone, which asks the family computer's Ollama over Wi-Fi, is described in
[phone.md](phone.md).

## Layout

| Project | Purpose |
| --- | --- |
| `src/Keypuncher.App` | The .NET MAUI app (Windows): play page, grown-ups' page, recording page |
| `src/Keypuncher.Toy` | The reflex loop: what every key, mash and tap does; speech lookup; grown-up exit |
| `src/Keypuncher.Core` | World model, recipes, input events, keyboard geometry, mash grouping, built-in recipes, calm levels and art styles |
| `src/Keypuncher.Language` | Icelandic alphabet, Bulgarian phonetic key map, accent key, letter/number meanings, concept list, recording list |
| `src/Keypuncher.Rendering` | SkiaSharp scene and recipe shapes; embeds the Andika font |
| `src/Keypuncher.Audio` | Synth and mixer with volume cap and limiter, WAV files, recording clean-up |
| `src/Keypuncher.Storage` | The world in SQLite, recordings as WAV files, settings |
| `src/Keypuncher.Platform.Windows` | Keyboard hook (Icelandic layout forced), WASAPI output, microphone, Windows voices |
| `src/Keypuncher.Director` | The director: real-things prompts, schema, rules, fact checker, loop |
| `src/Keypuncher.Inference` | `ILanguageModel`, `ISpeech` |
| `src/Keypuncher.Inference.Ollama` | `ILanguageModel` over a local Ollama server with structured output |
| `tools/Keypuncher.Preview` | Plays a scripted session with no window and writes PNG frames and a WAV |
| `tools/Keypuncher.Sandbox` | Run the director against Ollama: a round of picks, or a score for the fact checker |
| `tools/Keypuncher.Voices` | The Piper voices: download them, make the sounds of unrecorded words, try a voice |
| `tests/` | xUnit tests; everything except the app and the Windows pieces also runs on Linux |

## Phase 1: the toy, no model yet

Needs the .NET 10 SDK with the MAUI workload (`dotnet workload install maui-windows`).

```powershell
dotnet test
dotnet run --project src/Keypuncher.App
```

In VS Code, open the repo folder, install the recommended C# Dev Kit extension, and press F5
(*Keypuncher (Windows)*): it builds the app and starts it under the debugger. Ctrl+Shift+B builds,
and *Tasks: Run Test Task* runs the tests. The toy covers the screen and VS Code can't be reached
while it is in front; use the grown-up exit below to get back.

- Every key answers at once: a creature or plant from that key's family (the same key always makes
  the same family), a note whose pitch rises from left to right, and for letters and digits the
  glyph, large. Three or more keys at once make one big burst instead.
- Letters are said by their sound, in one language per session: Icelandic most sessions, English or
  Bulgarian sometimes (Bulgarian through the phonetic key map). Letters show in small letters unless
  the grown-ups' page says capitals. If the child pauses, a word starting with that letter
  follows, with its picture. Digits make that many things and count them aloud.
- The accent key sparkles on its own and accents the next vowel (´ then a gives Á).
- Clicks and taps work too; three fingers make a burst. A tap on something already there wakes it with a little pop.
- When the play time is up, the goodnight waits for the child to pause (6 s without a press, at most
  3 minutes) and then puts things to sleep. Only play counts: time more than 20 s after the last press or
  tap does not, so a toy left running stays awake. After a goodnight, a rest as long as the play time
  makes the next press start a new session.
- **Calm level** (grown-ups' page): Baby, Toddler or Big toddler sets how many things stay on screen
  and move, and how they are drawn. Younger levels draw things bigger, with thicker dark outlines and
  fewer, fully saturated colours, because an infant's acuity and contrast sensitivity are a fraction
  of an adult's; see `CalmLimits` and `ArtStyle` in `Keypuncher.Core`.
- **Grown-up exit:** Ctrl+Shift+Q, or holding Esc for 3 seconds (a small ring at the top left fills as you hold), shows a short word at the top left;
  type it within 20 seconds to reach the grown-ups' page (languages, capitals, volume, calm level, recordings, fresh world, quit).
  On a touch screen, hold one finger in each of two opposite corners, or both corners of one short edge, for 3 seconds, with nothing else touching (the same ring
  fills); six shapes appear in a row and the top left names four of them. Tap those four in that order within 20 seconds.
  A palm or a child lying on the screen is too many touches, a slap is too short, a tap on any other shape ends the
  challenge, and the shapes move every time, so copying where a grown-up tapped does not work. Taps keep playing meanwhile.
- **Emergency exit:** hold the right mouse button down and click the left button 5 times within 6 seconds, anywhere on
  any screen. The keyboard goes back to Windows at once and the toy closes without the picture check after Quit (if it
  has not closed within 15 s, it ends its own process; the next start puts back what a killed run left). It is for when
  the toy is covered or the keyboard reaches nothing: on 2026-12-02 a child's keys put Windows into its Xbox full screen
  mode over the toy, the toy kept every key, and the word for the grown-up exit was hidden. Win+F11 then leaves the Xbox
  mode. A palm pressing both buttons, mashing and taps on a touch screen do not give it.
- **Xbox mode:** Win+F11 starts Windows' Xbox full screen mode by a route no keyboard hook can stop (the child's Right
  Win then F11 did, on 2026-11-26 and 2026-12-02). Turn it off in Settings > Gaming > Xbox mode. The toy logs at start-up,
  and the grown-ups' page says, whether it is off (an empty `GamingHomeApp` under
  `HKCU\Software\Microsoft\Windows\CurrentVersion\GamingConfiguration`).
- **Xbox Game Bar:** a Win key shortcut can also bring up the Xbox Game Bar (its overlay and recording bar) and the
  Xbox app past the keyboard hook (Right Win + Menu + AltGr did on 2026-12-06). While the toy runs it turns Game Bar
  off in this account's settings (`AppCaptureEnabled`, `GameDVR_Enabled`, the controller button), closes Game Bar
  whenever it finds it running and closes an Xbox app that started after the toy, looking twice a second. The
  settings are put back when the toy closes, or by its next start if it was killed. The log says each time it closed
  one, and the grown-ups' page shows a line.
- **Recording:** grown-ups' page, *Record voices*. Space starts and stops; each clip is trimmed,
  levelled, saved, played back, and the next one comes up. Left arrow redoes the last one.
  Until a clip is recorded the toy stays quiet for letters. A number or a word with no recording is said by a
  Piper voice (below), or failing that by a Windows voice if one is installed for that language.
- **Piper voices:** [Piper](https://github.com/rhasspy/piper) is a small speech program that runs on the processor,
  with Icelandic, English and Bulgarian voices. *Download the Piper voices* on the grown-ups' page (or
  `dotnet run --project tools/Keypuncher.Voices -- setup`) fetches the program and one voice per language, about
  220 MB, into `voices\`. From then on every number and word that has no recording gets a sound, made once at
  start-up or the first time it is needed and kept as `spoken\<lang>\<voice>\<word>.wav`. Those files are apart
  from `recordings\`, a recording always wins, and nothing here writes among the recordings. Letter sounds are
  not made: a voice says a letter's name, not its sound. The default voices are `is_IS-salka-medium`,
  `en_US-lessac-medium` and `bg_BG-dimitar-medium`; to change one, hear it first with
  `dotnet run --project tools/Keypuncher.Voices -- say is "sól" --voice is_IS-ugla-medium`, then set
  `"Voices": { "is": "is_IS-ugla-medium" }` in `settings.json`. The Icelandic voices come from the Talrómur
  recordings (CC BY 4.0).
- **Sticky Keys:** from start-up until the toy closes, Windows' Sticky, Filter and Toggle Keys shortcuts (Shift five
  times, right Shift held 8 seconds, Num Lock held 5 seconds) are off, so mashing cannot switch them on. Sticky Keys or
  Filter Keys already on at start-up is turned off and stays off afterwards, since a child's mashing is the likeliest
  cause. Nothing is written to the Windows profile; if the toy is killed, its next start puts the shortcuts back.
- The screen stays on during play, so a pause or the goodnight never ends at a dark screen or the sign-in;
  the grown-ups' page and quitting hand it back to the power plan.
- Data lives in `%LOCALAPPDATA%\Keypuncher` (`world.db`, `recordings\`, `settings.json`). Set
  `KEYPUNCHER_DATA` to another folder to share recordings between the child's account and yours.

To look at the toy without Windows: `dotnet run --project tools/Keypuncher.Preview -- --out preview --keys "sól 3 köttur"`. Add `--calls` to write every animal noise as a WAV instead.

Real animal calls: an animal with a file `%LOCALAPPDATA%\Keypuncher\calls\<slug>.wav` (the slug is the thing's name in lower case with hyphens, as for its picture: `red-fox.wav`, `puffin.wav`) makes that noise instead of the made-up one its drawing borrows, so a fox no longer says woof. The toy evens out its loudness, cuts it at 6 seconds and softens it at Baby. The files are made ahead of time (ElevenLabs sound effects, loudness evened out) and copied in; an animal with no file keeps the made-up call, or stays quiet.

Realistic pictures: a cut-out PNG or WebP (transparent background) named after a real thing, such as
`sable-antelope.png`, in `%LOCALAPPDATA%\Keypuncher\pictures` replaces that thing's stock shape step by step as the
child meets it: three meetings as its shape, three as its silhouette in its palette colour, three in a few flat
colours (snapped to the level's palette at Baby and Toddler), then the picture itself with a pale rim and an outline.
A meeting is the thing appearing, at most once every 20 minutes, so the ladder is climbed over separate plays; a
thing keeps the rung it was born at, and the next one born shows a promotion. Baby stops at flat colours. Meetings
are kept in `meetings.json` in the same folder; delete or move a picture to put the stock shape back. Pictures are
read and drawn on a background thread and the folder is looked at again whenever it changes, so a picture written
during play is used by the next thing born; write it under a temporary name (no `.png`) and rename it into place.
`--pictures DIR` makes Preview write a sheet of every picture in DIR at each stage and calm level (with a drawn
sample when DIR is empty).

Pictures of real things: when the director picks a real thing, the toy fetches a photo of it in the background
(Wikipedia's lead image, Wikidata's image, iNaturalist for animals and plants, then the next pictures in the article;
maps, skeletons, logos, drawings and tiny files are turned down), cuts the subject out on the CPU with a small
background-removal model (ISNet, with BiRefNet-lite as a second try), and writes `<slug>.png` into the pictures
folder with `<slug>.json` beside it: the real name, where the photo came from, who took it and under what licence.
Nothing leaves this computer and play never waits on the network; a thing with no picture yet simply keeps its
stock shape, and the wanted list (`wanted.json`) remembers it. The two cut-out models (about 400 MB, in
`%LOCALAPPDATA%\Keypuncher\models`) are only downloaded when a grown-up asks, from the grown-ups' page or with
`dotnet run --project tools/Keypuncher.Pictures -- model`; until then photos are kept under `raw/` and cut out later.
The grown-ups' page lists every thing with its pictures (see below), has a "Try another" for a wrong one, and
a switch that turns fetching off. `tools/Keypuncher.Pictures` also has `wanted`, `fetch`, `recut`, `hide`, `show`,
and `dryrun`, which runs every real thing in `world.db` and the director's bench sets through the fetcher into a
folder of its own and writes a report of what photos cover and which things are gaps.

A thing can have more pictures than the one in play. When another picture takes a picture's place ("Try another", a
refetch or a redraw by the image model after a failed check, or a grown-up's own file), the old one is kept under `more\<slug>\` by its number (`1.png`, `1.json`, `raw\1.jpg`,
`thumbs\1.png`); the number is in each picture's sidecar (`id`) and never changes. What the grown-ups chose for a
thing is kept in its card, `things\<slug>.json`: what is drawn on each rung of the realism ladder (`auto`, `shape`,
`skip` or `picture:N`; the photo rung takes only `auto` or a picture), whether it climbs the ladder (`auto`, `ladder`,
`real`), its kind when the director filed it wrongly (the photo search then uses the grown-up's), and its word in each
language. A thing with no card is treated as before, and the cards live with the pictures rather than in `world.db`
so that a fresh world does not clear them. A picture a grown-up chose for a rung is never taken out of play by the
check, only flagged. `tools/Keypuncher.Pictures` has `things [slug]` to list pictures and choices, and
`choose <slug> <rung> <choice>`, `choose <slug> climb ...` and `choose <slug> category ...` to set them; the thing
can be given by its name as well as its slug. A card that cannot be read (damaged, or edited by hand into something
that is not JSON) counts as none, and is copied to `things\<slug>.json.unreadable` before a save writes a new one;
parts a hand-edited card leaves out or sets to null read as nothing chosen.

Play draws by the cards. The rung is found as before (meetings, or the photo at once for a thing that does not
climb, capped by the calm level, which no choice can lift), then the card is applied: a skipped rung is passed over
to the next one up within the cap, or failing that the nearest below; a rung set to `shape` keeps the drawn shape;
a rung set to `picture:N` is made from that picture, and from the picture in play if that file has gone. The shape
rung takes only `auto` or `skip`. The toy holds the choices in memory and reads the cards when it starts and when
the grown-ups' page closes, so a choice made with the console tool while the toy runs shows after a visit to that
page. `tools/Keypuncher.Preview --pictures` draws its sheets by the same cards and labels each chosen rung, and
`PictureLibrary.RenderRung` draws one rung of a thing by itself for the grown-ups' page.

The grown-ups' page shows all of this as one list (`PicturesPanel`): a row for each thing with a picture, a kept
picture, a wanted entry or a card, and for each of the toy's starter things, newest first, with a filter ("needs a
look": failed the check, hidden, or no picture yet) and a search by name or word. Each row draws the four rungs as
the child sees them at the calm level the page's picker shows (the list follows the picker and the language sliders
at once, before they are saved), with a green edge on the rung drawn now and the rungs the level does not
reach shown pale. Tapping a rung opens a strip under the row with everything that can be drawn there, each as it
would look: left to the toy, each of the thing's pictures, the drawn shape, or the rung skipped; the choice is
written to the card at once. The row also has "Try another" (or "Find a picture"), Hide or Show, the thing's kind,
whether it climbs, and "Add from a file": a grown-up's own picture, taken as it is when its background is already
clear (at least a tenth of it see-through, and half of its edge) and cut out by the same models otherwise, put in
play with the picture it replaces kept. "Try another" and "Add from a file" wait for each other, and a check's
verdict is dropped when another picture took the place of the one it looked at. A picture added this
way (`"source": "Hand"` in its sidecar) is, like a chosen one, never taken out of play by the check.

Beside the rungs each row has the thing's word in every language play uses (a language with weight 0 is left out):
a box to type it in, saved to the card when the box is left (a fetch that lands while a word is being typed redraws
the list only once the box is left), and Record, play and Delete for the spoken word, which
is trimmed, levelled, saved and played back as on the recording page. The clip is
`recordings\<lang>\words\<slug>.wav`, so a starter thing's earlier recording is the same file; for a starter thing
the toy's own word shows until a grown-up writes another. Changing a word leaves its recording alone and says so,
since only a grown-up can tell whether it still fits. The recording page's list (`ClipCatalog.For` with the
cards' words) includes these words too, for recording many in one sitting.

Play uses these words (`ToyEngine.ThingWords`, fed from the cards through an in-memory `WordBook` that is read again
when the grown-ups' page closes). A real thing with a word in the session's language is named the first time it
appears in a session, and once more if the session's language changes: when the director shows it, at once; when a key or a tap makes it, after the same short pause
a letter's word waits, in place of that letter's word. The word is shown by the thing and said, in the grown-ups'
recording if there is one. A letter can also bring the word of a real thing some key makes now, with that thing as
its picture. The "Show and say your words" switch (`SayThingWords`) turns both off. A word written for one of the
starter things is a correction to the toy's own and always counts.

The gaps (about one thing in sixteen: a ball, a sailboat, a plant with no photo on Commons) are drawn by a local image
model, Z-Image-Turbo through stable-diffusion.cpp, which the bench showed draws common things cleanly on a white
background but mistakes rare species for a familiar relative, so it only ever draws what the photo sources gave up on.
It takes the graphics card for half a minute a picture, so the toy never runs it: `tools/Keypuncher.Pictures` has
`generate`, `check` (shows every picture to gemma3 through Ollama, which first describes what it sees in a sentence and
then answers a short count/is-it/whole verdict; the pass is decided in code from both, since the model's own yes/no
passed "two white mice" and "a skeleton of a parasaurolophus", and forcing JSON on the first answer ruined the
description; a failed check is flagged on the grown-ups' page, never hidden) and `nightly`, which fetches, generates and checks in turn and
is meant for a scheduled task that stops before anything else wants the card. They refuse to start while the toy runs
and unload whatever Ollama holds first. `sd-cli.exe` and the three weight files (about 6.7 GB: the Z-Image-Turbo GGUF,
the Qwen3-4B text encoder GGUF and FLUX's `ae.safetensors`) live under the folder `--sd DIR` or `KEYPUNCHER_SD` names,
`sd\` and `models\` inside it; the toy downloads none of them. A made picture's sidecar records the model, weights,
prompt and seed, and its credit line on the grown-ups' page says so.

The toy draws gaps itself too, while it sleeps after its goodnight or on the grown-ups' page: once the picture check
is done it asks Ollama to let go of its own models, draws up to four things the photo sources have given up on, and
holds each drawing out of play until the picture checker has passed it. It looks for the image model under
`KEYPUNCHER_SD`, then `sd` in the data folder, then a `keypuncher-sd` folder beside the program or any folder above it.
Nothing is drawn while another job's model is on the card, or for a name the encyclopedia has no article for.

What the keyboard can and cannot do while the toy runs:

- In play every key is kept from Windows, also while another window has come in front (the toy then asks for its
  window back and writes which window it was in keypuncher.log). If play stops taking keys for 3 s (the toy hangs),
  ordinary typing goes to the window in front again.
- On the grown-ups' pages and in the small window after Quit, typing works, but the keys Windows itself acts on stay
  off: the Win key and every Win shortcut (Start, Game Bar Win+G, the Xbox full screen experience Win+F11 (which still gets through: see Xbox mode above), Win+Tab,
  Win+D, Narrator, Magnifier, the Copilot key), Alt+Tab, Alt+Esc, Alt+F4, Alt+Space, Alt+Shift (input language),
  Ctrl+Esc, Ctrl+Shift+Esc, the menu key, Print Screen, and the volume, media, browser, mail and sleep keys.
- The Sticky, Filter, Toggle and Mouse Keys and High Contrast shortcuts are off from start-up until the toy closes,
  and put back by the next start if the toy was killed. Touch swipes in from the screen edges are off over the toy's
  window while it is full screen.
- No program can stop Ctrl+Alt+Del, the power and sleep buttons on the case, keys a keyboard handles itself (Fn
  combinations on laptops), or a key that reaches Windows while the toy is held up for over a second (Windows then
  passes keys on by itself; keypuncher.log notes a key that reached the hook late). Win+L is turned off by a setting
  that needs a one-time admin permission (grown-ups' page).

Quit does not cut this work short. If pictures are still being checked when a grown-up chooses Quit, the toy's window
shrinks to a corner of the screen, typing and Win+L go back to normal at once (the Win key, the other system
shortcuts and the Sticky, Filter and Toggle Keys shortcuts stay off until the toy closes, in case the child is still at
the keyboard), and the check and the drawing
carry on for up to 15 minutes; then the toy closes by itself. "Close now" in that window stops at once, and what was
not finished waits for the next time.

When the screen is not drawn for a second or more during play, `director.log` and `keypuncher.log` say so while it
lasts ("nothing drawn for 1.2 s") and when it ends ("drawing was paused for 21.5 s"), with what the drawing thread was
doing, any model call under way, the picture work, and the card's free memory.

## Phase 2: the director

With [Ollama](https://ollama.com) running and `ollama pull qwen3:4b` done, the toy's director keeps the
model busy with two jobs, one request at a time. Every 2 / 1 / 0.5 minutes of play (Baby / Toddler / Big
toddler), starting 30 s in, it turns one key family into a real thing, which appears once on its own the
moment it is chosen and from then on whenever its key is pressed. Every 3 / 2 / 1.5 minutes it moves
the scene a step (see below), the first a minute into play; a journey always goes somewhere that looks
different, since the backdrop is all a journey changes. Every request and what came of it is written
to `director.log` in the data folder, as well as listed on the grown-ups' page. **Test mode** (a switch on the grown-ups' page) runs both jobs back to back as fast as the model answers, writes the latest choice at the top of the screen, fades scenes in over 3 s and skips the goodnight. The twelve invented families at the front of the palette
(puffbird, petalpop and so on) go first, one by one; a family keeps its kind, so a plant key stays a plant
key, and the real animals after them never change. A thing that really grows into something (tadpole,
caterpillar, acorn) later becomes it. Without Ollama nothing changes and the toy plays as before.

Only real things are allowed, and that is held in three layers:

1. **Prompt and schema.** Each request names one category (animal, extinct animal, plant, vehicle,
   object) and a place drawn at random (a pond, the Ice Age, a building site). The schema allows only that
   category and the shapes it could be. The model gives an ordinary English name and one fact before it draws.
2. **Rules** (`RealThingRules`): story words (dragon, unicorn, fairy, monster and so on, with real
   exceptions such as komodo dragon and gila monster), group words (dinosaur, flower), names that are not plain English, a shape that cannot
   be the thing (a dinosaur-shaped bus, a T. rex-shaped crocodile), a plant in a creature family, and
   repeats are refused. Names with their own drawing (cow, woolly mammoth) always get it. Faces only go on
   animals.
3. **Fact check** (`FactChecker`): a second, cold call that sees only the name and life-stage claim, says
   whether it is real ("unsure" is a no) and names its kind itself (alive today, extinct, plant, vehicle,
   object), which must match the pick, so a puffin offered as an extinct animal is refused. It is the same
   small model, so the check is not independent; the grown-ups' page lists every pick with its fact so a
   person can spot what gets through.

### The scene

The backdrop is a `Scene`: a real place (named for grown-ups, such as "Reynisfjara, Iceland"), one of eleven
landscapes (meadow, farm, forest, jungle, mountains, beach, lake, desert, savanna, snowy hills, lava field),
a time of day (dawn to evening; the goodnight is the only night, and each play session starts at the hour the clock shows) and the weather (clear, cloudy, rain, snow,
fog, a rainbow). The loop chooses the kind of step (a journey from the starting meadow and after three steps at one place, otherwise mostly a weather change or the time moving on; a small model left to choose only moves the clock) and the model chooses the weather or where to go. Each step is held to the real world:

1. **Prompt and schema.** The time of day may only stay or move on; a rainbow is offered only after rain.
   A weather step must change the weather, a journey must go somewhere new that looks different (a new landscape). Half of the later requests for an animal or plant ask for one really found at the scene's place.
2. **Rules** (`SceneRules`): no snow in deserts, jungles or the savanna, a new landscape needs a new place,
   not all three things at once, no going back to one of the last eight places.
   A journey offers five well-known real places with another landscape than here (Icelandic and Bulgarian ones among them, `KnownPlace.All`); if all three tries miss, it goes to one of them. A kind of country with a country after it ("Savannah, Botswana") is not a place.
3. **Place check** (`PlaceChecker`): a new place goes to a second, cold call that sees only its name, must
   say it is real, lists the landscapes found there itself (the claimed one must be among them) and, for
   snow, must say snow falls there.

Every scene keeps the brightness of the calm level's own sky and hills and only takes on their hue
(`SceneGround`), so the Art Rules' contrast holds in all of them; the weather is drawn still, and a new
scene fades in over 30 / 20 / 15 s. `dotnet run --project tools/Keypuncher.Preview -- --scenes` writes a
contact sheet of every landscape per calm level.

The names and facts are never shown or said to the child; the child's words still come only from the concept
list. Settings: the grown-ups' page has a switch, `KEYPUNCHER_MODEL` picks another model and `OLLAMA_HOST`
another server.

**The models must be in Ollama.** When the toy starts it asks Ollama which models it has (`OllamaModels`). If
the model for real things or the one that checks pictures is missing, a page before play says so and offers to
download it through Ollama (`/api/pull`, the same as `ollama pull`), or to play without. Under **Models** on
the grown-ups' page either model can be changed to any other Ollama has (the picture checker's list only shows
models that can see); the choice is saved in `settings.json` and wins over `KEYPUNCHER_MODEL`. A missing model
is listed there with a download button too. Before this, a play after both models had been removed from Ollama
got 404 on every request and only the log said so.

**Another job that uses Ollama can be paused while the toy runs.** Ollama holds one model at a time on a small
card, so a long job of your own (a model benchmark overnight, say) leaves the toy with no model. Name the job in
`settings.json` under `PauseWhileRunning`, and the toy runs its pause command when it starts (before it loads its
own model) and its resume command at the very end, after the pictures checked behind the small window that
follows Quit, but only if the toy was what paused it:

```json
"PauseWhileRunning": {
  "Name": "model tournament",
  "Program": "pwsh",
  "PauseArguments": "-NoProfile -File \"C:\\jobs\\Control.ps1\" -Action Pause -Hold -Now -Wait -WaitMinutes 1",
  "ResumeArguments": "-NoProfile -File \"C:\\jobs\\Control.ps1\" -Action Resume -NoStart",
  "PauseFlag": "C:\\jobs\\logs\\PAUSE",
  "PauseTimeoutSeconds": 90
}
```

The pause command should return once the job has let go of Ollama. `PauseFlag` is optional: the file the job's
own pause writes. If it is there when the toy starts, someone else paused the job, and the toy leaves it alone; at
the end the toy resumes only if the file is still exactly as its pause left it. Without it, exit code 0 from the
pause command means the toy paused the job. What the toy paused is noted in `other-job-paused.json` in the data
folder, and a hidden Windows PowerShell watcher resumes the job when the toy's process ends, however it ends, so a
killed toy does not leave the job paused; if even that is missed (a restart), the next toy takes the pause over and
resumes the job at its end. Every step is in `director.log`.

Anything else that talks to Ollama while the toy runs (a script started by hand or by a coding assistant, say) is
paused without being named: every two seconds the toy looks for programs with a connection open to Ollama's port,
suspends each one whole, and resumes it when the toy closes; it carries on where it was. Ollama itself, Windows,
browsers, editors and coding assistants, and virtual machines are never paused, and more program names can be added
with `"NeverPause": ["mytool"]`. What is paused is noted in `ollama-users-paused.json` and resumed by its own hidden
watcher if the toy is killed, or by the next toy to start. `"PauseOtherOllamaUsers": false` turns this off.

### What the bench chose (5-6 Nov 2026)

The reliability bench (`dotnet run --project tools/Keypuncher.Sandbox -- bench`, steps in
`tools/Keypuncher.Sandbox/Run-Bench.ps1`, summaries in `bench-results/`) settled these:

- **The author is shown three example answers** (variant A2, now part of `PromptVariant.Baseline`; `plain` is the
  prompt without them). On qwen3:4b the checker agreed with 65% of its picks against 51% before, at about half the
  time a pick (3.7 s median against 6.8 s). Putting the schema in the prompt (A1), a gentler checker (A4), orders in
  the user prompt (A8) and all of them together scored 44-53%.
- **The checker prompt is unchanged.** It is right on 96% of the labelled names and lets 7% of made-up ones through;
  the gentler one refused 7 in 100 real things. Its one steady blind spot was "unsure" on ordinary vehicles and Ice
  Age animals (a jeep, a hydrofoil, a woolly rhinoceros), so those names pass unasked (`RealThingRules.WellKnownKind`),
  and a vehicle and an everyday object count as each other, since the checker calls a boat either.
- **A place in a name is kept.** The bench's first reading was to strip "slovenian" or "lake bled" from a pick;
  hand-checking the picks showed many such names are real kinds (iceland poppy, icelandic horse, desert rose), and
  the child never sees the name. The place comes off only for the repeat check (`RealThingRules.PlaceKey`).
- **qwen3:4b stays the one model.** It is the best checker that fits the 1060's 6 GB. qwen3:8b checks better (97%)
  and llama3.1:8b picks well, but neither fits and both take 9-16 s a pick. llama3.2:3b writes better picks (79-81%
  with qwen3:4b judging) but checks worse (23% of made-up names let through), and Ollama will not keep it and
  qwen3:4b loaded together on this card, so splitting author and checker would reload a model on every request.
  phi4-mini and gemma3 refuse most real names as checkers.
- **Thinking stays off.** With it, qwen3:4b's checker went from 96% to 97% right but from 1.8 s to 23 s a call.
- **The habitat question moved into code.** Asked whether a thing is found at a place, every model and prompt let
  41% or more of wrong pairs through (a shark at Lake Bled): they answer about continents and climates. The model is
  now also asked whether the thing lives in the sea, in fresh water, on land or in the air, and `Habitat` holds that
  against the scene's landscape; the toy's own sea shapes settle it without asking.

```powershell
dotnet run --project tools/Keypuncher.Sandbox -- picks qwen3:4b 12   # restyle all twelve families, print each try
dotnet run --project tools/Keypuncher.Sandbox -- check qwen3:4b      # score the checker on real and made-up names
dotnet run --project tools/Keypuncher.Sandbox -- scenes qwen3:4b 12  # walk the scene through twelve steps
dotnet run --project tools/Keypuncher.Sandbox -- places qwen3:4b     # score the place checker on real and made-up places
```

## Phase 0 on the desktop

Needs the .NET 10 SDK, [Ollama](https://ollama.com) and the Icelandic keyboard layout installed.

```powershell
ollama pull gemma3:4b
ollama pull qwen3:4b

dotnet test
```

Phase 0 gates, from the plan:

- [x] The desktop returns a valid pick in under 5 s median (qwen3:4b, 3.7 s; `Keypuncher.Sandbox bench`, Nov 2026).
- [ ] Every key on the Icelandic layout reports the right character, including Ð Þ Æ Ö and the
      accent dead key, and Win / Alt+Tab / Alt+F4 are swallowed (the toy's own hook in
      `Keypuncher.Platform.Windows`; keypuncher.log lists the key map at start-up).
- [ ] SD-Turbo timing on the GTX 1060 (not yet scripted; see the plan).
- [x] Piper's Icelandic voice (Salka) runs offline, as do an English and a Bulgarian one (`tools/Keypuncher.Voices`).
