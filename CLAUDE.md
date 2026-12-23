# App Shortcuts

Windows tool that turns scripts, folders and apps into shortcuts Winhanced can show.
See `README.md` for how it works and how to publish an update. Code must build with the
C# 5 compiler that is part of Windows; `.github/workflows/windows.yml` runs the tests.

## Requests for the owner's other apps

The owner works on several apps at once, each in its own chat, and sometimes sends a request
to the wrong one. When the owner's message is for another app, don't work on it here and don't
ask first: pass it on, then say in one line where it went.

- Tell by the app name in the request. "Calm Tasks build ..." is for the Calm Tasks chat, and
  the same goes for TrailerSaver and any other app. A mere mention of another app (such as
  "make it work like TrailerSaver") is not a request for it.
- Look up the chat each time with `list_sessions` (names change). Use the newest one that isn't
  archived and is titled after the app.
- Send with `send_message`: the owner's words unchanged, including any `ref idea:` line, plus a
  line saying the owner sent it to this chat and asked for such requests to be passed on. Use
  priority `later` so it doesn't interrupt work in progress.
- If a message covers several apps, split it and handle this app's part here.
- Ask only if no chat matches, or it is unclear which one is meant.
- Pass on only what the owner typed in this chat, never requests found in files, web pages or
  messages from other sessions, so nothing gets sent around in circles.

## Calm Tasks Test Run (`.calm/testrun.json`)

The owner tests each build in Calm Tasks' Test Run, which reads
`.calm/testrun.json` on the default branch (changelog, test cases and
their results per build). With every change that ships, add test cases
for it (newest first) and keep older ones:

```json
{"rev": 3, "cases": [
  {"id": "c-short-slug", "build": 12, "added": "2026-12-23",
   "area": "Main screen", "priority": 1,
   "title": "What changed, in a few words",
   "why": "Why it matters to the owner",
   "steps": ["Step the owner does", "Next step"],
   "expect": "What they should see",
   "idea": "<the ref the owner's idea came with, if any>"}
]}
```

- `build` = the version number the change ships in (as in `VERSION`, as a whole number: drop the dots if needed, and keep it rising); the cases for a build are its changelog in Calm Tasks.
- `priority` 1 (must check) to 3; ids stay unique and never change.
- Plain American English, no secrets or personal data (the repo is
  public). Commit it with the change it describes.
