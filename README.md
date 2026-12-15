# pxd Notepad

A light, fast notes app for Windows: instant search from the title bar, folders inside folders, rich text (fonts,
sizes, colours, highlight, lists), pictures you can resize and mark up with arrows and boxes, line numbers that match
each line's size, a distraction-free writing mode, dark and light themes, and encrypted sync between your PCs.

![pxd Notepad, dark](docs/screenshot-dark.png)

## What it does

- **Search as you type, right in the title bar.** Every 3+ letter piece of a word is in a trigram index (SQLite FTS5),
  so `zanzib` finds *zanzibar* in 20,000 notes in about 2 ms. Results drop down under the box with the matches
  highlighted; opening one selects the match in the note. `Ctrl+F` to search, `↑` `↓` `Enter` to pick, `Esc` to clear.
- **Sections** (the tabs above the folders, say Work and Personal): each has its own folders, notes, tags, search and
  Trash. *+* adds one, double-click renames it, right-click for more. Drag notes and folders onto a tab to move them, or
  right-click a folder → *Make this a section*. Each has an accent color, on its tab and around the whole window while
  it's shown (right-click the tab → *Color*). A search covers the section you're in and says how many matches are in
  the others.
- **Folders, like a file tree:** folders inside folders, as deep as you like, each with its notes inside. Click a
  folder to open or close it. Drag notes and folders to move them. Deleting a folder never deletes notes: they move up a
  level. Trash keeps deleted notes until you empty it.
