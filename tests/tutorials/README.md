# Quick start videos

Records the Sync and ORBIT videos on made-up data only, with a spoken tour, quiet music and a `.vtt`.

One command, from the repo root, with PostgreSQL and the voice server running on your machine, and ffmpeg and ffprobe on PATH:

```powershell
foreach ($p in 'backend/SamSync.Api', 'backend/SamSync.Automation', 'backend/Admin.Api', 'orbit/src/Orbit.Web') { dotnet build $p -c Release }; foreach ($f in 'frontend', 'tests/e2e') { npm.cmd ci --prefix $f }; npm.cmd run build --prefix frontend; npx.cmd --prefix tests/e2e playwright install chromium; $env:TUTORIAL_VOICE_URL = 'http://127.0.0.1:8880'; node tests/tutorials/record.mjs sync
```

- `node tests/tutorials/record.mjs` with no name makes both videos. The ORBIT one is on hold and does not pass yet.
- `... record.mjs sync hot cases` records only those scenes. `--walk` rehearses without recording and keeps a picture after each line. `--audio` remakes only the sound over the video already made.
- `TUTORIAL_VOICE_URL` is a local Kokoro server (OpenAI-style `/v1/audio/speech`). Without it the video is silent. The voice and speed are at the top of `audio.mjs`.
- `TUTORIAL_DATABASE_URL` is any database on a local server, default `postgres://postgres:ci-only@localhost:5432/postgres`. The recorder drops and makes `sync_tutorial_live` and `sync_tutorial_demo`, and drops them again at the end.
- Ports 5000, 5066, 5100, 5173 and 5380 must be free. A take is about 15 minutes.

The words and the actions are in `sync.mjs` and `orbit.mjs`, and the customers they use are in `story.mjs`. Keep `docs/tutorials/` in step.

It writes to `Videos\Sync tutorials` in your home folder: the `.mp4` with chapters, one clip per chapter, `.vtt`, `.timeline.json` and `-stills-N.png` contact sheets. Nothing goes into the repo.

It fails if a page logs a console error, a scene's element is missing, "Admin" or a real person's name is on a page, the voice stops for over 2.5 s, or the length is wrong (Sync 4.5 to 7 minutes), or a picture is still for over 6 s. That does not check what the pictures look like: **look at the contact sheets** first.
