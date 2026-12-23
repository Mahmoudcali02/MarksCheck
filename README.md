# MarksCheck

MarksCheck checks university coursework against the module's own brief and marking rubric. It is a command line tool written in C# on .NET 8, built for one student on the Warwick MSc in Artificial Intelligence (a team coded project plus an individual written report per module).

## Why it exists

MarksCheck is meant to help students aim for 70%+, which is a first-class degree at undergraduate level and a distinction at postgraduate level, **without using AI to write or edit their work**. It shows you which rubric items your report or code is missing or only partly covers, and roughly how many marks those gaps are costing. You then close the gaps yourself, and you learn from doing it. It points at gaps and never fills them.

It is a checklist reviewer, not a guarantee. It can tell you whether a rubric item is present, not how good your work is, and a marker's judgement can differ from the model's. Always check your university's policy on using AI tools with assessed work.

It works in two stages:

1. `markscheck init` sends a module's brief and rubric to the Anthropic API once and saves two cached rule files, one for the code component and one for the report component.
2. `markscheck check-code` and `markscheck check-report` send your work plus the cached rules to the API and print every rule as **MISSING**, **PARTIAL** or **MET**, with an estimate of the marks the open items are costing.

Each request uses the API's [structured outputs](https://platform.claude.com/docs/en/build-with-claude/structured-outputs): it sends a JSON Schema and the model's reply must follow it. A reply that is cut short, declined or otherwise unfinished is reported as an error instead of being read. If you override the model with `MARKSCHECK_MODEL`, pick one that supports structured outputs.

**MarksCheck only reports.** It never edits your files, never writes coursework content or suggests wording, never blocks a `git push`, and never stores its rule files inside a coursework repository. Every word of the submitted work stays your own.

## Setup

Requirements: the .NET 8 SDK to build (the published executable needs no runtime), and an Anthropic API key.

```
dotnet build
dotnet test
```

Set your key in the environment. It is read only from there and is never written to disk, printed or logged.

| Variable | Purpose |
|---|---|
| `ANTHROPIC_API_KEY` | Your API key (required for `init` and the check commands) |
| `MARKSCHECK_MODEL` | Override the model (default `claude-sonnet-5-5`) |
| `MARKSCHECK_HOME` | Override the storage folder (default `~/MarksCheck`) |
| `MARKSCHECK_DEBUG=1` | Show stack traces on errors |
| `NO_COLOR` | Turn colours off |

## Publish a single self-contained executable

The published file needs no .NET runtime and no `DOTNET_ROOT`.

```
dotnet publish src/MarksCheck -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -o ~/markscheck-bin
dotnet publish src/MarksCheck -c Release -r osx-arm64 --self-contained -p:PublishSingleFile=true -o ~/markscheck-bin
dotnet publish src/MarksCheck -c Release -r linux-x64 --self-contained -p:PublishSingleFile=true -o ~/markscheck-bin
```

Other targets work the same way (`osx-x64`, `linux-arm64`, `win-arm64`). Add `~/markscheck-bin` to your `PATH`, and set `ANTHROPIC_API_KEY` in your shell profile or in Windows environment variables.

## Commands

| Command | Purpose | Options |
|---|---|---|
| `markscheck init` | Turn a brief and rubric into cached rule files | `--module` (required), `--brief`, `--rubric`, `--force` |
| `markscheck check-code` | Check a codebase against the code rules | `--module` (required), `--path`, `--json`, `--quiet` |
| `markscheck check-report` | Check a report against the report rules | `--module` (required), `--file` (required), `--json` |
| `markscheck install-hook` | Add a Git pre-push hook that runs `check-code` | `--module` (required) |
| `markscheck uninstall-hook` | Remove the hook MarksCheck installed | none |
| `markscheck list` | List every module that has rule files | none |
| `markscheck show` | Print one module's rules with weights | `--module` (required), `--kind code\|report` |
| `markscheck history` | Show past check scores for a module | `--module` (required), `--kind` |

Briefs, rubrics and reports can be `.txt`, `.md`, `.docx` or `.pdf`. If `--brief` or `--rubric` is left out, `init` asks you to paste the text and finish with a line that reads `END`.

Exit codes: `0` success (including a check that found open rules), `1` usage error, `2` missing input, `3` configuration error such as no API key, `4` API error after all retries or a reply that does not match the schema.