- **Writing mode** (`F11`): everything but the page goes away and the title bar slims down. `Ctrl+\` hides just the
  notes list. In writing mode the window goes down to 300 × 150, a sticky note on the side of the screen (560 × 360
  otherwise); the title bar gives up its less-used buttons as it narrows. Writing mode and normal mode each remember
  their own size, position and maximized state, so F11 jumps between your two layouts in one move. The pin in
  writing mode's title bar keeps it on top of other windows, like a sticky note.
- **Date each day's entries** (per note; new notes start with it on, which Settings → Text can change: the calendar button on the toolbar, or right-click
  the note): for running logs. The first thing you write on a new day gets a line across with the day's date above it.
  Editing older text doesn't add one. Turning it off takes the date lines out (back on puts them back while the note is
  open). Dates are searchable (`2026-11-15` or the written-out date).
- **Tabs inside a note** (`Ctrl+T`, or *+ Tab* under the title): each tab is its own page. Double-click a tab to
  rename it, right-click to move or delete it, `Ctrl+PgDn` / `Ctrl+PgUp` to switch. Search looks in every tab's text (not the tab names),
  says which tab it found the words in, and opens that tab.
- **Rich text, per part of a note:** font, size, colour, highlight, bold, italic, underline, strikethrough, bulleted
  and numbered lists, alignment and indent. Select text and pick, or pick first and type.
- **Tags with icons:** make tags once (the tag button above the notes list): a name plus either one of 30 built-in
  symbols in any colour (12 presets or your own from the colour picker) or any `.ico` / `.png` file. Right-click a note or a folder → *Tags* to put them on
  or take them off; each shows its tags' icons at the right end of its row. Search a tag's name (or `#name`) to list
  every folder and note that has it (folders first; a folder's name finds it too).
- **Short links** (Settings → Text): a web link shows as a bubble, `example.com...` (`example.com` for a site's front
  page). Only how it's shown: the note is saved, searched and copied with the whole address. Ctrl+click to edit it.
- **Clickable phone numbers, emails and web links:** found as you type and underlined (nothing is stored in the
  note). Click an email to write to it, a web link to open it, a phone number to call it with your calling app (the
  app Windows uses for `tel:` links, e.g. RingCentral) after a phone-style Call / Cancel screen. Ctrl+click to edit one; right-click to
  copy it.
- **Blur** (select text → right-click → *Blur*, or `Ctrl+Shift+B`): for a password you need for a moment. It shows
  smeared, but copying it gives the real text. Blurred text is left out of search, previews and tooltips (shown as
  ••••••), stays blurred after a restart and on synced PCs. Hover it and click to show it for the moment (dashed outline; it blurs again on a second click, after 30 seconds, or on another note or tab). Right-click → *Unblur* to make it plain text again.
- **Calculator** (`Ctrl+Shift+C`, or the button at the end of the toolbar's second row), in a little window you can drag
  anywhere (it opens there next time; left inside the main window, it moves along with it): type a sum (`12 x 3`, `200 + 10%`, `2^10`, brackets)
  and the answer shows as you type; Enter carries on from it. *Put in note* adds it at the caret; select a sum in the note
  first and it opens with that sum, and its answer goes after it (`= 36`).
- **Checklists** (`Ctrl+Shift+K`, or the button by the bullets): click a box or press `Ctrl+Enter` to check an item off;
  it fades, with a line through it. Tab puts an item under the one above. Right-click to check or uncheck them all. Copied
  into another program they're ☐ and ☑ lines.
- **Line numbers** (`Ctrl+Shift+L`): in their own shaded strip, all at the note's normal size and each on its line's
  baseline (a big heading just leaves space above its number). Settings → Text can make each number match its
  line's text size instead. Wrapped lines keep one number.
- **Pictures:** paste a screenshot, drop or insert a file. Drag the corner to resize (it keeps its shape);
  right-click for actual size, half size or fit to the page.
- **Mark-up:** double-click a picture to draw arrows and boxes on it in any colour and thickness (Shift for a square),
  blur or pixelate an area, or cut a band out (the picture closes up around it). Zoom bar, Ctrl + wheel, Fit. The
  original is kept with the note, so every edit can be changed or removed.
- **Send feedback** (Settings → About): report a problem, ask a question or suggest an idea in a small window, and get a ticket number and a page to follow it at [pxd support](https://pxdtek.com/support). The app's version, Windows version and a few settings (theme, font, sync on or off; never note names or keys) go with it only if you leave that ticked, and you can read them first.
- **Dark and light** themes, switched from the title bar.
- **Sync** (Settings → Sync): notes, folders and pictures stay the same on every PC. Everything is encrypted on the
  PC with your own sync key (AES-256-GCM) before it's sent, so the server only stores data it can't read. If the same
  note is changed on two PCs, the newer edit wins.

![Tags](docs/screenshot-tags.png)

![Date lines](docs/screenshot-daily.png)

![Search](docs/screenshot-search.png)

![Writing mode](docs/screenshot-writing.png)

![Mark-up](docs/screenshot-markup.png)

![Light theme](docs/screenshot-light.png)

![Sections](docs/screenshot-sections.png)

## pxd: editing in a terminal

`pxd note.txt` edits a file right in the terminal, Vim style (it starts in about a hundredth of a second). A file that isn't
there is made when you first save it. Turn the command on in Settings → Text files → *Add the pxd command* (it adds
pxd Notepad's folder to your PATH, just for you). `pxd --help` lists the keys; `pxd +12 file` opens at line 12.

What works, as in Vim: normal, insert, replace, visual and visual-line modes; counts; `h j k l w b e W B E ge 0 ^ $ gg G
f t F T ; , % { } H M L n N * #`; operators `d c y > < g~ gu gU` with any motion or text object (`iw aw iW i" a" i( a(
i{ i[ i< ip ap`); `x X D C s S r R J ~ p P Y . u Ctrl+R`, `o O i a I A`; registers (`"a`–`"z`, `"A` to add, `"+` the
Windows clipboard); `/ ?` search (with .NET patterns, plus Vim's `< > ( )`); Ctrl+D/U/F/B/E/Y, `zz zt zb`;
and `:w :q :wq :x :q! :e :saveas :s :%s :g :v :d :y :m :t :j :sort :norm :noh :set nu rnu ic et ts sw ff`, with ranges
(`%  .  $  N,M  '<,'>  +N  /pat/`). Encoding, byte-order mark and line endings are kept as the file had them.

What most Neovim set-ups add, built in and on from the start: line numbers, the cursor line, syntax colours (C#, C/C++,
Java/Kotlin, JavaScript/TypeScript, Go, Rust, Swift, Python, Ruby, Lua, PowerShell, shell, batch, SQL, CSS, JSON, YAML,
INI/TOML, Markdown, XML/HTML, diffs), indent guides, the matching bracket, search count (`[3/12]`), trailing spaces, a
flash on yank, a lualine-style status line (mode, git branch, file, type, encoding, line ends, line:column), git change
marks beside the lines (as gitsigns), `scrolloff=5`, `ignorecase smartcase`, bracket and quote pairs as you type
(nvim-autopairs), `gcc` / `gc{motion}` to comment lines (vim-commentary), `ys{motion})` `yss"` `ds(` `cs"'` and visual
`S` (vim-surround), tabs or spaces worked out from the file (vim-sleuth), the cursor back where you left it in each file,
`pxd .` or `:Ex` to list a folder (Enter opens, `-` goes up), and Tab to complete file names after `:e`.

Your own settings go in `~/.pxdrc`, one `:` command a line, for example `set rnu`, `set cc=100`, `set noautopairs`,
`syntax off`. `pxd --clean` starts without them and without the extras, as plain Vim.

Not there (yet): macros, marks, split windows, mouse, plugins, wrapping long lines (they scroll sideways), and the
Microsoft Store version doesn't include pxd.

## Updates

It checks for a newer version each time it starts and installs it before it opens (from pxdtek.com's copy of the GitHub
releases, or GitHub itself; the download's checksum is checked). While it's open, a new version gets a quiet line at the
bottom. Settings → **About & updates** shows the version, checks on request, and has *Update and restart*. The Microsoft
Store version is kept up to date by the Store instead.

## Text files

Settings → Text files → **Use pxd Notepad for text files** offers it for .txt, .log and .md files for your Windows
account only (no admin): it appears in *Open with* and in Settings → Apps → Default apps, which opens so you can pick it
(Windows leaves that choice to you). A text file opens in the editor and saves back to itself as plain text, keeping its
encoding (UTF-8, UTF-16, or an old ANSI code page), byte-order mark and line endings. *Save to my notes* copies it into
your notes. If pxd Notepad is already open, files open in that window.

## Keys

| Keys | Does |
|---|---|
| `Ctrl+N` | New note in the selected folder |
| `Ctrl+Shift+N` | New folder |
| `Ctrl+F` | Search |
| `F11` | Writing mode on/off |
| `Ctrl+\` | Notes list on/off |
| `Ctrl+B` / `I` / `U` | Bold / italic / underline |
| `Ctrl+]` / `Ctrl+[` | Bigger / smaller text |
| `Ctrl+Shift+L` | Line numbers on/off |
| `Ctrl+Shift+K` | Checklist on/off |
| `Ctrl+Shift+C` | Calculator |
| `Ctrl+Enter` | Check an item off (in a checklist) |
| `Ctrl+S` | Save now (it also saves by itself as you type) |
| `F2` / `Del` in the notes list | Rename / delete (notes go to Trash) |

## Sync

The first PC turns sync on with a one-time invite code from whoever runs the server. That creates your vault and a
sync key. Every other PC joins with the sync key (Settings → Sync → *I have a sync key*). Keep the key somewhere safe:
anyone with it can read your notes, and without it they can't be recovered.

The default server is `https://pxdtek.com` (its `/n/v1` API keeps each vault's encrypted records and images). Any server
that speaks the same API can be used instead.

## Where things are

- App: `%USERPROFILE%\Apps\pxdNotepad`
- Microsoft Store version: notes in `%USERPROFILE%\pxd Notepad` (they stay if it's uninstalled); it copies the other
  version's notes the first time it starts
- Notes: `%APPDATA%\pxdNotepad\notes.db` (SQLite), settings in `settings.json` and window placement in `windows.json`
  next to it. The sync key is kept encrypted for your Windows account (DPAPI).

## Building

.NET 10 SDK, Windows.

```
dotnet publish -c Release -o dist
dist\pxdNotepad.exe --self-test <out-folder>
```

The self-test checks storage, search speed, the note format, the folder tree, line numbers, images, mark-up, writing
mode and encryption, and draws the window to PNG files in the out folder. Nothing appears on screen. Set
`PXDNOTEPAD_TEST_SERVER` and `PXDNOTEPAD_TEST_INVITE` to also run two copies syncing through a sync server.

For the Microsoft Store: `packaging\build-msix.ps1` (listing and privacy policy in `docs/store`). Screenshots:
`dotnet publish -p:PxdBench=true`, then `--bench --shots <folder>`.

Built with WPF (its rich-text editor is what makes mixed fonts, inline pictures and per-line number sizes possible)
and SQLite. Follows the pxd App Standard: own title bar, remembered window, single instance, self-update from GitHub
releases.

## Support

Questions, problems and ideas: [pxdtek.com/support](https://pxdtek.com/support) (or Settings → About → Send feedback).

pxd Notepad is free. If you'd like to say thanks: https://ko-fi.com/pxdtek
