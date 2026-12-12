# PC-RUN-CONTROL-20261212.md — Unit 3b: Ctrl+A whole-session + prompt-prefix copy

Date: 2026-12-12. Harness: test/ControlTest/ControlTest.exe (hidden form,
real TerminalControl, pipe-mode pwsh, never shown, never foregrounded).
SetErrorMode(SEM_FAILCRITICALERRORS | SEM_NOGPFAULTERRORBOX) first, so no
fault dialog can pop while Penny works in ACID.

## Why this test exists

Penny, Dec 12 ~10:10 EST: Ctrl+A must select ALL of it — not just what
is displayed, the ENTIRE session all the way to the top, back to when
the tab opened. Penny, Dec 12 ~10:11 EST: copy-paste must include the
WHOLE line, prompt and all — the "PS C:\Users\..." prefix on every line
that has one. Penny, Dec 12 ~10:11 EST (the why): the prompt prefix is
how she tells what directory she is in — directory context, not
decoration. In pipe mode the app owns the scrollback buffer, so the
whole session stays in the buffer (scrollback unbounded — the only
_scroll back clear is the shell's own mode-3 clear-screen) and Ctrl+A
selects the whole session buffer.

## What the harness does

Drives the real TerminalControl through its real input path (InputChar
+ SubmitInputLine), then checks the PUBLIC copy surface (SelectAll +
GetSelectedText + CopySelection + Clipboard):

1. Wait for first prompt, run `echo CTRL_A_FIRST_MARKER`.
2. `cd C:\Users\llm_development` (prompt prefix must change with it).
3. `1..200 | ForEach-Object { "LINE_$_" }` — 200 lines, far more than
   the ~45 visible rows, so most land in scrollback.
4. SelectAll, GetSelectedText, CopySelection, Clipboard.GetText.

## Run 1 — 10:14:05 EST, ControlTest.exe 208,440 B sha256 3ac049d1...

```
CONTROL-TEST STARTED 2026-12-12 10:14:05
ControlTest: hidden form, real TerminalControl, pipe-mode shell.
handles created form=1056390 control=590630
waiting for first prompt (30 s)...
first prompt seen
typed+submitted: echo CTRL_A_FIRST_MARKER
prompt back after marker
typed+submitted: cd C:\Users\llm_development
prompt back after cd
typed+submitted: 1..200 | ForEach-Object { "LINE_$_" }
prompt back after 200 lines
selected chars=2144 lines=205
first line: PS C:\Users\llm_development\finn-hands> echo CTRL_A_FIRST_MARKER
last line: PS C:\Users\llm_development>
prompt lines (start with 'PS '): 4
CopySelection returned=True clipboard chars=2144 clipboard==selected=True
PASS: selection covers >= 200 lines (scrollback included; visible screen is ~45 rows)
PASS: first line of the session is the prompt
FAIL: at least 5 prompt lines in the selection
PASS: marker line CTRL_A_FIRST_MARKER present
PASS: LINE_200 present (last of the 200 emitted lines)
PASS: post-cd prompt prefix 'PS C:\Users\llm_development>' present (directory context in the copy)
PASS: last line is the current prompt
PASS: CopySelection puts the identical literal text on the clipboard
CONTROL-TEST VERDICT: FAIL (1 checks failed)
CONTROL-TEST FINISHED failures=1
```

The one FAIL was a HARNESS bug, not the app: the assertion expected
>= 5 prompt lines, but the true count for this script is 4. The bare
prompt after cd does NOT get its own row — the next command is typed
onto it, so it becomes the command row. 205 lines = prompt+marker,
marker output, prompt+cd, prompt+200-liner, 200 LINE rows, final
prompt. 4 prompt lines is exactly right. Everything the app did was
correct; the expectation was wrong.

## Run 2 (re-run, fixed assertion) — ~10:17 EST, ControlTest.exe sha256 4be9d619...

Only change: the prompt-line assertion is now `== 4` with the
counting explained in a comment. Same script, same PC.

```
first prompt seen
typed+submitted: echo CTRL_A_FIRST_MARKER
prompt back after marker
typed+submitted: cd C:\Users\llm_development
prompt back after cd
typed+submitted: 1..200 | ForEach-Object { "LINE_$_" }
prompt back after 200 lines
selected chars=2144 lines=205
first line: PS C:\Users\llm_development\finn-hands> echo CTRL_A_FIRST_MARKER
last line: PS C:\Users\llm_development>
prompt lines (start with 'PS '): 4
CopySelection returned=True clipboard chars=2144 clipboard==selected=True
PASS: selection covers >= 200 lines (scrollback included; visible screen is ~45 rows)
PASS: first line of the session is the prompt
PASS: exactly 4 prompt lines in the selection
PASS: marker line CTRL_A_FIRST_MARKER present
PASS: LINE_200 present (last of the 200 emitted lines)
PASS: post-cd prompt prefix 'PS C:\Users\llm_development>' present (directory context in the copy)
PASS: last line is the current prompt
PASS: CopySelection puts the identical literal text on the clipboard
CONTROL-TEST VERDICT: PASS
CONTROL-TEST FINISHED failures=0
```

## Verdict: PASS

Ctrl+A selects the whole session (205 lines, scrollback included) and
the copy is the literal rendered grid text with the prompt prefix on
every prompt line — including the post-cd `PS C:\Users\llm_development>`
prefix, so the directory context survives in the copy. CopySelection
puts the identical 2,144 characters on the clipboard. The shell started
in C:\Users\llm_development\finn-hands (the road daemon's working
directory, inherited by the child) — the first prompt line shows it.

## Notes

- Road flapped twice during this unit (HTTP 502, tunnel down) and
  recovered on its own both times; the harness kept running on her PC.
- The send script does NOT create the target folder: the first ship
  failed on chunk 1 because C:\Users\llm_development\control-test\
  did not exist. mkdir the folder first, then send. (Same trap as the
  fence WRITE no-folder rule.)
- C: free ~10.38 GB at ship time (10,373,406,720 bytes).