## Example run

```
markscheck init --module wm9qg --brief brief.pdf --rubric rubric.docx
markscheck show --module wm9qg
markscheck check-code --module wm9qg --path ~/work/wm9qg-team-project
markscheck check-report --module wm9qg --file report.docx
markscheck history --module wm9qg
```

```
MarksCheck  wm9qg  code  (30% of module)
------------------------------------------------------------
MISSING
  R4  [15%]  Unit tests for core logic
             No test files were found in the project.

PARTIAL
  R2  [20%]  Input validation
             Booking dates are validated, but room capacity is not.
             Evidence: src/booking.py, create_booking()

MET
  R1  [25%]  Booking workflow
  R3  [10%]  README with setup steps
------------------------------------------------------------
2 open of 4 rules
Estimated cost: 25 component points, 7.5 module points
```

The cost is an **estimate**. A missing rule costs its full weight, a partial rule half. Component points are the loss within that piece of work; module points scale that by the component's share of the module (`componentWeight`, read from the brief by `init`). A marker's judgement can differ from the model's.

## Where things are stored

Everything lives in one folder outside every coursework repository (`~/MarksCheck` unless `MARKSCHECK_HOME` says otherwise):

```
~/MarksCheck/
    wm9qg.code.rules.json
    wm9qg.report.rules.json
    wm9qg.history.jsonl
    backups/wm9qg.code.rules.2026-12-23T200100Z.json
    sources/wm9qg.brief.txt
    sources/wm9qg.rubric.txt
```

`init --force` copies existing rule files into `backups/` before replacing them. The `sources/` folder keeps a plain text copy of the brief and rubric used, so you can see what the rules came from. `markscheck show` prints each rule with the rubric phrase that justifies it, so you can check the model's reading and edit the JSON by hand if you disagree.

## How the codebase is read

* In a Git repository the file list comes from `git ls-files --cached --others --exclude-standard`, so `.gitignore` is respected and the list matches what would be pushed. Outside Git the folder is walked, skipping `.git`, `bin`, `obj`, `node_modules`, `.venv`, `venv`, `__pycache__`, `.idea`, `.vs`, `.vscode`, `dist`, `build` and hidden folders.
* Only text source files are read, up to 200 KB per file and 1.5 MB in total. Files are taken README first, then source, then tests, then configuration and data. Anything skipped for size is listed in `--json` and counted in a warning, so nothing is dropped silently.
* Notebook (`.ipynb`) outputs and images are dropped; only cell sources are kept.

## How the report is read

`.docx` files are parsed with `XmlReader` (headings are kept as `#` lines, footnotes and endnotes are added at the end), PDFs are read page by page with PdfPig, and `.md`/`.txt` are read as UTF-8. The word count is whitespace-separated words in the main text, with headings counted, and page markers, footnotes and everything from the last References or Bibliography heading onwards excluded. The output states this rule because universities count words differently.

## Git hook

`markscheck install-hook --module wm9qg` (run inside the repository) adds this block to `pre-push`, between marker comments. If a hook already exists, the block is appended and the existing lines are kept. `uninstall-hook` removes only the lines between the markers.

```sh
# >>> markscheck >>>
if command -v markscheck >/dev/null 2>&1 && [ -n "${ANTHROPIC_API_KEY:-}" ]; then
  markscheck check-code --module wm9qg --path "$(git rev-parse --show-toplevel)" --quiet </dev/null || true
fi
# <<< markscheck <<<
```

The hook never blocks a push: it ignores every MarksCheck error, reads nothing from standard input, and skips itself silently when `markscheck` is not on the `PATH` or no API key is set.

## Dependencies

| Package | Why |
|---|---|
| `UglyToad.PdfPig` `1.7.0-custom-5` | Reading PDF text. NuGet currently lists only prerelease builds of this package, and this is the one published on nuget.org. |
| `xunit`, `Microsoft.NET.Test.Sdk`, `xunit.runner.visualstudio`, `coverlet.collector` | Tests (the last two come with the standard xunit template) |

No other packages are used. Argument parsing, JSON and the Anthropic client are hand written on the base class library.

## Tests

`dotnet test` runs the whole suite offline. The real API is never called; tests use `FakeAiClient` and a stub `HttpMessageHandler`.
